using System.Globalization;
using System.Text.RegularExpressions;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;
using Sde.Interop.Internal;

namespace Sde.Interop;

/// <summary>What a row of an edited export would do.</summary>
public enum RoundTripStatus
{
	/// <summary>At least one value is different from what the database has.</summary>
	Changed,

	/// <summary>Nothing in the row is different.</summary>
	Unchanged,

	/// <summary>Final, Letter sent or checked out to a work package: left alone.</summary>
	Locked,

	/// <summary>The row's assessment ID is blank, isn't an ID, or isn't in this database (or is in Recently Deleted).</summary>
	NotFound,

	/// <summary>The same assessment ID is on an earlier row; only the first is used.</summary>
	Duplicate,
}

/// <summary>One value an edited export would change, shown as the editor shows it.</summary>
public sealed record RoundTripChange(string Key, string Label, string OldValue, string NewValue);

/// <summary>One row of an edited export: the assessment it matched and what would change.</summary>
public sealed class RoundTripRow
{
	/// <summary>The row's number in the sheet (the header is row 1).</summary>
	public int RowNumber { get; init; }

	public Guid? AssessmentID { get; init; }

	/// <summary>The structure's street number and name, for finding it in the list.</summary>
	public string Address { get; init; }

	public RoundTripStatus Status { get; internal set; }

	public List<RoundTripChange> Changes { get; } = new();

	/// <summary>Cells that couldn't be used, each saying which column and why. They are left as the database has them.</summary>
	public List<string> Problems { get; } = new();

	// Only accepted cells are replayed. The canonical differences include the dependent changes the user saw.
	internal Guid PropertyID { get; set; }

	internal Dictionary<int, string> Cells { get; } = new();

	internal List<FieldDiff> Expected { get; } = new();
}

/// <summary>What importing an edited Excel export would do, worked out on copies. Nothing is saved.</summary>
public sealed class RoundTripPreview
{
	public List<RoundTripRow> Rows { get; } = new();

	/// <summary>Columns of the file that are not imported, each with the reason.</summary>
	public List<ExportColumn> NotImported { get; } = new();

	/// <summary>Columns the file has lost since it was exported (deleted in Excel); their values are left as they are.</summary>
	public List<string> MissingColumns { get; } = new();

	/// <summary>
	/// The file was exported with owner details left out, so a blank owner cell is no change and nothing about an owner is
	/// erased. In a file SDE marked (<see cref="ExcelExport.OwnersLeftOutProperty"/>) a value typed into an owner cell is an
	/// edit to that row; a file without the mark (from 4.0.0) counts as left out only when every owner cell is blank, and
	/// then its owner columns are not imported at all.
	/// </summary>
	public bool OwnerDetailsLeftOut { get; internal set; }

	/// <summary>Problems that stop the import (for example, no assessment ID column).</summary>
	public List<string> FileProblems { get; } = new();

	public int Count(RoundTripStatus status) => Rows.Count(r => r.Status == status);

	/// <summary>How many values would change in all.</summary>
	public int ChangeCount => Rows.Sum(r => r.Changes.Count);

	public int ProblemCount => Rows.Sum(r => r.Problems.Count);

	public bool CanImport => FileProblems.Count == 0 && Count(RoundTripStatus.Changed) > 0;
}

/// <summary>What an import of an edited export did.</summary>
public sealed class RoundTripResult
{
	public int Changed { get; init; }

	/// <summary>Assessments that became Final, Letter sent or checked out after the preview, so were left alone.</summary>
	public int Locked { get; init; }

	/// <summary>The edit history batch, for Revert; null when nothing was saved.</summary>
	public string BatchId { get; init; }
}

/// <summary>
/// Brings an edited Excel export back in. A file made by the app's own Excel export is recognized by its headers; each
/// row is matched to its assessment by the AssessmentID column and nothing else. Only columns that fill an editable
/// field (see <see cref="ExcelExport.ColumnInfo"/>) come back; calculated and display-only columns are listed as
/// "not imported". A cell is only read when it differs from what the export would write for that assessment today, so
/// a value the export rounds for display (money to cents) is never overwritten by its rounded text. Every value that is
/// read goes through <see cref="FieldInput"/>, the same checks the editor and the phone form use, and the result is
/// saved through <see cref="SdeStore.SavePreviewedAssessments"/> as one batch that Revert undoes.
/// </summary>
public static class ExcelRoundTrip
{
	/// <summary>The header of the column that matches a row to its assessment.</summary>
	public const string IdHeader = "AssessmentID";

	/// <summary>
	/// The structure fields <see cref="PropertyRecord.WithoutOwnerDetails"/> blanks, which the export leaves empty when
	/// owner details are left out. A test keeps this in step with that method.
	/// </summary>
	public static readonly IReadOnlyCollection<string> OwnerMembers = new HashSet<string>
	{
		nameof(PropertyRecord.OwnerFirstName), nameof(PropertyRecord.OwnerLastName),
		nameof(PropertyRecord.MailingOwnerFirstName), nameof(PropertyRecord.MailingOwnerLastName),
		nameof(PropertyRecord.MailingStreetName), nameof(PropertyRecord.MailingStreetNumber),
		nameof(PropertyRecord.MailingStreetSuffixID), nameof(PropertyRecord.MailingStateID), nameof(PropertyRecord.MailingCountyID),
		nameof(PropertyRecord.MailingZipCode), nameof(PropertyRecord.MailingCity), nameof(PropertyRecord.MailingPhoneNumber),
		nameof(PropertyRecord.MailingCareOf), nameof(PropertyRecord.PhoneNumber), nameof(PropertyRecord.CellPhone),
	};

	private static readonly Regex Thousands = new(@"^-?\d{1,3}(,\d{3})+(\.\d+)?$", RegexOptions.Compiled);

	/// <summary>True when the sheet has the export's assessment and structure ID columns and at least half of its 218 headers.</summary>
	public static bool IsExport(SourceTable table)
	{
		if (table == null || table.IndexOf(IdHeader) < 0 || table.IndexOf("PropertyID") < 0)
		{
			return false;
		}
		int present = ExcelExport.Headers.Count(h => table.IndexOf(h) >= 0);
		return present * 2 >= ExcelExport.Headers.Count;
	}

	/// <summary>The first sheet of the file that is an export, or null (also when the file can't be read).</summary>
	public static SourceTable ReadExport(string path)
	{
		try
		{
			foreach (string sheet in SourceTable.SheetNames(path))
			{
				SourceTable table = SourceTable.Read(path, sheet);
				if (IsExport(table))
				{
					return table;
				}
			}
		}
		catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException)
		{
			// A file that can't be read isn't an export; the caller reports it as it would any other file.
		}
		return null;
	}

	/// <summary>Works out every row's changes against the database. Nothing is saved.</summary>
	public static RoundTripPreview Preview(SourceTable table, SdeStore store)
	{
		RoundTripPreview preview = new RoundTripPreview();
		int idColumn = table.IndexOf(IdHeader);
		if (idColumn < 0)
		{
			preview.FileProblems.Add($"The file has no {IdHeader} column, so its rows can't be matched to assessments.");
			return preview;
		}
		ReferenceData reference = store.Reference;
		IReadOnlyList<ExportColumn> info = ExcelExport.ColumnInfo;
		List<(int Export, int Sheet, FieldInfo Field)> imported = new();
		for (int i = 0; i < info.Count; i++)
		{
			int sheetColumn = table.IndexOf(info[i].Header);
			if (sheetColumn < 0)
			{
				preview.MissingColumns.Add(info[i].Header);
			}
			else if (!info[i].IsImported)
			{
				preview.NotImported.Add(info[i]);
			}
			else
			{
				imported.Add((i, sheetColumn, FieldCatalog.Get(info[i].FieldKey)));
			}
		}
		// In the order the editor works in (structure type before stories, cause before flood details…).
		imported = imported.OrderBy(c => IndexOf(c.Field)).ToList();

		List<(int Export, int Sheet, FieldInfo Field)> owner = imported.Where(c => c.Field.Model == FieldModel.Property && OwnerMembers.Contains(c.Field.Member)).ToList();
		bool marked = table.Path != null && ExcelExport.OwnersLeftOut(table.Path);
		bool ownerLeftOut = owner.Count > 0 && table.Rows.Count > 0 && (marked || table.Rows.All(r => owner.All(c => string.IsNullOrWhiteSpace(r[c.Sheet]))));
		HashSet<int> blankIsNoChange = null;
		if (ownerLeftOut)
		{
			preview.OwnerDetailsLeftOut = true;
			string reason = marked
				? "The file was exported without owner details, so a blank cell in these columns changes nothing. A value typed in is imported."
				: "The file was exported without owner details, so these columns are blank. Nothing is erased.";
			foreach ((int export, _, _) in owner)
			{
				preview.NotImported.Add(new ExportColumn(info[export].Header, null, reason));
			}
			if (marked)
			{
				blankIsNoChange = owner.Select(c => c.Export).ToHashSet();
			}
			else
			{
				imported.RemoveAll(c => owner.Contains(c));
			}
		}

		Dictionary<Guid, AssessmentFile> found = new();
		List<Guid> ids = table.Rows.Select(r => Guid.TryParse(r[idColumn].Trim(), out Guid g) ? g : Guid.Empty).Where(g => g != Guid.Empty).Distinct().ToList();
		foreach (AssessmentFile f in store.LoadAssessments(ids).Where(f => f.Assessment.Active && f.Property.Active))
		{
			found[f.Assessment.AssessmentID] = f;
		}
		Dictionary<Guid, AssessmentStatusRecord> statuses = store.GetStatuses();
		HashSet<Guid> checkedOut = store.GetCheckOuts().Select(c => c.AssessmentID).ToHashSet();
		AssessmentCalculator calculator = store.Calculator;
		HashSet<Guid> seen = new();
		foreach (SourceRow sheetRow in table.Rows)
		{
			bool isId = Guid.TryParse(sheetRow[idColumn].Trim(), out Guid id);
			RoundTripRow row = new RoundTripRow
			{
				RowNumber = sheetRow.RowNumber,
				AssessmentID = isId ? id : null,
				Address = found.TryGetValue(id, out AssessmentFile known) ? Text.Join(known.Property.StreetNumber, known.Property.StreetName) : null,
			};
			preview.Rows.Add(row);
			if (!isId || !found.ContainsKey(id))
			{
				row.Status = RoundTripStatus.NotFound;
				continue;
			}
			if (!seen.Add(id))
			{
				row.Status = RoundTripStatus.Duplicate;
				continue;
			}
			if ((statuses.TryGetValue(id, out AssessmentStatusRecord status) && status.IsLocked) || checkedOut.Contains(id))
			{
				row.Status = RoundTripStatus.Locked;
				continue;
			}
			row.PropertyID = known.Property.PropertyID;
			row.Status = RoundTripStatus.Unchanged;
			IReadOnlyList<string> today = ExcelExport.Rows(new[] { known }, reference)[0];
			foreach ((int export, int sheet, _) in imported)
			{
				string cell = sheetRow[sheet];
				if (ComparableText(cell) != ComparableText(today[export]) && !(cell.Trim().Length == 0 && blankIsNoChange?.Contains(export) == true))
				{
					row.Cells.Add(export, cell);
				}
			}
		}
		ApplyRows(preview.Rows.Where(r => r.Cells.Count > 0).ToList(), found, calculator, reference);
		return preview;
	}

	/// <summary>Excel and XML readers can return a line break as LF even when the original used CR or CRLF.</summary>
	private static string ComparableText(string text) => text.Trim().Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

	private sealed record StructureEdit(int Column, FieldChange Change, List<RoundTripRow> Contributors, HashSet<string> Fields);

	/// <summary>Runs the same field rules in preview and at save, using only the rows still eligible at that point.</summary>
	private static void ApplyRows(List<RoundTripRow> rows, Dictionary<Guid, AssessmentFile> files, AssessmentCalculator calculator, ReferenceData reference)
	{
		foreach (IGrouping<Guid, RoundTripRow> group in rows.GroupBy(r => r.PropertyID))
		{
			AssessmentFile working = files[group.First().AssessmentID.Value].CopyForFieldChanges();
			List<StructureEdit> shared = ResolveStructure(group, working, calculator, reference);
			foreach (RoundTripRow row in group)
			{
				if (row.Cells.Count == 0)
				{
					continue;
				}
				AssessmentFile after = files[row.AssessmentID.Value];
				AssessmentFile before = after.CopyForFieldChanges();
				// Each visit gets the same structure edits, including the editor's dependent resets and depreciation.
				FieldRules.Apply(after, shared.Select(e => e.Change), calculator);
				foreach ((int column, string cell) in row.Cells.ToList())
				{
					ExportColumn info = ExcelExport.ColumnInfo[column];
					FieldInfo field = FieldCatalog.Get(info.FieldKey);
					if (field.Model != FieldModel.Assessment)
					{
						continue;
					}
					try
					{
						string text = ToInputText(field, cell, after, reference);
						FieldInput.Apply(after, new[] { new FieldInputChange(field.Key, text) }, reference, calculator);
					}
					catch (Exception ex) when (ex is FieldInputException or FormatException or OverflowException)
					{
						Reject(row, column, ex.Message);
					}
				}
				if (row.Cells.Count == 0)
				{
					continue;
				}
				foreach (FieldDiff d in AssessmentDiff.Compare(before, after, reference))
				{
					FieldInfo f = FieldCatalog.Get(d.Key);
					if (f?.Model == FieldModel.Property && shared.LastOrDefault(e => e.Fields.Contains(d.Key))?.Contributors.Contains(row) != true)
					{
						continue;
					}
					row.Expected.Add(d);
					row.Changes.Add(new RoundTripChange(d.Key, d.Label, FieldCatalog.DisplayCanonical(f, d.OldValue, reference), FieldCatalog.DisplayCanonical(f, d.NewValue, reference)));
				}
				row.Status = row.Changes.Count > 0 ? RoundTripStatus.Changed : RoundTripStatus.Unchanged;
			}
		}
	}

	/// <summary>
	/// Resolve one column across all contributors before reading the next dependent column. A county can therefore
	/// use the state from another row, and stories and use see the same structure type the import will save.
	/// </summary>
	private static List<StructureEdit> ResolveStructure(IEnumerable<RoundTripRow> rows, AssessmentFile working, AssessmentCalculator calculator, ReferenceData reference)
	{
		List<StructureEdit> edits = new();
		ILookup<int, RoundTripRow> proposals = rows.SelectMany(r => r.Cells.Keys.Select(column => (column, r))).ToLookup(x => x.column, x => x.r);
		foreach (IGrouping<int, RoundTripRow> cells in proposals.OrderBy(g => IndexOf(FieldCatalog.Get(ExcelExport.ColumnInfo[g.Key].FieldKey))))
		{
			int column = cells.Key;
			FieldInfo field = FieldCatalog.Get(ExcelExport.ColumnInfo[column].FieldKey);
			if (field.Model != FieldModel.Property)
			{
				continue;
			}
			List<(RoundTripRow Row, object Value)> valid = new();
			foreach (RoundTripRow row in cells)
			{
				try
				{
					string text = ToInputText(field, row.Cells[column], working, reference);
					if (!field.AppliesTo(working))
					{
						throw new FieldInputException($"{field.Label} doesn't apply to this assessment.");
					}
					valid.Add((row, FieldInput.Convert(field, text, working, reference)));
				}
				catch (Exception ex) when (ex is FieldInputException or FormatException or OverflowException)
				{
					Reject(row, column, ex.Message);
				}
			}
			if (valid.Count == 0)
			{
				continue;
			}
			if (valid.Select(v => FieldCatalog.Canonical(v.Value)).Distinct().Skip(1).Any())
			{
				foreach ((RoundTripRow row, _) in valid)
				{
					Reject(row, column, "Different values were entered for the same structure.");
				}
				continue;
			}
			object value = valid[0].Value;
			PropertyRecord before = working.Property.Copy();
			FieldCatalog.SetValue(working, field, value);
			FieldRules.AfterChange(working, field.Member, calculator);
			HashSet<string> fields = AssessmentDiff.CompareProperty(before, working.Property).Select(d => d.Key).ToHashSet();
			edits.Add(new StructureEdit(column, new FieldChange(field.Key, value), valid.Select(v => v.Row).ToList(), fields));
		}

		// Don't accept half of a contradictory pair, or strand an existing choice outside the new list.
		HashSet<string> refused = proposals.Select(g => ExcelExport.ColumnInfo[g.Key].FieldKey)
			.Except(edits.Select(e => e.Change.Key)).ToHashSet();
		CheckChild("Property.StateID", "Property.CountyID");
		CheckChild("Property.MailingStateID", "Property.MailingCountyID");
		CheckChild("Property.StoryTypeID", "Property.StructureUseID");
		// Changing type or stories can itself clear a disputed field. Leave that related set alone,
		// retaining independent edits such as the address, year and inspector.
		if (edits.Any(e => e.Fields.Overlaps(refused)))
		{
			foreach (StructureEdit edit in edits.ToList())
			{
				FieldInfo field = FieldCatalog.Get(edit.Change.Key);
				if (field.Kind == FieldKind.StructureType || field.LookupType == LookupTypes.Stories || field.AppliesWhen != null)
				{
					RejectEdit(edit, "This change depends on a building choice that couldn't be used.");
				}
			}
		}
		return edits;

		void CheckChild(string parent, string child)
		{
			StructureEdit edit = edits.Find(e => e.Change.Key == parent);
			FieldInfo dependent = FieldCatalog.Get(child);
			if (edit == null || !dependent.AppliesTo(working))
			{
				return;
			}
			bool invalid = FieldCatalog.GetValue(working, dependent) is int id && !FieldCatalog.Options(dependent, working, reference).Any(o => o.Id == id);
			if (refused.Contains(child) || invalid)
			{
				RejectEdit(edit, $"Choose a matching value for {dependent.Label} too.");
			}
		}

		void RejectEdit(StructureEdit edit, string problem)
		{
			foreach (RoundTripRow row in edit.Contributors)
			{
				Reject(row, edit.Column, problem);
			}
			edits.Remove(edit);
			refused.Add(edit.Change.Key);
		}
	}

	private static void Reject(RoundTripRow row, int column, string problem)
	{
		row.Cells.Remove(column);
		row.Problems.Add($"{ExcelExport.ColumnInfo[column].Header}: {problem} Left as it is.");
	}

	/// <summary>
	/// The text <see cref="FieldInput"/> takes for this cell: a choice's name becomes its ID (it must match exactly one
	/// of the choices the editor offers now), money loses its "$" and thousands commas. Anything else is left for
	/// FieldInput to accept or refuse.
	/// </summary>
	internal static string ToInputText(FieldInfo f, string cell, AssessmentFile file, ReferenceData reference)
	{
		string text = cell.Trim();
		switch (f.Kind)
		{
			case FieldKind.Lookup:
			case FieldKind.State:
			case FieldKind.County:
			case FieldKind.StructureType:
				if (text.Length == 0)
				{
					return text;
				}
				List<int> matches = FieldCatalog.Options(f, file, reference).Where(o => string.Equals(o.Name?.Trim(), text, StringComparison.OrdinalIgnoreCase)).Select(o => o.Id).ToList();
				return matches.Count == 1
					? matches[0].ToString(CultureInfo.InvariantCulture)
					: throw new FieldInputException($"“{text}” isn't one of the choices for {f.Label}.");
			case FieldKind.Number:
				if (text.StartsWith('$'))
				{
					text = text[1..];
				}
				else if (text.StartsWith("-$", StringComparison.Ordinal))
				{
					text = "-" + text[2..];
				}
				if (text.Contains(','))
				{
					// Only a number written with thousands commas ("1,450.00"); "1,5" is not 15.
					text = Thousands.IsMatch(text) ? text.Replace(",", "") : "x";
				}
				// The database keeps a fixed number of decimals; more would be rounded after the preview showed them.
				if (System.Reflection.CustomAttributeExtensions.GetCustomAttribute<JetScaleAttribute>(f.RecordProperty) is JetScaleAttribute scale
					&& decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal number) && Math.Round(number, scale.Scale) != number)
				{
					throw new FieldInputException($"{f.Label}: use at most {scale.Scale} decimal place{(scale.Scale == 1 ? "" : "s")}.");
				}
				return text;
			default:
				return text;
		}
	}

	/// <summary>Saves the changed rows as one edit history batch, through the same save the bulk edit uses.</summary>
	public static RoundTripResult Import(SdeStore store, RoundTripPreview preview, string sourceFile)
	{
		Dictionary<Guid, RoundTripRow> expected = preview.Rows.Where(r => r.Status == RoundTripStatus.Changed).ToDictionary(r => r.AssessmentID.Value);
		Dictionary<Guid, IReadOnlyList<string>> sources = expected.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value.Expected
			.Where(d => FieldCatalog.Get(d.Key)?.Model == FieldModel.Property).Select(d => d.Key).ToList());
		string name = string.IsNullOrEmpty(sourceFile) ? "an edited Excel export" : Path.GetFileName(sourceFile);
		BulkResult result = store.SavePreviewedAssessments(sources, current =>
		{
			List<RoundTripRow> replay = new();
			foreach (AssessmentFile file in current)
			{
				Guid id = file.Assessment.AssessmentID;
				RoundTripRow row = new RoundTripRow { AssessmentID = id, PropertyID = file.Property.PropertyID };
				foreach ((int column, string cell) in expected[id].Cells)
				{
					row.Cells.Add(column, cell);
				}
				replay.Add(row);
			}
			ApplyRows(replay, current.ToDictionary(f => f.Assessment.AssessmentID), store.Calculator, store.Reference);
			foreach (RoundTripRow row in replay)
			{
				RoundTripRow original = expected[row.AssessmentID.Value];
				if (row.PropertyID != original.PropertyID || row.Problems.Count > 0 || !row.Expected.SequenceEqual(original.Expected))
				{
					throw new InvalidOperationException($"The changes for row {original.RowNumber} no longer match the preview. Open the file again to refresh it. Nothing was imported.");
				}
			}
		}, SaveContext.Batch(SaveVia.Import, "Imported edits from " + name));
		return new RoundTripResult
		{
			Changed = result.Changed,
			Locked = result.Locked.Count,
			BatchId = result.Changed > 0 ? result.BatchId : null,
		};
	}

	private static int IndexOf(FieldInfo f)
	{
		for (int i = 0; i < FieldCatalog.All.Count; i++)
		{
			if (FieldCatalog.All[i].Key == f.Key)
			{
				return i;
			}
		}
		return int.MaxValue;
	}
}
