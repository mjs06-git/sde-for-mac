using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using Sde.App.Services;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;
using Sde.Field;

namespace Sde.App.Tests;

public class PhoneQueueTests
{
	[AvaloniaTheory]
	[InlineData("retry")]
	[InlineData("send")]
	[InlineData("discard")]
	public async Task TemporaryRefusal_KeepsTheEditAndAsksBeforeSendingToANewRun(string action)
	{
		using UiSession ui = new UiSession();
		PropertyRecord property = ui.Store.SaveProperty(new PropertyRecord { StructureTypeID = 1, City = "Testville" });
		AssessmentFile file = ui.Store.CreateAssessment(property.PropertyID, applyDefaults: false);
		Guid id = file.Assessment.AssessmentID;
		PhoneFormService phone = ui.Services.PhoneForm;
		phone.Options = new FieldServerOptions { BindAddress = IPAddress.Loopback };
		await phone.StartAsync();
		try
		{
			string run = phone.Server.RunId;
			TaskCompletionSource<bool> gate = new TaskCompletionSource<bool>();
			Task<JobOutcome<bool>> transition = ui.Services.Jobs.RunWithUiAsync("Moving the database", (_, _) => gate.Task,
				"Couldn't move the database", canStop: false, exclusive: true);
			JsonElement rows;
			try
			{
				await Assert.ThrowsAsync<DatabaseTransitionException>(() =>
					new AppFieldWriter(ui.Services).ApplyAsync(id, f => f.Property.City = "Changed", SaveContext.App));
				rows = await QueuePass(phone, id, "queue", null);
				Assert.Equal(run, rows[0].GetProperty("run").GetString());
				Assert.Equal("Testville", ui.Store.LoadAssessment(id).Property.City);
			}
			finally
			{
				gate.SetResult(false);
				await transition;
			}

			if (action != "retry")
			{
				string next = Path.Combine(ui.Folder, "next", "event.sqlite");
				if (action == "send")
				{
					Assert.True(await ui.Services.MoveOrCopyDatabaseAsync(next, move: true));
				}
				else
				{
					Assert.True(ui.Services.Open(next));
					ui.Store.SaveAssessment(file); // Even an assessment with the same ID needs permission.
				}
				await phone.StopAsync();
				ui.Pump();
				await phone.StartAsync();
				Assert.NotEqual(run, phone.Server.RunId);
			}
			Assert.Equal(0, (await QueuePass(phone, id, action, rows)).GetArrayLength());
			Assert.Equal(action == "discard" ? "Testville" : "Elsewhere", ui.Store.LoadAssessment(id).Property.City);
		}
		finally
		{
			await phone.StopAsync();
		}
	}

	private static async Task<JsonElement> QueuePass(PhoneFormService phone, Guid id, string action, JsonElement? rows)
	{
		ProcessStartInfo start = new ProcessStartInfo("node")
		{
			WorkingDirectory = TestPaths.Root,
			UseShellExecute = false,
			RedirectStandardInput = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			ArgumentList = { "tests/Sde.App.Tests/phone-queue.mjs" },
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
		node.StandardInput.WriteLine(JsonSerializer.Serialize(new
		{
			address = phone.Address, token = phone.Server.Pairing.Current.Token, id, action, rows,
		}));
		node.StandardInput.Close();
		await node.WaitForExitAsync(TestContext.Current.CancellationToken);
		Assert.True(node.ExitCode == 0, await errors);
		return JsonSerializer.Deserialize<JsonElement>(await output);
	}
}
