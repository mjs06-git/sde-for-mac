using Sde.Core.Addresses;
using Sde.Core.Assessments;
using Sde.Data;

namespace Sde.Interop.ElevationCertificates;

/// <summary>A structure a certificate could belong to: its latest assessment and its address.</summary>
public sealed record EcCandidate(Guid AssessmentID, string Address)
{
	/// <summary>Identifies this structure in the chooser even when several share the same address.</summary>
	public string Label { get; init; } = Address;
}

/// <summary>
/// One PDF from a folder: what was read, the structures its address matches, and (when exactly one matches) what
/// importing it would change. <see cref="Preview"/> is null for a file that can't be imported as it is.
/// </summary>
public sealed class EcFolderEntry
{
	public string PdfPath { get; init; }

	public EcReadResult Read { get; init; }

	/// <summary>The certificate's street address (A2), or null.</summary>
	public string CertificateAddress { get; init; }

	/// <summary>The structures at that address: none (unmatched), one (matched) or several (ambiguous, the person picks).</summary>
	public IReadOnlyList<EcCandidate> Candidates { get; init; } = Array.Empty<EcCandidate>();

	/// <summary>The proposed changes on the matched structure; null when unreadable, unmatched or ambiguous.</summary>
	public EcImportPreview Preview { get; init; }

	/// <summary>Why the file can't be imported as it is, in plain English; null when it can.</summary>
	public string Problem { get; init; }
}

/// <summary>What <see cref="EcFolderImport.Apply"/> did.</summary>
public sealed class EcFolderResult
{
	/// <summary>The one edit history batch of every change (Revert undoes the values), or null when no value changed.</summary>
	public string BatchId { get; set; }

	/// <summary>Certificates imported (and their PDFs kept).</summary>
	public int Imported { get; set; }

	/// <summary>Values changed across them.</summary>
	public int Changed { get; set; }

	/// <summary>Certificates left alone because the assessment is Final, Letter sent or checked out.</summary>
	public int Locked { get; set; }

	/// <summary>Certificates the editor's checks refused, with the reason (nothing of them was saved).</summary>
	public List<string> Refused { get; } = new();
}

/// <summary>
/// A folder of elevation certificates for many structures: <see cref="Scan"/> reads each PDF and matches its A2 address
/// to a structure; <see cref="Apply"/> imports the ones the person checked through <see cref="EcImport"/>, all in one
/// edit history batch.
/// </summary>
public static class EcFolderImport
{
	/// <summary>The PDFs directly in a folder (not hidden files), in name order.</summary>
	public static List<string> PdfsIn(string folder) => Directory.EnumerateFiles(folder, "*.pdf")
		.Where(p => !Path.GetFileName(p).StartsWith('.'))
		.Order(StringComparer.OrdinalIgnoreCase)
		.ToList();

	/// <summary>
	/// Reads every PDF and matches its address to the structures (each active structure's latest assessment) as the
	/// single-certificate import does. Nothing is changed. A file that can't be read, or has no address, is listed with
	/// the reason.
	/// </summary>
	public static List<EcFolderEntry> Scan(SdeStore store, IReadOnlyList<string> pdfs, Action<int, int, string> report = null, CancellationToken ct = default)
	{
		AddressMatcher matcher = new AddressMatcher(store.Reference);
		// The list is newest first, so a structure's first row is its latest assessment.
		List<StructureSummary> structures = store.ListStructures().Where(s => s.AssessmentID != null)
			.GroupBy(s => s.PropertyID).Select(g => g.First()).ToList();
		AddressIndex<StructureSummary> index = matcher.Index(structures, s => matcher.KeyFor(null, s.Address, null, s.ZipCode));
		List<EcFolderEntry> entries = new List<EcFolderEntry>();
		for (int i = 0; i < pdfs.Count; i++)
		{
			ct.ThrowIfCancellationRequested();
			report?.Invoke(i, pdfs.Count, "Reading " + Path.GetFileName(pdfs[i]));
			EcReadResult read = EcReader.Read(pdfs[i]);
			string address = read.Values?.StreetAddress?.Trim();
			if (!read.HasValues)
			{
				entries.Add(new EcFolderEntry { PdfPath = pdfs[i], Read = read, Problem = read.Message ?? "SDE couldn't read this PDF." });
				continue;
			}
			IReadOnlyList<StructureSummary> matches = index.Find(matcher.KeyFor(null, address, null, read.Values.ZipCode));
			List<EcCandidate> candidates = Candidates(matches);
			entries.Add(new EcFolderEntry
			{
				PdfPath = pdfs[i],
				Read = read,
				CertificateAddress = address,
				Candidates = candidates,
				Preview = candidates.Count == 1 ? EcImport.Preview(store, candidates[0].AssessmentID, pdfs[i], read) : null,
				Problem = string.IsNullOrEmpty(address) ? "The certificate has no address in A2."
					: candidates.Count == 0 ? "No structure has this address."
					: candidates.Count > 1 ? "More than one structure has this address. Choose one, or skip it."
					: null,
			});
		}
		report?.Invoke(pdfs.Count, pdfs.Count, "Done");
		return entries;
	}

	private static List<EcCandidate> Candidates(IReadOnlyList<StructureSummary> matches)
	{
		// Put the distinguishing part first so it stays visible in a narrow chooser. Some parcels
		// have more than one building, and some records don't have a parcel number yet.
		ILookup<string, StructureSummary> parcels = matches.ToLookup(s => s.ParcelNumber?.Trim(), StringComparer.OrdinalIgnoreCase);
		return matches.Select(s =>
		{
			string parcel = s.ParcelNumber?.Trim();
			string label = string.IsNullOrEmpty(parcel) ? "" : "Parcel " + parcel;
			if (label.Length == 0 || parcels[parcel].Count() > 1)
			{
				label = "Structure " + s.PropertyID + (label.Length == 0 ? "" : " · " + label);
			}
			return new EcCandidate(s.AssessmentID.Value, s.Address) { Label = label + " · " + s.Address };
		}).ToList();
	}

	/// <summary>
	/// Imports each preview, with the values that differ from the assessment's, as <see cref="EcImport.Apply"/> does,
	/// all in one batch. Final, Letter sent and checked-out assessments are skipped and counted. Reverting the batch puts
	/// the values back; the PDFs stay with the structures (remove them from the structure's documents).
	/// </summary>
	public static EcFolderResult Apply(SdeStore store, IReadOnlyList<EcImportPreview> previews, string user = null)
	{
		SaveContext ctx = new SaveContext
		{
			User = user,
			Via = SaveVia.EcImport,
			BatchId = Guid.NewGuid().ToString("N"),
			Event = "Elevation certificate imported from a folder",
		};
		HashSet<Guid> locked = store.GetStatuses().Values.Where(s => s.IsLocked).Select(s => s.AssessmentID)
			.Concat(store.GetCheckOuts().Select(c => c.AssessmentID)).ToHashSet();
		EcFolderResult result = new EcFolderResult();
		foreach (EcImportPreview p in previews)
		{
			if (locked.Contains(p.AssessmentID))
			{
				result.Locked++;
				continue;
			}
			try
			{
				string[] keys = p.Changes.Where(c => c.Differs).Select(c => c.Key).ToArray();
				result.Changed += EcImport.Apply(store, p, keys, ctx).Changed;
				result.Imported++;
			}
			catch (Exception ex) when (ex is AssessmentLockedException or AssessmentCheckedOutException)
			{
				result.Locked++;
			}
			catch (Exception ex) when (ex is FieldInputException or ArgumentException or FileNotFoundException)
			{
				result.Refused.Add(Path.GetFileName(p.PdfPath) + ": " + ex.Message);
			}
		}
		result.BatchId = result.Changed == 0 ? null : ctx.BatchId;
		return result;
	}
}
