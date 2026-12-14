using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.App.ViewModels.Editor;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Calculation;

namespace Sde.App.ViewModels.Sheets;

/// <summary>A depreciation rating to try, as the picker lists it.</summary>
public sealed record RatingChoice(int Id, string Name)
{
	public override string ToString() => Name;
}

/// <summary>One structure whose determination the change would flip: "48.2% Close → 53.6% Substantial".</summary>
public sealed record ScenarioFlip(string Address, string Change);

/// <summary>
/// Summary, then What If…: one hypothetical change applied in memory to every assessment the Summary page counts
/// (<see cref="EventScenario"/>), and the structures whose determination it would flip. Nothing is saved.
/// </summary>
public sealed partial class ScenarioSheetViewModel : SheetViewModel
{
	private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

	private readonly AppServices _app;
	private readonly IReadOnlyList<Guid> _assessmentIds;

	public ScenarioSheetViewModel(AppServices app, IReadOnlyList<Guid> assessmentIds) : base("What if")
	{
		_app = app;
		_assessmentIds = assessmentIds;
		// "Other" has no table percentage: the inspector types one.
		Ratings = app.Store.Reference.OfType(LookupTypes.DepreciationRating)
			.Where(l => l.LookupID != LookupIds.DepreciationOther)
			.Select(l => new RatingChoice(l.LookupID, l.LookupFieldName))
			.ToList();
		Rating = Ratings.FirstOrDefault();
	}

	public override SheetSize Size => SheetSize.Medium;

	public static IReadOnlyList<string> Changes { get; } = new[] { "Geographic adjustment", "Depreciation rating", "Building value up or down" };

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsRating), nameof(AmountLabel))]
	public partial string Change { get; set; } = Changes[0];

	public bool IsRating => Change == Changes[1];

	public string AmountLabel => Change == Changes[2] ? "Percent (negative lowers it)" : "Geographic adjustment to use";

	[ObservableProperty]
	public partial decimal? Amount { get; set; } = 1m;

	public IReadOnlyList<RatingChoice> Ratings { get; }

	[ObservableProperty]
	public partial RatingChoice Rating { get; set; }

	[ObservableProperty]
	public partial string ResultText { get; set; } = "";

	public ObservableCollection<ScenarioFlip> Flips { get; } = new();

	partial void OnChangeChanged(string value) => Amount = value == Changes[2] ? 10m : 1m;

	/// <summary>The change as chosen, or null when the amount can't be used.</summary>
	private ScenarioChange Chosen() => Change switch
	{
		_ when IsRating => Rating == null ? null : new ScenarioChange(ScenarioChangeKind.DepreciationRating, Rating.Id),
		_ when Change == Changes[2] => Amount is decimal pct && pct > -100m ? new ScenarioChange(ScenarioChangeKind.BuildingValuePercent, pct) : null,
		_ => Amount is decimal geo && geo > 0m ? new ScenarioChange(ScenarioChangeKind.GeographicAdjustment, geo) : null,
	};

	[RelayCommand]
	private async Task Run()
	{
		if (Chosen() is not ScenarioChange change)
		{
			_app.Dialogs.Notify("Enter an amount", "Enter a geographic adjustment above 0, or a percent above -100.");
			return;
		}
		AssessmentCalculator calculator = _app.Store.Calculator;
		MethodsSettings methods = _app.Store.GetMethods();
		JobOutcome<IReadOnlyList<ScenarioRow>> outcome = await _app.Jobs.RunAsync("Trying the change",
			(progress, ct) => EventScenario.Run(_app.Store.LoadAssessments(_assessmentIds), change, calculator, methods.SubstantialPercent), "Couldn't try the change");
		if (!outcome.Completed)
		{
			return;
		}
		IReadOnlyList<ScenarioRow> rows = outcome.Value;
		Flips.Clear();
		foreach (ScenarioRow row in rows.Where(r => r.Flips))
		{
			Flips.Add(new ScenarioFlip(AssessmentEditorViewModel.Address(row.File.Property, _app.Store.Reference, "(no address)"),
				Describe(row.Before, methods) + " → " + Describe(row.After, methods)));
		}
		int up = rows.Count(r => r.Flips && r.IsSubstantial);
		int down = Flips.Count - up;
		string how = string.Join(" and ", new[]
		{
			up > 0 ? $"{up:N0} would become substantial" : null,
			down > 0 ? $"{down:N0} would no longer be substantial" : null,
		}.Where(s => s != null));
		ResultText = Flips.Count == 0
			? $"No determination would change among {rows.Count:N0} assessments. Nothing was saved."
			: $"{Flips.Count:N0} of {rows.Count:N0} assessments would change: {how}. Nothing was saved.";
	}

	private static string Describe(CalculationResult r, MethodsSettings methods) =>
		r.PercentDamage.ToString("0.0", Us) + "% " + Determinations.Label(Determinations.Classify(r.DamageMessage, r.PercentDamage, methods.SubstantialPercent, methods.ClosePercent));
}
