using Avalonia.Threading;
using Sde.Core.Quality;
using Sde.Data;

namespace Sde.App.Services;

/// <summary>
/// Runs the quality checks in the background after the data or the chosen event changes, so the sidebar can count
/// the open findings and the Review page can open on findings that are already worked out. A run waits until nothing
/// has changed for a few seconds, never overlaps another, and the gap after a run grows with how long it took: at
/// 10,000 assessments one takes about 1.5 s and allocates several hundred MB (docs/TEST-REPORT.md), so a busy editing
/// session doesn't keep the Mac checking.
/// </summary>
public sealed class QualityMonitor
{
	/// <summary>How long nothing must change before a run starts.</summary>
	private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(3);

	private readonly AppServices _app;
	private readonly DispatcherTimer _timer;
	private int _version;
	private bool _running;
	private long _commitsSeen = -1;
	private DateTime _lastChange = DateTime.MinValue;
	private DateTime _notBefore = DateTime.MinValue;

	public QualityMonitor(AppServices app)
	{
		_app = app;
		app.DataChanged += MarkChanged;
		app.DatabaseChanged += MarkChanged;
		app.Scope.Changed += MarkChanged;
		app.Changes.Changed += _ => MarkChanged();
		_timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Tick());
		_timer.Start();
		MarkChanged();
	}

	/// <summary>What the last run found (null before the first); <see cref="IsCurrent"/> says whether anything changed since.</summary>
	public QaResult Latest { get; private set; }

	/// <summary>Findings of the last run nobody set aside, errors and warnings only (the sidebar's count).</summary>
	public int OpenCount { get; private set; }

	/// <summary>True when nothing has changed since <see cref="Latest"/>'s run started, saves in this window included.</summary>
	public bool IsCurrent => Latest != null && _latest == Stamp;

	private (int Version, long Commits) _latest = (-1, -1);

	/// <summary>What a read is stamped with (see <see cref="Publish"/>): the changes signalled and the saves made so far.</summary>
	public (int Version, long Commits) Stamp => (_version, _app.Store?.Database.CommitCount ?? -1);

	/// <summary>Raised on the UI thread after a run, with <see cref="Latest"/> and <see cref="OpenCount"/> set.</summary>
	public event Action Updated;

	/// <summary>Something changed: the next quiet moment runs the checks again.</summary>
	public void MarkChanged()
	{
		_version++;
		_lastChange = DateTime.UtcNow;
		// Every save so far is covered by this change.
		_commitsSeen = _app.Store?.Database.CommitCount ?? -1;
	}

	/// <summary>
	/// Keeps a result the Review page worked out itself, so the sidebar shows it and no run repeats it.
	/// <paramref name="stamp"/> is <see cref="Stamp"/> as it was when that read began.
	/// </summary>
	public void Publish(QaResult result, (int Version, long Commits) stamp)
	{
		if (stamp != Stamp)
		{
			return;
		}
		Latest = result;
		_latest = stamp;
		// The result covers every save so far, so the next tick must not call them a change.
		_commitsSeen = stamp.Commits;
		OpenCount = result.Findings.Count(f => !f.IsDismissed && f.Severity != QaSeverity.Info);
		Updated?.Invoke();
	}

	/// <summary>
	/// Runs a write that only sets a finding aside or brings one back (one transaction). What the checks find can't
	/// change, so a result that was current stays current, with the dismissals as now stored; no check runs again.
	/// Any other save noticed meanwhile leaves the result stale instead.
	/// </summary>
	public void WriteDismissal(Action write)
	{
		// Saves by other programs that record no row version are only noticed while this copy saves nothing in the same
		// interval, so look just before the write, and again after it to start a new interval.
		// shortcut: one landing between the two looks, or in the same interval as an earlier save here, is still missed
		// until the next change or Check Again; closing that needs a count of other programs' commits.
		_app.Changes.PollNow();
		QaResult kept = IsCurrent ? Latest : null;
		(int Version, long Commits) stamp = Stamp;
		write();
		_app.Changes.PollNow();
		if (kept != null)
		{
			IEnumerable<QaFinding> open = kept.Findings.Select(f => f.IsDismissed ? f with { Dismissal = null } : f);
			Publish(kept with { Findings = QaRules.ApplyDismissals(open, _app.Store.GetQaDismissals()) }, (stamp.Version, stamp.Commits + 1));
		}
	}

	/// <summary>Stops checking (the window is closing).</summary>
	public void Stop() => _timer.Stop();

	/// <summary>Tests can hold a finished run before it returns to the UI.</summary>
	internal Action AfterRead { get; set; }

	/// <summary>Runs the checks now in the background, unless a run is already going.</summary>
	public async Task RunNowAsync()
	{
		SdeStore store = _app.Store;
		if (_running || store == null)
		{
			return;
		}
		_running = true;
		(int Version, long Commits) stamp = Stamp;
		DateTime started = DateTime.UtcNow;
		try
		{
			HashSet<Guid> members = _app.Scope.SnapshotMembers();
			QaResult result = await Task.Run(() =>
			{
				QaResult found = CheckMembers(store, members);
				AfterRead?.Invoke();
				return found;
			});
			if (store == _app.Store)
			{
				Publish(result, stamp);
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppLog.Write("Couldn't run the quality checks in the background", ex);
		}
		finally
		{
			_running = false;
			TimeSpan took = DateTime.UtcNow - started;
			_notBefore = DateTime.UtcNow + (took * 10 > Quiet ? took * 10 : Quiet);
		}
	}

	/// <summary>The checks over every assessment in <paramref name="scope"/>, as the Review page lists them.</summary>
	public static QaResult Check(SdeStore store, EventScope scope) => CheckMembers(store, scope.SnapshotMembers());

	private static QaResult CheckMembers(SdeStore store, HashSet<Guid> members)
	{
		List<Guid> ids = store.ListStructures()
			.Where(s => s.AssessmentID is Guid id && (members == null || members.Contains(id)))
			.Select(s => s.AssessmentID!.Value)
			.ToList();
		return ids.Count == 0
			? new QaResult(new List<QaFinding>(), new List<QaNotChecked>())
			: QaRules.CheckWithStatus(store.LoadQaInput(ids));
	}

	/// <summary>What the timer does every second (tests call it themselves).</summary>
	internal void Tick()
	{
		// Saves made in this window (the editor's autosave, bulk changes) count as changes too.
		long commits = _app.Store?.Database.CommitCount ?? -1;
		if (commits != _commitsSeen)
		{
			MarkChanged();
		}
		DateTime now = DateTime.UtcNow;
		if (!IsCurrent && !_running && now - _lastChange >= Quiet && now >= _notBefore)
		{
			_ = RunNowAsync();
		}
	}
}
