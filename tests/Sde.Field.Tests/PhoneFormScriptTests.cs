using System.ComponentModel;
using System.Diagnostics;

namespace Sde.Field.Tests;

public class PhoneFormScriptTests
{
	[Fact]
	public async Task GaugeAndOfflineQueue_RunInJavaScript()
	{
		ProcessStartInfo start = new ProcessStartInfo("node")
		{
			WorkingDirectory = TestPaths.Root,
			UseShellExecute = false,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			ArgumentList = { "--test", "tests/Sde.Field.Tests/phone-form.test.mjs" },
		};
		using Process node = new Process { StartInfo = start };
		try
		{
			node.Start();
		}
		catch (Win32Exception ex) when (ex.NativeErrorCode == 2)
		{
			Assert.Skip("Node.js is needed for the phone form JavaScript tests.");
		}
		Task<string> output = node.StandardOutput.ReadToEndAsync();
		Task<string> errors = node.StandardError.ReadToEndAsync();
		await node.WaitForExitAsync(TestContext.Current.CancellationToken);
		Assert.True(node.ExitCode == 0, await output + await errors);
	}
}
