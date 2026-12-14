using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.Data;

namespace Sde.App.ViewModels.Sheets;

/// <summary>What closing <see cref="EventSheetViewModel"/> with Delete returns.</summary>
public sealed record EventDeleted(Guid EventID);

/// <summary>
/// Adds or edits a disaster event: its name, kind, FEMA disaster number, dates, notes and the datum offset used to
/// convert high-water marks. Closes with the saved <see cref="EventRecord"/>, or <see cref="EventDeleted"/>.
/// </summary>
public sealed partial class EventSheetViewModel : SheetViewModel
{
	private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
	private readonly AppServices _app;
	private readonly EventRecord _existing;

	public EventSheetViewModel(AppServices app, EventRecord existing = null) : base(existing == null ? "New event" : "Edit event")
	{
		_app = app;
		_existing = existing;
		Name = existing?.Name;
		Kind = existing?.Kind ?? EventKinds.All[0];
		DRNumber = existing?.DRNumber;
		StartDate = existing?.StartDate;
		EndDate = existing?.EndDate;
		DatumOffset = existing?.DatumOffsetFt?.ToString("0.###", Us);
		Notes = existing?.Notes;
	}

	public override SheetSize Size => SheetSize.Medium;

	public IReadOnlyList<string> Kinds => EventKinds.All;

	public bool IsExisting => _existing != null;

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(SaveCommand))]
	public partial string Name { get; set; }

	[ObservableProperty]
	public partial string Kind { get; set; }

	/// <summary>FEMA's disaster number, e.g. "DR-4321".</summary>
	[ObservableProperty]
	public partial string DRNumber { get; set; }

	[ObservableProperty]
	public partial DateTime? StartDate { get; set; }

	[ObservableProperty]
	public partial DateTime? EndDate { get; set; }

	/// <summary>Feet added to high-water marks in another vertical datum, as typed ("0.6", "-1.2"); blank for none.</summary>
	[ObservableProperty]
	public partial string DatumOffset { get; set; }

	[ObservableProperty]
	public partial string Notes { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasError))]
	public partial string Error { get; set; }

	public bool HasError => !string.IsNullOrEmpty(Error);

	[RelayCommand(CanExecute = nameof(HasName))]
	private void Save()
	{
		decimal? offset = null;
		if (!string.IsNullOrWhiteSpace(DatumOffset))
		{
			if (!decimal.TryParse(DatumOffset.Trim(), NumberStyles.Number, Us, out decimal d) || Math.Abs(d) > 20m)
			{
				Error = "The datum offset is a number of feet between -20 and 20, for example 0.6.";
				return;
			}
			offset = d;
		}
		EventRecord e = new EventRecord
		{
			EventID = _existing?.EventID ?? Guid.Empty,
			CreatedOn = _existing?.CreatedOn,
			CreatedBy = _existing?.CreatedBy,
			Name = Name,
			Kind = Kind,
			DRNumber = DRNumber,
			StartDate = StartDate?.Date,
			EndDate = EndDate?.Date,
			DatumOffsetFt = offset,
			Notes = string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim(),
		};
		try
		{
			Close(_app.Store.SaveEvent(e));
		}
		catch (ArgumentException ex)
		{
			Error = ex.Message;
		}
	}

	/// <summary>The online source is turned on in Settings, Online services.</summary>
	public bool CanLookUpOffset => _app.Settings.UseVdatum;

	/// <summary>
	/// Asks NOAA VDatum for the NGVD 29 to NAVD 88 offset at the center of the event's mapped structures, shows the
	/// answer with its source and location, and fills the field only when the person confirms.
	/// </summary>
	[RelayCommand]
	private async Task LookUpOffset()
	{
		Error = null;
		EventRecord existing = _existing;
		// Read off the UI thread: an event can have thousands of structures.
		(List<Sde.Data.MapPointRow> points, Sde.Core.Depth.VerticalDatum marks, Sde.Core.Depth.VerticalDatum structures) = await Task.Run(() =>
		{
			HashSet<Guid> members = existing == null ? new() : _app.Store.AssessmentsInEvent(existing.EventID);
			List<Sde.Data.MapPointRow> found = _app.Store.ListMapPoints(members.Contains)
				.Where(p => p.Latitude != null && p.Longitude != null && (p.Latitude != 0 || p.Longitude != 0)).ToList();
			if (found.Count == 0)
			{
				return (found, default(Sde.Core.Depth.VerticalDatum), default(Sde.Core.Depth.VerticalDatum));
			}
			// Direction: the offset is added to the marks to reach the structures' datum (HighWaterMarks.Propose).
			Sde.Data.StoredHighWaterMarks stored = _app.Store.HighWaterMarksFor(existing.EventID);
			Sde.Core.Depth.VerticalDatum inMarks = Single((stored?.Marks ?? new List<Sde.Core.Depth.HighWaterMark>())
				.Select(m => Sde.Core.Depth.VerticalDatums.Parse(string.IsNullOrWhiteSpace(m.DatumName) ? stored.Set.DatumName : m.DatumName)));
			Dictionary<Guid, Sde.Core.Records.PropertyRecord> properties = _app.Store.GetProperties(found.Select(p => p.PropertyID));
			return (found, inMarks, Single(found.Select(p => Sde.Core.Depth.VerticalDatums.Parse(properties.GetValueOrDefault(p.PropertyID)?.Datum))));
		});
		if (points.Count == 0)
		{
			Error = "This event has no structures with coordinates yet. Add structures to the event and map them, or enter the offset yourself.";
			return;
		}
		bool navdStructures;
		if (marks == structures && marks is Sde.Core.Depth.VerticalDatum.Navd88 or Sde.Core.Depth.VerticalDatum.Ngvd29)
		{
			Error = $"The marks and the structures are both in {Sde.Core.Depth.VerticalDatums.ShortName(marks)}, so no offset is needed. Leave the field blank.";
			return;
		}
		if (marks == Sde.Core.Depth.VerticalDatum.Ngvd29 && structures == Sde.Core.Depth.VerticalDatum.Navd88)
		{
			navdStructures = true;
		}
		else if (marks == Sde.Core.Depth.VerticalDatum.Navd88 && structures == Sde.Core.Depth.VerticalDatum.Ngvd29)
		{
			navdStructures = false;
		}
		else if (await _app.Dialogs.ConfirmAsync("Which way should the marks be converted?",
			"SDE can't tell the datums of this event's high-water marks and structures apart (none are stored, or they are mixed or not NAVD 88 and NGVD 29).\n\nAre the marks in NGVD 29 and the structures in NAVD 88?", "Marks NGVD 29, structures NAVD 88"))
		{
			navdStructures = true;
		}
		else if (await _app.Dialogs.ConfirmAsync("Which way should the marks be converted?",
			"Are the marks in NAVD 88 and the structures in NGVD 29?", "Marks NAVD 88, structures NGVD 29"))
		{
			navdStructures = false;
		}
		else
		{
			return;
		}
		double lat = points.Average(p => (double)p.Latitude), lon = points.Average(p => (double)p.Longitude);
		Sde.Interop.Online.VdatumOffset answer;
		try
		{
			answer = await _app.CreateVdatumClient().GetOffsetAsync(lat, lon, CancellationToken.None);
		}
		catch (Sde.Interop.Online.OnlineServiceException ex)
		{
			Error = ex.Message;
			return;
		}
		decimal offset = (decimal)(navdStructures ? answer.OffsetFt : -answer.OffsetFt);
		string moved = offset == 0m ? "left as they are" : offset > 0m ? $"raised by {offset.ToString("0.###", Us)} ft" : $"lowered by {(-offset).ToString("0.###", Us)} ft";
		string us = answer.UncertaintyFt is double u ? $" (uncertainty about {u.ToString("0.##", Us)} ft)" : "";
		string message = $"Marks in {(navdStructures ? "NGVD 29" : "NAVD 88")} will be {moved} to match structures in {(navdStructures ? "NAVD 88" : "NGVD 29")}. "
			+ $"The offset to store is {offset.ToString("+0.###;-0.###;0", Us)} ft.\n\n"
			+ $"Source: NOAA VDatum{us}, at latitude {answer.Latitude.ToString("0.00", Us)}, longitude {answer.Longitude.ToString("0.00", Us)}, "
			+ $"the center of {points.Count:N0} mapped structure{(points.Count == 1 ? "" : "s")}.\n\n"
			+ "The offset changes across a region, so one value for the whole event is an approximation. Check it if the event covers a wide area.";
		if (await _app.Dialogs.ConfirmAsync("Use this datum offset?", message, "Use Offset"))
		{
			DatumOffset = offset.ToString("0.###", Us);
		}
	}

	/// <summary>The one datum all of them share, or Unknown when there are none, they differ, or one is unknown or another datum.</summary>
	private static Sde.Core.Depth.VerticalDatum Single(IEnumerable<Sde.Core.Depth.VerticalDatum> datums)
	{
		List<Sde.Core.Depth.VerticalDatum> all = datums.Distinct().ToList();
		return all.Count == 1 ? all[0] : Sde.Core.Depth.VerticalDatum.Unknown;
	}

	private bool HasName() => !string.IsNullOrWhiteSpace(Name);

	/// <summary>Deletes the event after asking. Its assessments stay; they just no longer belong to it.</summary>
	[RelayCommand]
	private async Task Delete()
	{
		if (_existing == null)
		{
			return;
		}
		int count = _app.Store.AssessmentsInEvent(_existing.EventID).Count;
		string what = count == 0 ? "No assessments are in it." : $"Its {count:N0} assessment{(count == 1 ? " stays" : "s stay")} in the database, in no event.";
		if (await _app.Dialogs.ConfirmAsync($"Delete \"{_existing.Label}\"?", what, "Delete event", destructive: true))
		{
			_app.Store.DeleteEvent(_existing.EventID);
			Close(new EventDeleted(_existing.EventID));
		}
	}
}

/// <summary>One event in the Manage events list.</summary>
public sealed class EventRowViewModel(EventRecord e, int count, Func<EventRecord, Task> edit)
{
	public EventRecord Event { get; } = e;

	public string Name { get; } = e.Label;

	/// <summary>"Flood · Sep 14 to Sep 20, 2026 · 12 assessments".</summary>
	public string Detail { get; } = string.Join(" · ", new[] { e.Kind, e.ToDetails().DateRange, $"{count:N0} assessment{(count == 1 ? "" : "s")}" }
		.Where(x => !string.IsNullOrWhiteSpace(x)));

	public string EditName { get; } = "Edit " + e.Label;

	public IAsyncRelayCommand EditCommand { get; } = new AsyncRelayCommand(() => edit(e));
}

/// <summary>Lists the events with how many assessments each has; New and Edit open <see cref="EventSheetViewModel"/>.</summary>
public sealed partial class ManageEventsSheetViewModel : SheetViewModel
{
	private readonly AppServices _app;

	public ManageEventsSheetViewModel(AppServices app) : base("Events")
	{
		_app = app;
		Reload();
	}

	public override SheetSize Size => SheetSize.Medium;

	public ObservableCollection<EventRowViewModel> Rows { get; } = new();

	public bool IsEmpty => Rows.Count == 0;

	/// <summary>True after any event was added, changed or deleted, so the pages refresh when the sheet closes.</summary>
	public bool Changed { get; private set; }

	private void Reload()
	{
		Dictionary<Guid, int> counts = _app.Store.EventCounts();
		Rows.Clear();
		foreach (EventRecord e in _app.Store.GetEvents())
		{
			Rows.Add(new EventRowViewModel(e, counts.GetValueOrDefault(e.EventID), Edit));
		}
		OnPropertyChanged(nameof(IsEmpty));
	}

	[RelayCommand]
	private async Task New() => await Edit(null);

	private async Task Edit(EventRecord e)
	{
		object result = await _app.Sheets.ShowAsync(new EventSheetViewModel(_app, e));
		if (result != null)
		{
			Changed = true;
			Reload();
		}
	}

	[RelayCommand]
	private void Done() => Close(Changed);
}

/// <summary>A choice in Set event: an event, or no event.</summary>
public sealed record EventOption(Guid? Id, string Label)
{
	public static readonly EventOption None = new EventOption(null, "No event");

	public override string ToString() => Label;
}

/// <summary>
/// Puts the chosen assessments in an event, moves them from another, or takes them out of any (one batch in edit
/// history). Closes with how many changed.
/// </summary>
public sealed partial class SetEventSheetViewModel : SheetViewModel
{
	private readonly AppServices _app;
	private readonly IReadOnlyList<Guid> _assessmentIds;

	public SetEventSheetViewModel(AppServices app, IReadOnlyList<Guid> assessmentIds, Guid? suggested = null) : base("Set event")
	{
		_app = app;
		_assessmentIds = assessmentIds;
		Fill(suggested ?? app.Scope.EventId);
		Dictionary<Guid, Guid> memberships = app.Store.GetEventMemberships();
		int inOne = assessmentIds.Count(memberships.ContainsKey);
		Intro = $"{assessmentIds.Count:N0} assessment{(assessmentIds.Count == 1 ? "" : "s")} chosen"
			+ (inOne == 0 ? ", none in an event yet." : $", {inOne:N0} already in an event.");
	}

	public override SheetSize Size => SheetSize.Small;

	public string Intro { get; }

	public ObservableCollection<EventOption> Options { get; } = new();

	[ObservableProperty]
	public partial EventOption Selected { get; set; }

	private void Fill(Guid? select)
	{
		Options.Clear();
		Options.Add(EventOption.None);
		foreach (EventRecord e in _app.Store.GetEvents())
		{
			Options.Add(new EventOption(e.EventID, e.Label));
		}
		Selected = Options.FirstOrDefault(o => o.Id == select && select != null) ?? Options.Skip(1).FirstOrDefault() ?? EventOption.None;
	}

	/// <summary>Adds an event and chooses it.</summary>
	[RelayCommand]
	private async Task NewEvent()
	{
		if (await _app.Sheets.ShowAsync(new EventSheetViewModel(_app)) is EventRecord added)
		{
			Fill(added.EventID);
		}
	}

	[RelayCommand]
	private void Apply()
	{
		int changed = _app.Store.SetEvent(_assessmentIds, Selected?.Id, SaveContext.Batch(SaveVia.App));
		Close(changed);
	}
}
