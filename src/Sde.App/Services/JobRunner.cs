using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Sde.App.Services;

/// <summary>How far a job has got: <paramref name="Done"/> of <paramref name="Total"/> (0 = unknown), and what it's doing.</summary>
public sealed record JobProgress(int Done, int Total, string Step);

/// <summary>How a job ended.</summary>
public enum JobOutcomeKind
{
	Completed,
	Stopped,
	Failed,
}

public sealed record JobOutcome<T>(JobOutcomeKind Kind, T Value, Exception Error)
{
	public bool Completed => Kind == JobOutcomeKind.Completed;
}

/// <summary>A long task the window shows with a progress bar and a Stop button (exports, imports, look-ups, letters).</summary>
public sealed partial class JobViewModel : ObservableObject
{
	private readonly CancellationTokenSource _cancel = new CancellationTokenSource();

	/// <summary>Completed when a queued job reaches the front.</summary>
	internal TaskCompletionSource Gate { get; } = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

	/// <summary>True while the job waits behind the running one.</summary>
	[ObservableProperty]
	public partial bool IsWaiting { get; set; }

	public JobViewModel(string title, bool canStop)
	{
		Title = title;
		CanStop = canStop;
	}

	public string Title { get; }

	public bool CanStop { get; }

	public CancellationToken Token => _cancel.Token;

	/// <summary>0 to 100.</summary>
	[ObservableProperty]
	public partial double ProgressValue { get; set; }

	[ObservableProperty]
	public partial bool IsIndeterminate { get; set; } = true;

	[ObservableProperty]
	public partial string ProgressText { get; set; } = "Starting…";

	[ObservableProperty]
	public partial bool IsStopping { get; set; }

	public void Report(JobProgress p)
	{
		IsIndeterminate = p.Total <= 0;
		ProgressValue = p.Total <= 0 ? 0 : 100.0 * p.Done / p.Total;
		if (!IsStopping && p.Step != null)
		{
			ProgressText = p.Step;
		}
	}

	[RelayCommand]
	public void Stop()
	{
		if (CanStop && !IsStopping)
		{
			IsStopping = true;
			ProgressText = "Stopping…";
			_cancel.Cancel();
		}
	}

	internal void Finish() => _cancel.Dispose();
}

/// <summary>A job that has ended, kept in memory so the person can see how it went and reveal its file.</summary>
public sealed class FinishedJob(string title, JobOutcomeKind kind, DateTime finished, string outputPath, Action<string> reveal)
{
	public string Title { get; } = title;

	public JobOutcomeKind Kind { get; } = kind;

	public string Result => Kind switch { JobOutcomeKind.Completed => "Done", JobOutcomeKind.Stopped => "Stopped", _ => "Failed" };

	public DateTime Finished { get; } = finished;

	public string FinishedText => Finished.ToString("h:mm tt");

	public string OutputPath { get; } = outputPath;

	public bool HasOutput => !string.IsNullOrEmpty(OutputPath);

	public IRelayCommand RevealCommand { get; } = new RelayCommand(() => reveal?.Invoke(outputPath));
}

/// <summary>
/// Runs long tasks off the UI thread with progress and Stop, one at a time (a second job waits its turn), and reports
/// failures through the <see cref="ErrorPresenter"/>. The work is responsible for cleaning up after itself when stopped (deleting a partly
/// written folder, rolling back a transaction).
/// </summary>
public sealed partial class JobRunner(ErrorPresenter errors, Action<string> reveal = null) : ObservableObject
{
	private const int KeepFinished = 8;

	/// <summary>Jobs queued behind <see cref="Current"/>, oldest first.</summary>
	public ObservableCollection<JobViewModel> Waiting { get; } = new ObservableCollection<JobViewModel>();

	/// <summary>The last few jobs that ended, newest first.</summary>
	public ObservableCollection<FinishedJob> Finished { get; } = new ObservableCollection<FinishedJob>();

	public bool HasFinished => Finished.Count > 0;

	[RelayCommand]
	public void ClearFinished()
	{
		Finished.Clear();
		OnPropertyChanged(nameof(HasFinished));
	}

	private void Record(string title, JobOutcomeKind kind, string path)
	{
		Finished.Insert(0, new FinishedJob(title, kind, DateTime.Now, path, reveal));
		while (Finished.Count > KeepFinished)
		{
			Finished.RemoveAt(Finished.Count - 1);
		}
		OnPropertyChanged(nameof(HasFinished));
	}

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsBusy))]
	public partial JobViewModel Current { get; private set; }

	public bool IsBusy => Current != null;

	/// <summary>New jobs are refused while a database is being moved or copied and reopened.</summary>
	[ObservableProperty]
	public partial bool IsExclusive { get; private set; }

	/// <summary>
	/// Runs <paramref name="work"/> on a background thread; when another job is running it waits its turn first (the
	/// returned task completes when the job really ends). Returns Completed with its value, Stopped when the person
	/// pressed Stop, or Failed (already shown to the person, titled <paramref name="failureTitle"/>).
	/// <paramref name="resultPath"/> names the file the value points at, for the finished list's Reveal button.
	/// </summary>
	public Task<JobOutcome<T>> RunAsync<T>(string title, Func<IProgress<JobProgress>, CancellationToken, T> work,
		string failureTitle = null, bool canStop = true, Func<T, string> resultPath = null, string guideSection = null) =>
		RunWithUiAsync(title, (progress, token) => Task.Run(() => work(progress, token)), failureTitle, canStop, resultPath, guideSection);

	/// <summary>
	/// Lets a job arrange its own background work and finish on the UI thread before releasing the queue.
	/// An exclusive job requires an empty queue and refuses new jobs until both steps finish.
	/// </summary>
	internal async Task<JobOutcome<T>> RunWithUiAsync<T>(string title, Func<IProgress<JobProgress>, CancellationToken, Task<T>> work,
		string failureTitle, bool canStop, Func<T, string> resultPath = null, string guideSection = null, bool exclusive = false, CancellationToken stop = default)
	{
		if (IsExclusive || (exclusive && (IsBusy || Waiting.Count > 0)))
		{
			return new JobOutcome<T>(JobOutcomeKind.Stopped, default, null);
		}
		if (exclusive)
		{
			IsExclusive = true;
		}
		JobViewModel job = new JobViewModel(title, canStop);
		// A sheet with its own Stop button can cancel the same job, even while queued.
		using CancellationTokenRegistration registration = stop.Register(job.Stop);
		CancellationToken token = job.Token;
		JobOutcomeKind kind = JobOutcomeKind.Failed;
		string path = null;
		try
		{
			if (Current != null)
			{
				job.IsWaiting = true;
				job.ProgressText = "Waiting";
				Waiting.Add(job);
				await job.Gate.Task.WaitAsync(token);
			}
			else
			{
				Current = job;
			}
			token.ThrowIfCancellationRequested();
			Progress<JobProgress> progress = new Progress<JobProgress>(job.Report);
			T value = await work(progress, token);
			kind = JobOutcomeKind.Completed;
			path = resultPath?.Invoke(value);
			return new JobOutcome<T>(JobOutcomeKind.Completed, value, null);
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
		{
			kind = JobOutcomeKind.Stopped;
			return new JobOutcome<T>(JobOutcomeKind.Stopped, default, null);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			errors.Show(failureTitle ?? "Couldn't finish " + title.ToLowerInvariant(), ex, guideSection);
			return new JobOutcome<T>(JobOutcomeKind.Failed, default, ex);
		}
		finally
		{
			Waiting.Remove(job);
			Record(title, kind, path);
			job.Finish();
			if (ReferenceEquals(Current, job))
			{
				AdvanceQueue();
			}
			if (exclusive)
			{
				IsExclusive = false;
			}
		}
	}

	private void AdvanceQueue()
	{
		// Hand over without an idle gap. A cancelled wait may still have its continuation in the dispatcher queue.
		while (Waiting.Count > 0)
		{
			JobViewModel next = Waiting[0];
			Waiting.RemoveAt(0);
			if (next.IsStopping)
			{
				continue;
			}
			next.IsWaiting = false;
			next.ProgressText = "Starting…";
			Current = next;
			next.Gate.TrySetResult();
			return;
		}
		Current = null;
	}

	/// <summary>Async work (online look-ups); same rules as the synchronous overload.</summary>
	public Task<JobOutcome<T>> RunTaskAsync<T>(string title, Func<IProgress<JobProgress>, CancellationToken, Task<T>> work,
		string failureTitle = null, bool canStop = true, Func<T, string> resultPath = null, string guideSection = null) =>
		RunAsync<T>(title, (p, ct) => work(p, ct).GetAwaiter().GetResult(), failureTitle, canStop, resultPath, guideSection);
}
