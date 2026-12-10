using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.Core;
using Sde.Core.Depth;
using Sde.Core.Quality;

namespace Sde.App.ViewModels;

/// <summary>
/// Settings, then Methods: the limits this database's quality checks and high-water-mark estimates use (see
/// <see cref="MethodsSettings"/>). Each change is saved at once, and applies to this database on every Mac that opens it.
/// </summary>
public sealed partial class MethodsSettingsViewModel : ObservableObject
{
	private readonly AppServices _app;
	private bool _loading;

	public MethodsSettingsViewModel(AppServices app)
	{
		_app = app;
		Load();
		app.DatabaseChanged += Load;
	}

	// An empty field is null: nothing is saved until it has a number again, and the stored value stays.
	[ObservableProperty] public partial decimal? DuplicateDistanceMeters { get; set; }

	[ObservableProperty] public partial decimal? MinimumForValueCheck { get; set; }

	[ObservableProperty] public partial decimal? MadLimit { get; set; }

	[ObservableProperty] public partial decimal? NeighbourRadiusMeters { get; set; }

	[ObservableProperty] public partial decimal? MinimumNeighbours { get; set; }

	[ObservableProperty] public partial decimal? NeighbourToleranceFt { get; set; }

	[ObservableProperty] public partial decimal? HighWaterMarkToleranceFt { get; set; }

	[ObservableProperty] public partial decimal? FloodLookupMoveMeters { get; set; }

	[ObservableProperty] public partial decimal? NearThresholdMargin { get; set; }

	[ObservableProperty] public partial decimal? CostDataMaxAgeYears { get; set; }

	[ObservableProperty] public partial decimal? PhotoDistanceMeters { get; set; }

	[ObservableProperty] public partial decimal? SubstantialPercent { get; set; }

	[ObservableProperty] public partial decimal? ClosePercent { get; set; }

	[ObservableProperty] public partial decimal? NearestCount { get; set; }

	[ObservableProperty] public partial decimal? RadiusMeters { get; set; }

	[ObservableProperty] public partial decimal? Power { get; set; }

	[ObservableProperty] public partial decimal? WorstQuality { get; set; }

	/// <summary>What the last change did when it wasn't taken as typed, or null.</summary>
	[ObservableProperty]
	public partial string Message { get; set; }

	public bool HasMessage => !string.IsNullOrEmpty(Message);

	partial void OnMessageChanged(string value) => OnPropertyChanged(nameof(HasMessage));

	private static readonly HashSet<string> ValueNames = new HashSet<string>
	{
		nameof(DuplicateDistanceMeters), nameof(MinimumForValueCheck), nameof(MadLimit), nameof(NeighbourRadiusMeters), nameof(MinimumNeighbours),
		nameof(NeighbourToleranceFt), nameof(HighWaterMarkToleranceFt), nameof(FloodLookupMoveMeters), nameof(NearThresholdMargin), nameof(CostDataMaxAgeYears), nameof(PhotoDistanceMeters), nameof(SubstantialPercent), nameof(ClosePercent),
		nameof(NearestCount), nameof(RadiusMeters), nameof(Power), nameof(WorstQuality),
	};

	protected override void OnPropertyChanged(PropertyChangedEventArgs e)
	{
		base.OnPropertyChanged(e);
		if (_loading || !ValueNames.Contains(e.PropertyName))
		{
			return;
		}
		Message = null;
		// The Close line stays below the substantial threshold: Close is moved to fit, and the message says so.
		if (SubstantialPercent is decimal substantial && ClosePercent is decimal close && close >= substantial)
		{
			_loading = true;
			try
			{
				ClosePercent = substantial - 1;
				Message = e.PropertyName == nameof(ClosePercent)
					? $"The Close line must be below the substantial threshold ({substantial:0.##} percent), so it was set to {substantial - 1:0.##}."
					: $"The Close line must stay below the substantial threshold, so it was lowered to {substantial - 1:0.##}.";
			}
			finally
			{
				_loading = false;
			}
		}
		if (HasEveryValue())
		{
			try
			{
				_app.Store.SetMethods(ToSettings());
				_app.RaiseDataChanged();
			}
			catch (Exception ex) when (ex is not OutOfMemoryException)
			{
				_app.Errors.Show("Couldn't save the setting", ex);
			}
		}
	}

	private bool HasEveryValue() =>
		DuplicateDistanceMeters != null && MinimumForValueCheck != null && MadLimit != null && NeighbourRadiusMeters != null && MinimumNeighbours != null
		&& NeighbourToleranceFt != null && HighWaterMarkToleranceFt != null && FloodLookupMoveMeters != null && NearThresholdMargin != null && CostDataMaxAgeYears != null && PhotoDistanceMeters != null
		&& SubstantialPercent != null && ClosePercent != null && NearestCount != null && RadiusMeters != null && Power != null && WorstQuality != null;

	private MethodsSettings ToSettings() => new MethodsSettings
	{
		SubstantialPercent = SubstantialPercent!.Value,
		ClosePercent = ClosePercent!.Value,
		Qa = new QaOptions
		{
			DuplicateDistanceMeters = (double)DuplicateDistanceMeters!.Value,
			MinimumForValueCheck = (int)Math.Round(MinimumForValueCheck!.Value),
			MadLimit = (double)MadLimit!.Value,
			NeighbourRadiusMeters = (double)NeighbourRadiusMeters!.Value,
			MinimumNeighbours = (int)Math.Round(MinimumNeighbours!.Value),
			NeighbourToleranceFt = NeighbourToleranceFt!.Value,
			HighWaterMarkToleranceFt = HighWaterMarkToleranceFt!.Value,
			FloodLookupMoveMeters = (double)FloodLookupMoveMeters!.Value,
			NearThresholdMargin = NearThresholdMargin!.Value,
			CostDataMaxAgeYears = (int)Math.Round(CostDataMaxAgeYears!.Value),
			PhotoDistanceMeters = (double)PhotoDistanceMeters!.Value,
		},
		Marks = new HighWaterMarkOptions
		{
			NearestCount = (int)Math.Round(NearestCount!.Value),
			RadiusMeters = (double)RadiusMeters!.Value,
			Power = (double)Power!.Value,
			WorstQuality = (int)Math.Round(WorstQuality!.Value),
		},
	};

	/// <summary>Reads this database's saved limits (when the panel is made, and when another database opens).</summary>
	private void Load()
	{
		MethodsSettings m = _app.Store.GetMethods();
		_loading = true;
		try
		{
			DuplicateDistanceMeters = (decimal)m.Qa.DuplicateDistanceMeters;
			MinimumForValueCheck = m.Qa.MinimumForValueCheck;
			MadLimit = (decimal)m.Qa.MadLimit;
			NeighbourRadiusMeters = (decimal)m.Qa.NeighbourRadiusMeters;
			MinimumNeighbours = m.Qa.MinimumNeighbours;
			NeighbourToleranceFt = m.Qa.NeighbourToleranceFt;
			HighWaterMarkToleranceFt = m.Qa.HighWaterMarkToleranceFt;
			FloodLookupMoveMeters = (decimal)m.Qa.FloodLookupMoveMeters;
			NearThresholdMargin = m.Qa.NearThresholdMargin;
			CostDataMaxAgeYears = m.Qa.CostDataMaxAgeYears;
			PhotoDistanceMeters = (decimal)m.Qa.PhotoDistanceMeters;
			SubstantialPercent = m.SubstantialPercent;
			ClosePercent = m.ClosePercent;
			NearestCount = m.Marks.NearestCount;
			RadiusMeters = (decimal)m.Marks.RadiusMeters;
			Power = (decimal)m.Marks.Power;
			WorstQuality = m.Marks.WorstQuality;
			Message = null;
		}
		finally
		{
			_loading = false;
		}
	}

	/// <summary>Puts every limit back to the app's own choice.</summary>
	[RelayCommand]
	private void RestoreDefaults()
	{
		try
		{
			_app.Store.SetMethods(null);
			_app.RaiseDataChanged();
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't restore the defaults", ex);
			return;
		}
		Load();
	}
}
