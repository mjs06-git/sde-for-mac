namespace Sde.App.Services;

/// <summary>Serializes startup sheets and external activations on the UI thread.</summary>
public sealed class StartupCoordinator(
	Func<string, Task> open, Func<Func<bool>, Task> recover, Func<Task> whatsNew, Func<Task> checklist)
{
	private readonly Queue<string> _targets = new();
	private bool _started;
	private bool _busy;
	private bool _explicitLaunch;

	/// <summary>Buffers an activation until startup or the previous activation has finished.</summary>
	public Task Activate(string target) => ActivateBatch(new[] { target });

	/// <summary>Queues a whole Finder selection before opening the first file, so later activations follow it.</summary>
	public async Task ActivateBatch(IEnumerable<string> targets)
	{
		foreach (string target in targets.Where(path => !string.IsNullOrWhiteSpace(path)))
		{
			_targets.Enqueue(target);
		}
		if (_targets.Count == 0)
		{
			return;
		}
		if (!_started || _busy)
		{
			_explicitLaunch = true;
			return;
		}
		await DrainAsync();
	}

	/// <summary>Completes recovery before opening targets, then shows optional sheets on an ordinary launch.</summary>
	public async Task StartAsync(IEnumerable<string> args)
	{
		foreach (string arg in args)
		{
			if (!string.IsNullOrWhiteSpace(arg))
			{
				_targets.Enqueue(arg);
				_explicitLaunch = true;
			}
		}
		_started = true;
		_busy = true;
		try
		{
			await recover(() => !_explicitLaunch);
			await OpenPendingAsync();
			if (!_explicitLaunch)
			{
				await whatsNew();
			}
			await OpenPendingAsync();
			if (!_explicitLaunch)
			{
				await checklist();
			}
			await OpenPendingAsync();
		}
		finally
		{
			_busy = false;
		}
	}

	private async Task DrainAsync()
	{
		_busy = true;
		try
		{
			await OpenPendingAsync();
		}
		finally
		{
			_busy = false;
		}
	}

	private async Task OpenPendingAsync()
	{
		while (_targets.Count > 0)
		{
			await open(_targets.Dequeue());
		}
	}
}
