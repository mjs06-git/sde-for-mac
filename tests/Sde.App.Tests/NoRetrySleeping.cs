using System.Runtime.CompilerServices;
using Sde.Interop.Online;

namespace Sde.App.Tests;

/// <summary>Online look-ups that fail on purpose ask again; no test should wait for that.</summary>
internal static class NoRetrySleeping
{
	[ModuleInitializer]
	internal static void Init() => OnlineRetry.Delay = (wait, ct) => Task.CompletedTask;
}
