using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using ClosedXML.Excel;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Interop.Internal;

namespace Sde.Interop;

/// <summary>
/// "Export Data to Excel": one row per assessment, 218 text columns.
///
/// Port of decomp/wpfSDE/wpfSDE.ImportExport/ucExcelExport.xaml(.cs) (DevExpress grid exported with
/// TextExportMode.Text) fed by BLL AssessmentService.GetAllAssessments (decomp/BLL/BLL.Service/AssessmentService.cs:41-254).
/// Column headers and order are the grid's (ucExcelExport.xaml:38-687); values are the grid's display text:
/// lookup names instead of IDs, en-US money ("$1,234.57") and number ("1,450.00") masks, short dates, and blank
/// for zero in masked number columns (the masks' NullValue="0").
///
/// Original bugs fixed:
/// <list type="bullet">
/// <item>"Additional Cost Adjustments 1-5" were always blank: the data columns were named "…Name1" + i ("…Name11"…),
/// not "…Name" + i (AssessmentService.cs:94-100). Their Item Cost also showed the unit cost (line 199).</item>
/// <item>"Attachment Name 3" was bound to "AttachmenName3" and "Other Cause of Damage" to "CuaseOfDamageDescription"
/// (ucExcelExport.xaml), so both were always blank.</item>
/// <item>"Replacement Cost per Square Foot" was bound to BaseCost (a duplicate of "Base Cost"); it now shows ReplacementCostSqFt.</item>
/// <item>Only the first 7 cost-adjustment and first 5 additional-adjustment rows fit the columns; when there are more,
/// empty rows are dropped first so filled-in adjustments are not lost. "Total Adjustments" sums all of them.</item>
/// </list>
/// </summary>
public static class ExcelExport
{
	private sealed record Column(string Header, Func<Row, string> Value, ColumnImport Import);

	private const string Calculated = "Worked out by SDE from the other values.";
	private const string ItemRows = "Item rows are added, changed and removed in the editor.";
	private const string Shapes = "Comes from the square footage shapes.";
	private const string Photos = "Photos are changed in the editor.";
	private const string Identifies = "Identifies the row, so it is never changed.";

	private static ColumnImport P(string member) => new("Property." + member, null);

	private static ColumnImport A(string member) => new("Assessment." + member, null);

	private static ColumnImport No(string reason) => new(null, reason);

	private static readonly List<Column> Columns = BuildColumns();

	/// <summary>The 218 column headers, in the original's order.</summary>
	public static IReadOnlyList<string> Headers { get; } = Columns.Select(c => c.Header).ToList();

	/// <summary>
	/// What importing an edited export does with each of the 218 columns, in order: the field it fills, or why it is left
	/// out. It is defined beside the column itself, so a new column can't be added without deciding this.
	/// </summary>
	public static IReadOnlyList<ExportColumn> ColumnInfo { get; } = Columns.Select(c => new ExportColumn(c.Header, c.Import.FieldKey, c.Import.NotImportedReason)).ToList();

	/// <summary>Writes the assessments to an .xlsx workbook (one sheet, bold frozen header row).</summary>
	public static void Write(IEnumerable<AssessmentFile> assessments, ReferenceData reference, string xlsxPath, bool leaveOutOwnerDetails = false)
	{
		using XLWorkbook wb = new XLWorkbook();
		IXLWorksheet ws = wb.Worksheets.Add("Sheet1");
		int[] longest = SheetWriter.WriteText(ws, Headers, StreamRows(Strip(assessments, leaveOutOwnerDetails), reference));
		SheetWriter.Finish(ws, Headers.Count, longestData: longest);
		if (leaveOutOwnerDetails)
		{
			wb.CustomProperties.Add(OwnersLeftOutProperty, true);
		}
		wb.SaveAs(xlsxPath);
	}

	/// <summary>The workbook custom property that marks an export written without owner details (Excel keeps it on save).</summary>
	public const string OwnersLeftOutProperty = "SDE owner details left out";

	/// <summary>True when the .xlsx at <paramref name="path"/> carries <see cref="OwnersLeftOutProperty"/>; false for any other file.</summary>
	public static bool OwnersLeftOut(string path)
	{
		try
		{
			using ZipArchive zip = ZipFile.OpenRead(path);
			using Stream custom = zip.GetEntry("docProps/custom.xml")?.Open();
			return custom != null && XDocument.Load(custom).Descendants()
				.Any(e => e.Name.LocalName == "property" && (string)e.Attribute("name") == OwnersLeftOutProperty && e.Value.Trim() == "true");
		}
		catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or XmlException or ArgumentException or NotSupportedException)
		{
			return false;
		}
	}

	/// <summary>The display text of every cell, one list per assessment, in <see cref="Headers"/> order.</summary>
	public static List<IReadOnlyList<string>> Rows(IEnumerable<AssessmentFile> assessments, ReferenceData reference, bool leaveOutOwnerDetails = false)
	{
		List<IReadOnlyList<string>> result = assessments is ICollection<AssessmentFile> coll
			? new List<IReadOnlyList<string>>(coll.Count)
			: new List<IReadOnlyList<string>>();
		foreach (IReadOnlyList<string> row in StreamRows(Strip(assessments, leaveOutOwnerDetails), reference))
		{
			result.Add(row);
		}
		return result;
	}

	/// <summary>With the owner's details left out their cells are blank; the 218 columns stay.</summary>
	private static IEnumerable<AssessmentFile> Strip(IEnumerable<AssessmentFile> assessments, bool leaveOut) =>
		leaveOut ? assessments.Select(f => f.WithoutOwnerDetails()) : assessments;

	private static IEnumerable<IReadOnlyList<string>> StreamRows(IEnumerable<AssessmentFile> assessments, ReferenceData reference)
	{
		int colCount = Columns.Count;
		foreach (AssessmentFile f in assessments)
		{
			Row row = new Row(f, reference);
			string[] cells = new string[colCount];
			for (int i = 0; i < colCount; i++)
			{
				cells[i] = Columns[i].Value(row) ?? "";
			}
			yield return cells;
		}
	}

	// ───────────────────────── Column definitions (ucExcelExport.xaml:38-687) ─────────────────────────

	private static List<Column> BuildColumns()
	{
		List<Column> c = new()
		{
			new("Structure Type", r => r.P.StructureTypeID == 1 ? "Residential" : "Non-Residential", P(nameof(PropertyRecord.StructureTypeID))),
			new("Subdivision", r => r.P.Subdivision, P(nameof(PropertyRecord.Subdivision))),
			new("Parcel", r => r.P.ParcelNumber, P(nameof(PropertyRecord.ParcelNumber))),
			new("Lot", r => r.P.LotNumber, P(nameof(PropertyRecord.LotNumber))),
			new("First Floor Elevation", r => PlainNonZero(r.P.FirstFloorElevation), P(nameof(PropertyRecord.FirstFloorElevation))),
			new("Datum", r => r.P.Datum, P(nameof(PropertyRecord.Datum))),
			new("NFIP Community ID", r => r.P.NFIPCID, P(nameof(PropertyRecord.NFIPCID))),
			new("NFIP Community Name", r => r.P.NFIPCommunityName, P(nameof(PropertyRecord.NFIPCommunityName))),
			new("Latitude", r => Coordinate(r.P.Latitude), P(nameof(PropertyRecord.Latitude))),
			new("Longitude", r => Coordinate(r.P.Longitude), P(nameof(PropertyRecord.Longitude))),
			new("Structure Owner First Name", r => r.P.OwnerFirstName, P(nameof(PropertyRecord.OwnerFirstName))),
			new("Structure Owner Last Name", r => r.P.OwnerLastName, P(nameof(PropertyRecord.OwnerLastName))),
			new("Structure Building Number", r => r.P.StreetNumber, P(nameof(PropertyRecord.StreetNumber))),
			new("Structure Street Name", r => r.P.StreetName, P(nameof(PropertyRecord.StreetName))),
			new("Structure Street Suffix", r => r.Lookup(r.P.StreetSuffixID), P(nameof(PropertyRecord.StreetSuffixID))),
			new("Structure City", r => r.P.City, P(nameof(PropertyRecord.City))),
			new("Structure State", r => r.R.StateName(r.P.StateID), P(nameof(PropertyRecord.StateID))),
			new("Structure Zip Code", r => Zip(r.P.ZipCode), P(nameof(PropertyRecord.ZipCode))),
			new("Structure Main Phone", r => r.P.PhoneNumber, P(nameof(PropertyRecord.PhoneNumber))),
			new("Structure Cell Phone", r => r.P.CellPhone, P(nameof(PropertyRecord.CellPhone))),
			new("Structure County/Parish", r => r.R.CountyName(r.P.CountyID), P(nameof(PropertyRecord.CountyID))),
			new("Mailing Owner First Name", r => r.P.MailingOwnerFirstName, P(nameof(PropertyRecord.MailingOwnerFirstName))),
			new("Mailing Owner Last Name", r => r.P.MailingOwnerLastName, P(nameof(PropertyRecord.MailingOwnerLastName))),
			new("Mailing House Number", r => r.P.MailingStreetNumber, P(nameof(PropertyRecord.MailingStreetNumber))),
			new("Mailing Street Name", r => r.P.MailingStreetName, P(nameof(PropertyRecord.MailingStreetName))),
			new("Mailing Street Suffix", r => r.Lookup(r.P.MailingStreetSuffixID), P(nameof(PropertyRecord.MailingStreetSuffixID))),
			new("Mailing City", r => r.P.MailingCity, P(nameof(PropertyRecord.MailingCity))),
			new("Mailing State", r => r.R.StateName(r.P.MailingStateID), P(nameof(PropertyRecord.MailingStateID))),
			new("Mailing Zip Code", r => Zip(r.P.MailingZipCode), P(nameof(PropertyRecord.MailingZipCode))),
			new("Mailing Phone Number", r => r.P.MailingPhoneNumber, P(nameof(PropertyRecord.MailingPhoneNumber))),
			new("Mailing County/Parish", r => r.R.CountyName(r.P.MailingCountyID), P(nameof(PropertyRecord.MailingCountyID))),
			new("Mailing Care Of", r => r.P.MailingCareOf, P(nameof(PropertyRecord.MailingCareOf))),
			new("Residential Type (Only for Residential Structures)", r => r.Lookup(r.P.ResidenceTypeID), P(nameof(PropertyRecord.ResidenceTypeID))),
			new("Foundation (Only for Residential Structures)", r => r.Lookup(r.P.FoundationTypeID), P(nameof(PropertyRecord.FoundationTypeID))),
			new("Superstructure (Only for Residential Structures)", r => r.Lookup(r.P.SuperStructureTypeID), P(nameof(PropertyRecord.SuperStructureTypeID))),
			new("Roof Covering (Only for Residential Structures)", r => r.Lookup(r.P.RoofCoveringTypeID), P(nameof(PropertyRecord.RoofCoveringTypeID))),
			new("Exterior Finish (Only for Residential Structures)", r => r.Lookup(r.P.ExteriorFinishTypeID), P(nameof(PropertyRecord.ExteriorFinishTypeID))),
			new("Heating and Cooling (Only for Residential Structures)", r => r.Lookup(r.P.HVACTypeID), P(nameof(PropertyRecord.HVACTypeID))),
			new("Number of Stories", r => r.Lookup(r.P.StoryTypeID), P(nameof(PropertyRecord.StoryTypeID))),
			new("Structure Use (Only for Non-Residential Structures)", r => r.Lookup(r.P.StructureUseID), P(nameof(PropertyRecord.StructureUseID))),
			new("Sprinkler System (Only for Non-Residential Structures)", r => r.Lookup(r.P.SprinklerSystem), P(nameof(PropertyRecord.SprinklerSystem))),
			new("Conveyance (Only for Non-Residential Structures)", r => r.Lookup(r.P.Conveyance), P(nameof(PropertyRecord.Conveyance))),
			new("Year of Construction", r => r.P.YearOfConstruction?.ToString(), P(nameof(PropertyRecord.YearOfConstruction))),
			new("Quality", r => r.Lookup(r.P.StructureQualityID), P(nameof(PropertyRecord.StructureQualityID))),
			new("Structure Information", r => r.P.StructureInformation, P(nameof(PropertyRecord.StructureInformation))),
			new("Cause of Damage", r => r.Lookup(r.A.CauseofDamageID), A(nameof(AssessmentRecord.CauseofDamageID))),
			new("Date of Damage", r => Text.ShortDate(r.A.DateDamageOccurred), A(nameof(AssessmentRecord.DateDamageOccurred))),
			new("Duration of Flood", r => Number2(r.A.DurationOfFlood), A(nameof(AssessmentRecord.DurationOfFlood))),
			new("Measure for Duration of Flood", r => r.Lookup(r.A.DurationOfFloodUnitsID), A(nameof(AssessmentRecord.DurationOfFloodUnitsID))),
			new("Flood Elevation", r => PlainNonZero(r.A.DepthOfFlood), A(nameof(AssessmentRecord.DepthOfFlood))),
			new("Est. Depth of Flood Above Lowest Floor", r => Number2(r.A.DepthOfFloodAboveFFE), A(nameof(AssessmentRecord.DepthOfFloodAboveFFE))),
			new("Other Cause of Damage", r => r.A.CauseOfDamageDescription, A(nameof(AssessmentRecord.CauseOfDamageDescription))),
			new("Inspector Name", r => r.A.InspectorName, A(nameof(AssessmentRecord.InspectorName))),
			new("Assessment Date", r => Text.ShortDate(r.A.DateofInspection), A(nameof(AssessmentRecord.DateofInspection))),
			new("Inspector Phone Number", r => r.A.InspectorPhoneNumber, A(nameof(AssessmentRecord.InspectorPhoneNumber))),
			new("FIRM Panel Number", r => r.P.FIRMPanelNumber, P(nameof(PropertyRecord.FIRMPanelNumber))),
			new("Suffix", r => r.P.PanelSuffix, P(nameof(PropertyRecord.PanelSuffix))),
			new("Date of FIRM Panel", r => Text.ShortDate(r.P.FIRMPanelDate), P(nameof(PropertyRecord.FIRMPanelDate))),
			new("FIRM Zone", r => r.Lookup(r.P.FIRMZone), P(nameof(PropertyRecord.FIRMZone))),
			new("Base Flood Elevation", r => Number2(r.P.BFE), P(nameof(PropertyRecord.BFE))),
			new("Regulatory Floodway", r => r.Lookup(r.P.RegulatoryFloodway), P(nameof(PropertyRecord.RegulatoryFloodway))),
			new("Community Information", r => r.P.CommunityInformation, P(nameof(PropertyRecord.CommunityInformation))),
			new("Total Square Footage", r => Number2(r.P.SquareFootage), No(Shapes)),
			new("Geographic Adjustment", r => Text.Plain(r.A.GeographicAdjustment), A(nameof(AssessmentRecord.GeographicAdjustment))),
			new("Base Cost", r => Money(r.A.BaseCost), A(nameof(AssessmentRecord.BaseCost))),
		};

		for (int i = 1; i <= 7; i++)
		{
			int k = i - 1;
			// The XAML says "Item Cost" for adjustments 1-3 and "Element Cost" for 4-7.
			string cost = i <= 3 ? "Item Cost" : "Element Cost";
			c.Add(new($"Cost Adjustment {i} Name", r => r.Cost(k) is { } x ? r.Lookup(x.CostAdjustmentLookupID) : "", No(ItemRows)));
			c.Add(new($"Cost Adjustment {i} Quantity", r => Number2(r.Cost(k)?.Quantity), No(ItemRows)));
			c.Add(new($"Cost Adjustment {i} Unit", r => r.Cost(k)?.Units, No(ItemRows)));
			c.Add(new($"Cost Adjustment {i} Unit Cost", r => Money(r.Cost(k)?.UnitCost), No(ItemRows)));
			c.Add(new($"Cost Adjustment {i} {cost}", r => Money(r.Cost(k)?.TotalCost), No(ItemRows)));
		}

		for (int i = 1; i <= 5; i++)
		{
			int k = i - 1;
			c.Add(new($"Additional Cost Adjustments {i} Name", r => r.Extra(k)?.AdjustmentName, No(ItemRows)));
			c.Add(new($"Additional Cost Adjustments {i} Quantity", r => Number2(r.Extra(k)?.Quantity), No(ItemRows)));
			c.Add(new($"Additional Cost Adjustments {i} Unit Cost", r => Money(r.Extra(k)?.UnitCost), No(ItemRows)));
			c.Add(new($"Additional Cost Adjustments {i} Item Cost", r => Money(r.Extra(k)?.TotalCost), No(ItemRows)));
		}

		c.AddRange(new Column[]
		{
			new("Replacement Cost", r => Money(r.A.ReplacementCost), No(Calculated)),
			new("Cost Data Reference", r => r.A.CostData, A(nameof(AssessmentRecord.CostData))),
			new("Cost Data Date", r => Text.ShortDate(r.A.CostDataDate), A(nameof(AssessmentRecord.CostDataDate))),
			// Bound to "ComputedDamages", which GetAllAssessments overwrote with the sum of the adjustments (AssessmentService.cs:210).
			new("Total Adjustments", r => Money(r.TotalAdjustments), No(Calculated)),
			new("Replacement Cost per Square Foot", r => Money(r.A.ReplacementCostSqFt), No(Calculated)),
			new("Depreciation Determination", r => r.Lookup(r.A.DepreciationRatingID), A(nameof(AssessmentRecord.DepreciationRatingID))),
			new("Depreciation Percentage", r => Number2(r.A.DepreciationValue), A(nameof(AssessmentRecord.DepreciationValue))),
			new("Depreciation Explanation", r => r.A.DepreciationExplanation, A(nameof(AssessmentRecord.DepreciationExplanation))),
			new("Computed Actual Cash Value", r => Money(r.A.ComputedActualCashValue), No(Calculated)),
		});

		for (int i = 1; i <= 12; i++)
		{
			int k = i - 1;
			c.Add(new($"Damage Element {i} Name", r => r.Element(k)?.ElementName, No(ItemRows)));
			c.Add(new($"Damage Element {i} Percent Damaged", r => Number2(r.Element(k)?.UserDamage), No(ItemRows)));
			c.Add(new($"Damage Element {i} Element Percentage", r => Number2(r.Element(k)?.ElementPercentage), No(Calculated)));
			c.Add(new($"Damage Element {i} Element Cost", r => r.Element(k) is { } e ? Money(Text.ParseDecimal(e.ItemCost) ?? 0m) : "", No(Calculated)));
			c.Add(new($"Damage Element {i} Value", r => r.Element(k) is { } e ? Money(Text.ParseDecimal(e.DamageValues) ?? 0m) : "", No(Calculated)));
		}

		c.AddRange(new Column[]
		{
			new("Computed Damages", r => Money(r.A.TotalEstimatedDamages), No(Calculated)),
			new("Value of Structure", r => r.Lookup(r.A.ValueOfBuildingID), A(nameof(AssessmentRecord.ValueOfBuildingID))),
			new("Cost of Repair", r => r.Lookup(r.A.CostOfRepairsID), A(nameof(AssessmentRecord.CostOfRepairsID))),
			new("Percent Damaged", r => Number2(r.A.PercentDamage), No(Calculated)),
			new("Percent Pre-Existing Improvements", r => Number2(r.A.ExistingImprovementPercent), A(nameof(AssessmentRecord.ExistingImprovementPercent))),
			new("Appraisal", r => Money(r.A.MarketAppraisal), A(nameof(AssessmentRecord.MarketAppraisal))),
			new("Tax Assessed Value", r => Money(r.A.TaxAssessedValue), A(nameof(AssessmentRecord.TaxAssessedValue))),
			new("Tax Factor Adjustment", r => Number2(r.A.FactorAdjustment), A(nameof(AssessmentRecord.FactorAdjustment))),
			new("Tax Value", r => Money((r.A.TaxAssessedValue ?? 0m) * (r.A.FactorAdjustment ?? 0m)), No(Calculated)),
			new("Contractor Value", r => Money(r.A.ContractorEstimate), A(nameof(AssessmentRecord.ContractorEstimate))),
			new("Community Value", r => Money(r.A.CommunityEstimate), A(nameof(AssessmentRecord.CommunityEstimate))),
			new("Damage Message", r => r.A.DamageMessage == "Make Selection..." ? "" : r.A.DamageMessage, No(Calculated)),
			new("Damage Undetermined", r => r.A.PhysicalDamage ? "Yes" : "No", A(nameof(AssessmentRecord.PhysicalDamage))),
			new("Damage Undetermined Message", r => r.A.UndeterminedDamageTypeID is > 0 ? r.Lookup(r.A.UndeterminedDamageTypeID) : "", A(nameof(AssessmentRecord.UndeterminedDamageTypeID))),
			new("Repair Reconstruction Percentage", r => r.A.RepairReconstructPercent is decimal d && d != 0m ? Text.Number1(d) : "", No(Calculated)),
		});

		for (int i = 1; i <= 4; i++)
		{
			int k = i - 1;
			// The original put the file name in both Name and Path (AssessmentService.cs:166-167).
			c.Add(new($"Attachment Name {i}", r => r.Attachment(k)?.FileName, No(Photos)));
			c.Add(new($"Attachment Path {i}", r => r.Attachment(k)?.FileName, No(Photos)));
			c.Add(new($"Attachment Description {i}", r => r.Attachment(k)?.Description, No(Photos)));
		}

		c.Add(new("PropertyID", r => r.P.PropertyID.ToString(), No(Identifies)));
		c.Add(new("AssessmentID", r => r.A.AssessmentID.ToString(), No(Identifies)));
		return c;
	}

	// ───────────────────────── Formats ─────────────────────────

	/// <summary>Masked money column: blank for null and for 0 (the mask's NullValue).</summary>
	private static string Money(decimal? v) => v is decimal d && d != 0m ? Text.Money(d) : "";

	/// <summary>Masked "###,###,##0.00" column: blank for null and for 0.</summary>
	private static string Number2(decimal? v) => v is decimal d && d != 0m ? Text.Number2(d) : "";

	/// <summary>Latitude/longitude ("0#.######" mask): up to 6 decimals; blank for null and 0.</summary>
	private static string Coordinate(decimal? v) => v is decimal d && d != 0m ? d.ToString("0.######", Text.Us) : "";

	/// <summary>Unmasked columns that GetAllAssessments blanked when zero (FirstFloorElevation, DepthOfFlood).</summary>
	private static string PlainNonZero(decimal? v) => v is decimal d && d != 0m ? Text.Plain(d) : "";

	/// <summary>Mask "00000-9999": a 9-digit ZIP shows as 12345-6789; anything else as entered.</summary>
	private static string Zip(string zip)
	{
		if (string.IsNullOrWhiteSpace(zip))
		{
			return "";
		}
		ReadOnlySpan<char> trimmed = zip.AsSpan().Trim();
		Span<char> digits = stackalloc char[10];
		int count = 0;
		bool onlyDigitsOrDash = true;
		for (int i = 0; i < trimmed.Length; i++)
		{
			char ch = trimmed[i];
			if (char.IsDigit(ch))
			{
				if (count < digits.Length)
				{
					digits[count] = ch;
				}
				count++;
			}
			else if (ch != '-')
			{
				onlyDigitsOrDash = false;
			}
		}
		if (count == 9 && onlyDigitsOrDash)
		{
			Span<char> formatted = stackalloc char[10];
			digits.Slice(0, 5).CopyTo(formatted);
			formatted[5] = '-';
			digits.Slice(5, 4).CopyTo(formatted.Slice(6));
			return new string(formatted);
		}
		return trimmed.Length == zip.Length ? zip : trimmed.ToString();
	}

	// ───────────────────────── One assessment ─────────────────────────

	private sealed class Row
	{
		private readonly List<CostAdjustmentResultRecord> _costs;
		private readonly List<AdditionalAdjustmentRecord> _extras;
		private readonly List<ElementPercentageRecord> _elements;
		private readonly List<AttachmentRecord> _attachments;

		public Row(AssessmentFile file, ReferenceData reference)
		{
			R = reference;
			P = file.Property ?? new PropertyRecord();
			A = file.Assessment ?? new AssessmentRecord();
			List<CostAdjustmentResultRecord> costs = file.CostAdjustments;
			List<AdditionalAdjustmentRecord> rawExtras = file.AdditionalAdjustments;
			List<AdditionalAdjustmentRecord> extras = rawExtras == null || rawExtras.Count == 0
				? null
				: rawExtras.Count == 1 ? rawExtras : rawExtras.OrderBy(x => x.zOrder ?? int.MaxValue).ToList();
			// AssessmentService.cs:177-212 summed the adjustments it showed; all rows are summed here.
			decimal sum = 0m;
			if (costs != null)
			{
				for (int i = 0; i < costs.Count; i++)
				{
					sum += costs[i].TotalCost ?? 0m;
				}
			}
			if (extras != null)
			{
				for (int i = 0; i < extras.Count; i++)
				{
					sum += extras[i].TotalCost ?? 0m;
				}
			}
			TotalAdjustments = sum;
			_costs = costs == null || costs.Count == 0 ? null : Fit(costs, 7, static x => (x.Quantity ?? 0m) != 0m || (x.UnitCost ?? 0m) != 0m || (x.TotalCost ?? 0m) != 0m);
			_extras = extras == null || extras.Count == 0 ? null : Fit(extras, 5, static x => !string.IsNullOrWhiteSpace(x.AdjustmentName) || (x.Quantity ?? 0m) != 0m || (x.UnitCost ?? 0m) != 0m || (x.TotalCost ?? 0m) != 0m);
			_elements = file.ElementPercentages;
			if (file.Attachments != null && file.Attachments.Count > 0)
			{
				List<AttachmentRecord> active = new List<AttachmentRecord>(Math.Min(4, file.Attachments.Count));
				for (int i = 0; i < file.Attachments.Count && active.Count < 4; i++)
				{
					if (file.Attachments[i].Active)
					{
						active.Add(file.Attachments[i]);
					}
				}
				_attachments = active;
			}
		}

		public ReferenceData R { get; }
		public PropertyRecord P { get; }
		public AssessmentRecord A { get; }
		public decimal TotalAdjustments { get; }

		public string Lookup(int? id) => R.LookupName(id) ?? "";

		public CostAdjustmentResultRecord Cost(int i) => _costs != null && i < _costs.Count ? _costs[i] : null;
		public AdditionalAdjustmentRecord Extra(int i) => _extras != null && i < _extras.Count ? _extras[i] : null;
		public ElementPercentageRecord Element(int i) => _elements != null && i < _elements.Count && i < 12 ? _elements[i] : null;
		public AttachmentRecord Attachment(int i) => _attachments != null && i < _attachments.Count ? _attachments[i] : null;

		/// <summary>Keeps the rows' order; when there are more rows than columns, empty rows go first.</summary>
		private static List<T> Fit<T>(List<T> rows, int max, Func<T, bool> hasData)
		{
			if (rows.Count <= max)
			{
				return rows;
			}
			List<T> list = new List<T>(rows);
			for (int i = list.Count - 1; i >= 0 && list.Count > max; i--)
			{
				if (!hasData(list[i]))
				{
					list.RemoveAt(i);
				}
			}
			if (list.Count > max)
			{
				list.RemoveRange(max, list.Count - max);
			}
			return list;
		}
	}
}

/// <summary>An export column and what importing an edited export does with it (see <see cref="ExcelExport.ColumnInfo"/>).</summary>
/// <param name="Header">The column's header.</param>
/// <param name="FieldKey">The <see cref="Sde.Core.Assessments.FieldCatalog"/> key of the field it fills, or null when it is not imported.</param>
/// <param name="NotImportedReason">Why it is not imported, in plain English (null when it is).</param>
public sealed record ExportColumn(string Header, string FieldKey, string NotImportedReason)
{
	public bool IsImported => FieldKey != null;
}

/// <summary>The import half of an export column's definition.</summary>
internal sealed record ColumnImport(string FieldKey, string NotImportedReason);
