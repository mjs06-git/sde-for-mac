using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.Core.Assessments;
using Sde.Core.Improvements;
using Sde.Data;
using Sde.Reports;
using Sde.Reports.Letters;

namespace Sde.App.ViewModels;

/// <summary>Where the owner letter templates live.</summary>
public static class LetterTemplateLocation
{
	public const string FolderName = "Letter Templates";

	/// <summary>
	/// Application Support/SDE/Letter Templates, or a folder next to the database when SDE_DATABASE chose it (so a test
	/// or training session keeps everything it writes in one place). Kept outside the database, so the templates carry
	/// over to a new database.
	/// </summary>
	public static string Folder(AppServices app)
	{
		string forced = Environment.GetEnvironmentVariable("SDE_DATABASE");
		string parent = !string.IsNullOrEmpty(forced) && app.Store != null
			? Path.GetDirectoryName(app.Store.Database.FilePath)
			: Path.GetDirectoryName(SdeDatabase.DefaultPath);
		return Path.Combine(parent!, FolderName);
	}

	/// <summary>The .docx files in the folder, by name (Word's "~$" lock files left out).</summary>
	public static IReadOnlyList<string> Templates(string folder) =>
		Directory.Exists(folder)
			? Directory.GetFiles(folder, "*.docx").Select(Path.GetFileName).Where(n => !n.StartsWith("~$", StringComparison.Ordinal))
				.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList()
			: Array.Empty<string>();
}

/// <summary>
/// The Settings page's sections for v2.0's outputs: substantial improvement rules, owner letter templates, and
/// cumulative damage. The SI and cumulative rules are kept in the database (they belong to the community whose data
/// it is); the letter templates are files in a folder. Saved as they change.
/// </summary>
public sealed partial class OutputSettingsViewModel : ObservableObject
{
	private readonly AppServices _app;
	private readonly bool _loading;

	public OutputSettingsViewModel(AppServices app)
	{
		_app = app;
		_loading = true;
		SiSettings si = app.Store.GetSiSettings();
		SiThreshold = si.ThresholdPercent;
		SiLookbackYears = si.LookbackYears;
		SiIncludePrior = si.IncludePriorProjects;
		_logo = app.Store.GetReportLogo();
		_previewLogo = ReportLogo.IsUsable(_logo) ? ReportLogo.Normalized(_logo) : null;
		CumulativeSettings cu = app.Store.GetCumulativeSettings();
		CumulativeEnabled = cu.Enabled;
		CumulativeMethodIndex = cu.Method == CumulativeMethod.TotalDamageOverCurrentValue ? 1 : 0;
		CumulativeLookbackYears = cu.LookbackYears;
		CumulativeThreshold = cu.ThresholdPercent;
		DetailLayout layout = DetailLayout.Load(app.Store);
		foreach (DetailSection section in layout.Order.Distinct().Concat(DetailLayout.DefaultOrder.Except(layout.Order)))
		{
			DetailRows.Add(new DetailSectionRow(section, !layout.LeftOut.Contains(section), SaveDetailLayout));
		}
		PhotosPerPageIndex = layout.PhotosPerPage == 6 ? 2 : layout.PhotosPerPage == 4 ? 1 : 0;
		_loading = false;
		foreach (DeadlineRule r in app.Store.GetDeadlineRules())
		{
			DeadlineRows.Add(new DeadlineRuleRow(r, SaveDeadlineRules));
		}
		RefreshDeadlinePreview();
		LoadTemplates();
	}

	// ───────────── Compliance deadlines ─────────────

	public ObservableCollection<DeadlineRuleRow> DeadlineRows { get; } = new();

	[ObservableProperty]
	public partial string DeadlinePreviewText { get; set; }

	private void SaveDeadlineRules()
	{
		_app.Store.SetDeadlineRules(DeadlineRows.Select(r => r.ToRule()));
		RefreshDeadlinePreview();
	}

	private void RefreshDeadlinePreview()
	{
		int n = _app.Store.CountDeadlineRuleMatches();
		DeadlinePreviewText = n == 0
			? "No open case without a deadline would get one from these rules."
			: $"{n} open case{(n == 1 ? "" : "s")} without a deadline would get one from these rules.";
	}

	/// <summary>Gives the open cases that have no deadline the one the rules say. A deadline someone typed is never changed.</summary>
	[RelayCommand]
	private void RecalculateDeadlines()
	{
		int n = _app.Store.RecalculateDeadlines();
		RefreshDeadlinePreview();
		_app.Dialogs.Notify("Recalculate deadlines", n == 0
			? "No case needed a deadline."
			: $"Set the deadline on {n} case{(n == 1 ? "" : "s")}. Deadlines already on a case were not changed.");
	}

	// ───────────── Substantial improvement ─────────────

	/// <summary>Percent of market value at which improvements are substantial (NFIP minimum 50).</summary>
	[ObservableProperty]
	public partial decimal? SiThreshold { get; set; }

	/// <summary>Years of earlier projects counted with a new one (0 = this project only).</summary>
	[ObservableProperty]
	public partial decimal? SiLookbackYears { get; set; }

	[ObservableProperty]
	public partial bool SiIncludePrior { get; set; }

	partial void OnSiThresholdChanged(decimal? value) => SaveSi();

	partial void OnSiLookbackYearsChanged(decimal? value) => SaveSi();

	partial void OnSiIncludePriorChanged(bool value) => SaveSi();

	private void SaveSi()
	{
		if (_loading)
		{
			return;
		}
		_app.Store.SetSiSettings(new SiSettings
		{
			ThresholdPercent = SiThreshold is decimal t && t > 0m ? t : 50m,
			LookbackYears = SiLookbackYears is decimal y && y > 0m ? (int)y : 0,
			IncludePriorProjects = SiIncludePrior,
		});
	}

	// ───────────── Owner letters ─────────────

	public string TemplatesFolder => LetterTemplateLocation.Folder(_app);

	public ObservableCollection<string> Templates { get; } = new();

	public bool HasTemplates => Templates.Count > 0;

	public string TemplatesText => Templates.Count == 0
		? "No Templates"
		: $"{Templates.Count} template{(Templates.Count == 1 ? "" : "s")}: {string.Join(", ", Templates)}";

	private void LoadTemplates()
	{
		Templates.Clear();
		foreach (string t in LetterTemplateLocation.Templates(TemplatesFolder))
		{
			Templates.Add(t);
		}
		OnPropertyChanged(nameof(HasTemplates));
		OnPropertyChanged(nameof(TemplatesText));
	}

	/// <summary>Writes the three starter templates into the folder, leaving any that are already there (and edited) alone.</summary>
	[RelayCommand]
	private void CreateStarterTemplates()
	{
		int before = LetterTemplateLocation.Templates(TemplatesFolder).Count;
		try
		{
			LetterTemplates.WriteStarterTemplates(TemplatesFolder);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't create the starter templates", ex);
			return;
		}
		LoadTemplates();
		int added = Templates.Count - before;
		_app.Dialogs.Notify("Starter templates", added == 0
			? "The starter templates are already in the folder, so nothing was changed."
			: $"Added {added} starter template{(added == 1 ? "" : "s")}. Review and adapt them with your community's counsel before you send any letters.");
	}

	[RelayCommand]
	private void ShowTemplatesFolder()
	{
		Directory.CreateDirectory(TemplatesFolder);
		_app.Dialogs.Reveal(TemplatesFolder);
		LoadTemplates();
	}

	// ───────────── Cumulative damage ─────────────

	[ObservableProperty]
	public partial bool CumulativeEnabled { get; set; }

	/// <summary>0: add up each event's percent damaged; 1: total repair cost over the current value.</summary>
	[ObservableProperty]
	public partial int CumulativeMethodIndex { get; set; }

	[ObservableProperty]
	public partial decimal? CumulativeLookbackYears { get; set; }

	[ObservableProperty]
	public partial decimal? CumulativeThreshold { get; set; }

	public static IReadOnlyList<string> CumulativeMethods { get; } = new[]
	{
		"Add up each event's percent damaged",
		"Total repair cost over the current building value",
	};

	partial void OnCumulativeEnabledChanged(bool value) => SaveCumulative();

	partial void OnCumulativeMethodIndexChanged(int value) => SaveCumulative();

	partial void OnCumulativeLookbackYearsChanged(decimal? value) => SaveCumulative();

	partial void OnCumulativeThresholdChanged(decimal? value) => SaveCumulative();

	private void SaveCumulative()
	{
		if (_loading)
		{
			return;
		}
		_app.Store.SetCumulativeSettings(new CumulativeSettings
		{
			Enabled = CumulativeEnabled,
			Method = CumulativeMethodIndex == 1 ? CumulativeMethod.TotalDamageOverCurrentValue : CumulativeMethod.SumOfPercents,
			LookbackYears = CumulativeLookbackYears is decimal y && y > 0m ? (int)y : 0,
			ThresholdPercent = CumulativeThreshold is decimal t && t > 0m ? t : 50m,
		});
	}

	// ───────────── Detail report layout ─────────────

	public ObservableCollection<DetailSectionRow> DetailRows { get; } = new();

	public static IReadOnlyList<string> PhotoLayouts { get; } = new[] { "2 photos (default and additional)", "4 photos, all of them", "6 photos, all of them" };

	/// <summary>0, 1, 2: 2, 4 or 6 photos on a page.</summary>
	[ObservableProperty]
	public partial int PhotosPerPageIndex { get; set; }

	partial void OnPhotosPerPageIndexChanged(int value) => SaveDetailLayout();

	[RelayCommand]
	private void MoveSectionUp(DetailSectionRow row) => MoveSection(row, -1);

	[RelayCommand]
	private void MoveSectionDown(DetailSectionRow row) => MoveSection(row, 1);

	private void MoveSection(DetailSectionRow row, int by)
	{
		int at = DetailRows.IndexOf(row);
		if (at >= 0 && at + by >= 0 && at + by < DetailRows.Count)
		{
			DetailRows.Move(at, at + by);
			SaveDetailLayout();
		}
	}

	private void SaveDetailLayout()
	{
		if (_loading)
		{
			return;
		}
		new DetailLayout
		{
			Order = DetailRows.Select(r => r.Section).ToList(),
			LeftOut = DetailRows.Where(r => !r.Included).Select(r => r.Section).ToList(),
			PhotosPerPage = PhotosPerPageIndex == 2 ? 6 : PhotosPerPageIndex == 1 ? 4 : 2,
		}.Save(_app.Store);
	}

	// ───────────── Report logo ─────────────

	private byte[] _logo;
	private byte[] _previewLogo;

	/// <summary>True when this database has a logo for its reports.</summary>
	public bool HasLogo => _logo != null;

	/// <summary>The logo, small, beside its buttons (null when there is none or it can't be shown).</summary>
	public Avalonia.Media.Imaging.Bitmap LogoPreview
	{
		get
		{
			if (_previewLogo == null)
			{
				return null;
			}
			try
			{
				return Avalonia.Media.Imaging.Bitmap.DecodeToHeight(new MemoryStream(_previewLogo), 64);
			}
			catch (Exception ex) when (ex is not OutOfMemoryException)
			{
				return null;
			}
		}
	}

	/// <summary>Puts a PNG or JPEG at the left of every PDF report's header, for this database.</summary>
	[RelayCommand]
	private async Task ChooseLogo()
	{
		IReadOnlyList<string> files = await _app.Dialogs.PickFilesAsync("Choose a logo for reports", false, "PNG or JPEG image", "*.png", "*.jpg", "*.jpeg");
		if (files == null || files.Count == 0)
		{
			return;
		}
		byte[] bytes = new FileInfo(files[0]).Length <= Sde.Reports.ReportLogo.MaxBytes ? File.ReadAllBytes(files[0]) : null;
		// Kept re-encoded, so a PNG or JPEG the PDF writer can't embed still shows on every report.
		byte[] logo = Sde.Reports.ReportLogo.IsUsable(bytes) ? Sde.Reports.ReportLogo.Normalized(bytes) : null;
		if (logo == null || logo.Length > Sde.Reports.ReportLogo.MaxBytes)
		{
			_app.Dialogs.Notify("Logo Not Used", "Choose a complete PNG or JPEG of 1 MB or less, up to 8,192 pixels per side and 25 megapixels in total.", isError: true);
			return;
		}
		SetLogo(logo);
	}

	[RelayCommand]
	private void RemoveLogo() => SetLogo(null);

	private void SetLogo(byte[] logo)
	{
		_app.Store.SetReportLogo(logo);
		Sde.Reports.ReportLogo.Image = logo;
		_logo = logo;
		_previewLogo = logo;
		OnPropertyChanged(nameof(HasLogo));
		OnPropertyChanged(nameof(LogoPreview));
	}
}

/// <summary>One section of the Detail report on the Settings page: ticked to print, and moved up or down.</summary>
public sealed partial class DetailSectionRow : ObservableObject
{
	private readonly Action _changed;

	public DetailSectionRow(DetailSection section, bool included, Action changed)
	{
		Section = section;
		Included = included;
		_changed = changed;
	}

	public DetailSection Section { get; }

	[ObservableProperty]
	public partial bool Included { get; set; }

	partial void OnIncludedChanged(bool value) => _changed?.Invoke();

	public string Title => Section switch
	{
		DetailSection.Photos => "Photos",
		DetailSection.StructureInformation => "Structure, damage and NFIP information",
		DetailSection.CustomFields => "Custom fields",
		DetailSection.SquareFootage => "Square footage",
		DetailSection.CostAdjustments => "Cost adjustments",
		DetailSection.AdditionalAdjustments => "Additional adjustments and totals",
		DetailSection.ComputedActualCashValue => "Computed actual cash value",
		DetailSection.ElementPercentages => "Element percentages",
		DetailSection.PercentDamaged => "Percent damaged",
		DetailSection.DamageSummary => "Damage summary",
		DetailSection.OptionalUserData => "Optional user entered data",
		DetailSection.WhyThisNumber => "Why this number (trace page)",
		_ => "Methods appendix",
	};

	public string IncludedName => "Print " + Title;

	public string UpName => "Move " + Title + " up";

	public string DownName => "Move " + Title + " down";
}

/// <summary>One deadline rule on the Settings page: on or off, a number and days or months.</summary>
public sealed partial class DeadlineRuleRow : ObservableObject
{
	private readonly Action _changed;
	private readonly string _trigger;

	public DeadlineRuleRow(DeadlineRule rule, Action changed)
	{
		_trigger = rule.Trigger;
		Enabled = rule.Enabled;
		Amount = rule.Amount;
		UnitIndex = rule.Unit == "Months" ? 1 : 0;
		_changed = changed;
	}

	public static IReadOnlyList<string> Units { get; } = new[] { "days", "months" };

	[ObservableProperty]
	public partial bool Enabled { get; set; }

	[ObservableProperty]
	public partial decimal? Amount { get; set; }

	[ObservableProperty]
	public partial int UnitIndex { get; set; }

	public string Title => _trigger switch
	{
		DeadlineTriggers.LetterWritten => "After the substantial damage letter",
		DeadlineTriggers.AssessmentFinal => "After the assessment is Final",
		_ => "After the case is opened",
	};

	public string Explanation => _trigger switch
	{
		DeadlineTriggers.LetterWritten => "When the substantial damage letter is written for a structure, a case with no deadline gets one this long after the letter's date. A case opened later uses the letter's date.",
		DeadlineTriggers.AssessmentFinal => "When the assessment is made Final, a case with no deadline gets one this long after that date. A case opened later uses the date it became Final.",
		_ => "When a case is opened, it gets a deadline this long after the day it was opened.",
	};

	public string AmountName => Title + ": number of days or months";

	public string EnabledName => Title + ": set the deadline automatically";

	public string UnitName => Title + ": days or months";

	partial void OnEnabledChanged(bool value) => _changed?.Invoke();

	partial void OnAmountChanged(decimal? value) => _changed?.Invoke();

	partial void OnUnitIndexChanged(int value) => _changed?.Invoke();

	public DeadlineRule ToRule() => new DeadlineRule
	{
		Trigger = _trigger,
		Enabled = Enabled,
		Amount = Amount is decimal a && a >= 1m ? (int)a : 30,
		Unit = UnitIndex == 1 ? "Months" : "Days",
	};
}
