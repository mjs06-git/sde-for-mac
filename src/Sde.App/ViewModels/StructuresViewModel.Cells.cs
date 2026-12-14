using System.Globalization;
using Sde.Core.Assessments;
using Sde.Data;

namespace Sde.App.ViewModels;

/// <summary>Conveniences on the list's cells (Copy, Filter by this value) and the checked rows' totals.</summary>
public sealed partial class StructuresViewModel
{
	private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

	/// <summary>Totals are read from the saved assessments, so a very large selection shows the count only.</summary>
	public const int TotalsLimit = 500;

	/// <summary>"Actual cash value $1,200,000 · Damages $310,000" for the checked structures, or empty.</summary>
	public string CheckedTotalsText { get; private set; } = "";

	partial void OnCheckedCountChanged(int value) => RefreshCheckedTotals();

	/// <summary>Reads the checked rows' totals again: after a change in the count, a reload (new figures) or other rows checked in place of the same number.</summary>
	private void RefreshCheckedTotals()
	{
		string text = "";
		if (CheckedCount is > 0 and <= TotalsLimit && CheckedAssessmentIds() is { Count: > 0 } ids)
		{
			List<AssessmentFile> files = _app.Store.LoadAssessmentHeaders(ids);
			decimal cashValue = files.Sum(f => f.Assessment?.ComputedActualCashValue ?? 0m);
			decimal damages = files.Sum(f => f.Assessment?.ComputedDamages ?? 0m);
			text = $"Actual cash value {cashValue.ToString("C0", Us)} · Damages {damages.ToString("C0", Us)}";
		}
		CheckedTotalsText = text;
		OnPropertyChanged(nameof(CheckedTotalsText));
		OnPropertyChanged(nameof(CheckedText));
	}

	/// <summary>A cell's text as the list shows it, for Copy; empty for a column with no text.</summary>
	public static string CellText(StructureRowViewModel row, string key) => row == null ? "" : key switch
	{
		"Address" => row.Address,
		"Owner" => row.Owner,
		"Community" => row.Place,
		"Type" => row.Type,
		"Inspected" => row.Inspected,
		"Inspector" => row.Inspector,
		"Status" => row.Status,
		"Tags" => row.TagsText,
		"Zip" => row.Zip,
		"Parcel" => row.Parcel,
		"FirmZone" => row.FirmZone,
		"Source" => row.Source,
		"Updated" => row.Updated,
		"Damaged" => row.PercentText,
		"Result" => row.Result,
		_ => "",
	} ?? "";

	/// <summary>Whether Filter by this value works on a cell of this column (it has text, and not a date or a percent).</summary>
	public static bool CanFilterByValue(StructureRowViewModel row, string key) =>
		!string.IsNullOrWhiteSpace(CellText(row, key)) && key is not ("Damaged" or "Updated" or "Inspected");

	/// <summary>
	/// Narrows the list to the cell's value: the column's own filter where it has one (type, status, inspector, ZIP,
	/// parcel, street), otherwise the search box. Returns the value used, or null when the cell can't be filtered by.
	/// </summary>
	public string FilterByValue(StructureRowViewModel row, string key)
	{
		if (!CanFilterByValue(row, key))
		{
			return null;
		}
		string text = CellText(row, key).Trim();
		switch (key)
		{
			case "Type" when row.Summary.StructureTypeID is 1 or 2:
				TypeFilter = row.Summary.StructureTypeID!.Value;
				break;
			case "Status" when row.AssessmentID != null:
				StatusFilter = (int)AssessmentStatuses.Parse(row.Summary.Status) + 1;
				break;
			case "Inspector":
				InspectorFilter = text;
				break;
			case "Zip":
				ZipFilter = text;
				break;
			case "Parcel":
				ParcelFilter = text;
				break;
			case "Address" when !string.IsNullOrWhiteSpace(row.Summary.StreetName):
				StreetFilter = row.Summary.StreetName.Trim();
				break;
			default:
				Search = text;
				break;
		}
		return text;
	}
}
