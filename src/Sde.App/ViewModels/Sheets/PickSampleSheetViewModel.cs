using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.Core.Quality;

namespace Sde.App.ViewModels.Sheets;

/// <summary>
/// Review, Pick a Sample: how big a share of each inspector's assessments to pick for a second review, with the
/// count it gives. Closes with the share (in percent) when picked, and null when cancelled.
/// </summary>
public sealed partial class PickSampleSheetViewModel : SheetViewModel
{
	private readonly List<int> _perInspector;

	/// <param name="candidates">The assessments a pick may take, with their inspectors' names.</param>
	/// <param name="scope">Where they are from, in words ("September flood", or "this database").</param>
	public PickSampleSheetViewModel(IReadOnlyList<(Guid AssessmentId, string Inspector)> candidates, string scope) : base("Pick a sample for second review")
	{
		_perInspector = candidates.GroupBy(c => string.IsNullOrWhiteSpace(c.Inspector) ? ReviewSampling.NoInspector : c.Inspector.Trim(), StringComparer.OrdinalIgnoreCase)
			.Select(g => g.Count()).ToList();
		Intro = candidates.Count == 0
			? $"There are no assessments in {scope} to pick from. Final and Letter sent ones, and ones picked before, are left out."
			: $"Picks at random from each inspector's assessments in {scope}, at least one each. Final and Letter sent ones, and ones picked before, are left out.";
		Share = ReviewSampling.DefaultSharePercent;
	}

	public override SheetSize Size => SheetSize.Small;

	public string Intro { get; }

	/// <summary>The share to pick, in percent (blank until a number is typed).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Summary))]
	[NotifyCanExecuteChangedFor(nameof(PickCommand))]
	public partial decimal? Share { get; set; }

	public string Summary
	{
		get
		{
			if (Share is not decimal share || share is <= 0m or > 100m)
			{
				return "Enter a share from 1 to 100 percent.";
			}
			int picks = _perInspector.Sum(n => ReviewSampling.PickCount(n, share));
			return picks == 0 ? "Nothing to pick." : $"Picks {picks:N0} of {_perInspector.Sum():N0} assessments, from {_perInspector.Count:N0} inspector{(_perInspector.Count == 1 ? "" : "s")}.";
		}
	}

	private bool CanPick() => _perInspector.Count > 0 && Share is > 0m and <= 100m;

	[RelayCommand(CanExecute = nameof(CanPick))]
	private void Pick() => Close(Share!.Value);
}
