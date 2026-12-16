using Sde.Core.Addresses;
using Sde.Core.Improvements;
using Sde.Core.Records;
using Sde.Data;
using Sde.Interop.Internal;

namespace Sde.Interop;

/// <summary>Which column of a permit list holds each thing. A null or blank column means the list has none.</summary>
public sealed class PermitMapping
{
	public string PermitNumber { get; set; }
	public string ParcelNumber { get; set; }
	public string Address { get; set; }
	public string Date { get; set; }
	public string Description { get; set; }
	public string Cost { get; set; }
}

/// <summary>What the preview says will happen to one permit.</summary>
public enum PermitStatus
{
	/// <summary>Matched to one structure; it will be added.</summary>
	Matched,

	/// <summary>No structure, or more than one, or no permit number: nothing is added.</summary>
	Unmatched,

	/// <summary>The structure already has a project with this permit number: nothing is added.</summary>
	AlreadyPresent,
}

/// <summary>One row of a permit list and what the import would do with it.</summary>
public sealed class PermitRow
{
	public int RowNumber { get; init; }
	public PermitStatus Status { get; init; }

	/// <summary>Why the row is unmatched or already present, or what was left blank on a match.</summary>
	public string Note { get; init; }

	/// <summary>The project that would be added (matched rows only).</summary>
	public ImprovementProjectRecord Project { get; init; }

	public string PermitNumber { get; init; }
	public string Address { get; init; }
	public string Parcel { get; init; }
}

/// <summary>A permit list read through a mapping. Nothing is saved until <see cref="PermitImport.Import"/>.</summary>
public sealed class PermitPreview
{
	public List<PermitRow> Rows { get; } = new();
	public List<string> MappingProblems { get; } = new();
	public int Matched => Rows.Count(r => r.Status == PermitStatus.Matched);
	public int Unmatched => Rows.Count(r => r.Status == PermitStatus.Unmatched);
	public int AlreadyPresent => Rows.Count(r => r.Status == PermitStatus.AlreadyPresent);
}

/// <summary>
/// Turns a list of permits (a .csv or spreadsheet from any permit system) into improvement projects on structures.
/// Each permit goes to the structure with its parcel number, or failing that its address. A permit that matches no
/// structure or several is left out, never guessed. A permit number already on that structure is not added again, so
/// importing the same list twice adds nothing.
/// </summary>
public static class PermitImport
{
	/// <summary>The MacSetting key of the last column choices, so the next list imports with one click.</summary>
	public const string MappingKey = "Permits.Mapping";

	/// <summary>Where the cost of an imported project is said to come from.</summary>
	public const string CostBasis = "Permit list";

	public static PermitMapping SavedMapping(SdeStore store) => store.GetSetting<PermitMapping>(MappingKey);

	/// <summary>The saved mapping with the columns this list doesn't have taken out, or null when nothing was saved.</summary>
	public static PermitMapping FitToTable(PermitMapping saved, SourceTable table)
	{
		if (saved == null)
		{
			return null;
		}
		string Keep(string c) => table.IndexOf(c) >= 0 ? c : null;
		return new PermitMapping
		{
			PermitNumber = Keep(saved.PermitNumber), ParcelNumber = Keep(saved.ParcelNumber), Address = Keep(saved.Address),
			Date = Keep(saved.Date), Description = Keep(saved.Description), Cost = Keep(saved.Cost),
		};
	}

	/// <summary>Reads every row through the mapping and says what would happen to it. Nothing is saved.</summary>
	public static PermitPreview Preview(SdeStore store, SourceTable table, PermitMapping mapping)
	{
		PermitPreview preview = new PermitPreview();
		int permit = table.IndexOf(mapping.PermitNumber);
		int parcel = table.IndexOf(mapping.ParcelNumber);
		int address = table.IndexOf(mapping.Address);
		int date = table.IndexOf(mapping.Date);
		int description = table.IndexOf(mapping.Description);
		int cost = table.IndexOf(mapping.Cost);
		if (permit < 0)
		{
			preview.MappingProblems.Add("Choose the column with the permit number.");
		}
		if (parcel < 0 && address < 0)
		{
			preview.MappingProblems.Add("Choose the column with the parcel number or the address, so each permit can be matched to a structure.");
		}
		if (preview.MappingProblems.Count > 0)
		{
			return preview;
		}

		List<PropertyRecord> properties = store.GetPropertyAddresses();
		AddressMatcher matcher = new AddressMatcher(store.Reference);
		AddressIndex<PropertyRecord> byAddress = matcher.Index(properties, matcher.KeyFor);
		Dictionary<string, List<PropertyRecord>> byParcel = new(StringComparer.Ordinal);
		foreach (PropertyRecord p in properties)
		{
			string norm = ParcelNumbers.Normalize(p.ParcelNumber);
			if (norm == null)
			{
				continue;
			}
			if (!byParcel.TryGetValue(norm, out List<PropertyRecord> list))
			{
				byParcel[norm] = list = new List<PropertyRecord>();
			}
			list.Add(p);
		}
		// Permit numbers already on each structure, plus the ones this list adds, so a repeat within the list counts too.
		HashSet<(Guid, string)> seen = new();
		foreach (ImprovementProjectRecord existing in store.GetAllImprovementProjects())
		{
			if (!string.IsNullOrWhiteSpace(existing.PermitNumber))
			{
				seen.Add((existing.PropertyID, existing.PermitNumber.Trim().ToUpperInvariant()));
			}
		}

		foreach (SourceRow row in table.Rows)
		{
			string number = Text.Clean(row[permit]);
			string parcelText = Text.Clean(row[parcel]);
			string addressText = Text.Clean(row[address]);
			PermitRow Make(PermitStatus status, string note, ImprovementProjectRecord project = null) => new PermitRow
			{
				RowNumber = row.RowNumber, Status = status, Note = note, Project = project, PermitNumber = number, Address = addressText, Parcel = parcelText,
			};
			if (number == null)
			{
				preview.Rows.Add(Make(PermitStatus.Unmatched, "No permit number"));
				continue;
			}
			IReadOnlyList<PropertyRecord> found = Array.Empty<PropertyRecord>();
			string normParcel = ParcelNumbers.Normalize(parcelText);
			if (normParcel != null && byParcel.TryGetValue(normParcel, out List<PropertyRecord> byP))
			{
				found = byP;
			}
			else if (addressText != null)
			{
				found = byAddress.Find(matcher.KeyFor("", addressText, null));
			}
			if (found.Count != 1)
			{
				preview.Rows.Add(Make(PermitStatus.Unmatched, found.Count == 0 ? "No structure with this parcel or address" : "More than one structure matches"));
				continue;
			}
			Guid propertyId = found[0].PropertyID;
			if (!seen.Add((propertyId, number.ToUpperInvariant())))
			{
				preview.Rows.Add(Make(PermitStatus.AlreadyPresent, "This structure already has permit " + number));
				continue;
			}
			List<string> notes = new();
			decimal? amount = null;
			string costText = Text.Clean(row[cost]);
			if (costText != null)
			{
				if (!Text.TryParseDecimal(costText, out decimal d))
				{
					notes.Add("Cost '" + costText + "' left blank");
				}
				else if (d < 0m)
				{
					notes.Add("Negative cost '" + costText + "' left blank");
				}
				else
				{
					amount = d;
				}
			}
			DateTime? when = null;
			string dateText = Text.Clean(row[date]);
			if (dateText != null)
			{
				if (Text.TryParseDate(dateText, out DateTime t))
				{
					when = t;
				}
				else
				{
					notes.Add("Date '" + dateText + "' left blank");
				}
			}
			preview.Rows.Add(Make(PermitStatus.Matched, string.Join("; ", notes), new ImprovementProjectRecord
			{
				PropertyID = propertyId,
				PermitNumber = number,
				Description = Text.Clean(row[description]),
				ProjectDate = when,
				Cost = amount,
				CostBasis = amount == null ? null : CostBasis,
				Included = true,
			}));
		}
		return preview;
	}

	/// <summary>Adds the matched permits in one transaction and remembers the mapping. Returns how many were added.</summary>
	public static int Import(SdeStore store, PermitPreview preview, PermitMapping mapping, string fileName)
	{
		List<ImprovementProjectRecord> projects = preview.Rows.Where(r => r.Status == PermitStatus.Matched).Select(r => r.Project).ToList();
		store.SetSetting(MappingKey, mapping);
		if (projects.Count == 0)
		{
			return 0;
		}
		return store.AddImprovementProjects(projects, SaveContext.Batch(SaveVia.Import, "Permits imported from " + fileName));
	}
}
