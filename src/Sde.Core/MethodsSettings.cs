using Sde.Core.Assessments;
using Sde.Core.Depth;
using Sde.Core.Quality;

namespace Sde.Core;

/// <summary>
/// One database's thresholds and the limits its quality checks and high-water-mark estimates use (Settings, Methods).
/// Reports print the values used in their Methods appendix.
/// </summary>
public sealed class MethodsSettings
{
	/// <summary>
	/// The community's substantial-damage threshold, in percent: the NFIP's 50 unless the community's ordinance sets a
	/// lower one. It decides the result on every page, report and letter; FEMA's own result at 50% is still what the
	/// calculation stores and the SDE exports carry.
	/// </summary>
	public decimal SubstantialPercent { get; init; } = Determinations.DefaultSubstantialPercent;

	/// <summary>Results from here up to <see cref="SubstantialPercent"/> are shown as Close.</summary>
	public decimal ClosePercent { get; init; } = Determinations.DefaultClosePercent;

	public QaOptions Qa { get; init; } = new QaOptions();

	public HighWaterMarkOptions Marks { get; init; } = new HighWaterMarkOptions();

	/// <summary>
	/// These settings with the thresholds kept in range: the substantial threshold above 0 and never above the NFIP's
	/// 50 (a community may be stricter, not looser), and the Close line from 0 up to below it. A stored value outside
	/// that (a hand-edited file) can't loosen a determination.
	/// </summary>
	public MethodsSettings Checked()
	{
		decimal substantial = SubstantialPercent is > 0m and <= Determinations.DefaultSubstantialPercent ? SubstantialPercent : Determinations.DefaultSubstantialPercent;
		decimal close = ClosePercent >= 0m && ClosePercent < substantial ? ClosePercent : Math.Max(0m, substantial - 10m);
		return substantial == SubstantialPercent && close == ClosePercent && Qa != null && Marks != null
			? this
			: new MethodsSettings { SubstantialPercent = substantial, ClosePercent = close, Qa = Qa ?? new QaOptions(), Marks = Marks ?? new HighWaterMarkOptions() };
	}
}
