using Sde.Data;
using Sde.TestSupport;

namespace Sde.Tests.Data;

public class MacHeartbeatTests
{
	private static readonly DateTime Noon = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

	private static MacHeartbeat Mac(TempDatabase t, string id, Func<DateTime> clock) =>
		new MacHeartbeat(t.Database.FilePath, "Pat", "4.0", id, "Studio " + id, clock);

	[Fact]
	public void TwoMacs_SeeEachOther()
	{
		using TempDatabase t = new TempDatabase();
		using MacHeartbeat a = Mac(t, "A", () => Noon);
		using MacHeartbeat b = Mac(t, "B", () => Noon.AddSeconds(20));
		Assert.Null(a.Beat());
		MacPresence seen = b.Beat();
		Assert.Equal("A", seen.MachineId);
		Assert.Equal("Studio A", seen.MachineName);
		Assert.Equal("Studio A (Pat), last seen just now", MacHeartbeat.Describe(seen, Noon.AddSeconds(20)));
		Assert.Equal("B", a.Beat().MachineId);
	}

	[Fact]
	public void TheSameMac_DoesNotWarn_EvenWithTwoCopiesOpen()
	{
		using TempDatabase t = new TempDatabase();
		using MacHeartbeat app = Mac(t, "A", () => Noon);
		using MacHeartbeat second = Mac(t, "A", () => Noon);
		Assert.Null(app.Beat());
		Assert.Null(second.Beat());
		Assert.Null(MacHeartbeat.OtherMac(t.Database.FilePath, "A", Noon));
	}

	[Fact]
	public void AStaleHeartbeat_DoesNotWarn_AndIsRemovedAfterADay()
	{
		using TempDatabase t = new TempDatabase();
		using MacHeartbeat crashed = Mac(t, "A", () => Noon);
		crashed.Beat();
		Assert.NotNull(MacHeartbeat.OtherMac(t.Database.FilePath, "B", Noon.AddSeconds(59)));
		Assert.Null(MacHeartbeat.OtherMac(t.Database.FilePath, "B", Noon.AddSeconds(61)));
		Assert.Single(Directory.GetFiles(t.Folder, "*.mac-*"));
		Assert.Null(MacHeartbeat.OtherMac(t.Database.FilePath, "B", Noon.AddDays(2)));
		Assert.Empty(Directory.GetFiles(t.Folder, "*.mac-*"));
	}

	[Fact]
	public void Closing_RemovesTheHeartbeat()
	{
		using TempDatabase t = new TempDatabase();
		MacHeartbeat a = Mac(t, "A", () => Noon);
		a.Beat();
		Assert.NotNull(MacHeartbeat.OtherMac(t.Database.FilePath, "B", Noon));
		a.Dispose();
		Assert.Null(MacHeartbeat.OtherMac(t.Database.FilePath, "B", Noon));
		Assert.Empty(Directory.GetFiles(t.Folder, "*.mac-*"));
	}

	[Fact]
	public void AHeartbeat_IsNotAChangeToTheDatabase()
	{
		using TempDatabase t = new TempDatabase();
		SampleCases.RanchFlood(t.Store);
		BackupService backups = new BackupService(t.Database, () => DateTime.Now.AddMinutes(1));
		Assert.NotNull(backups.BackUpIfNoneToday());
		using ChangeWatcher watcher = new ChangeWatcher(t.Database);
		using MacHeartbeat other = Mac(t, "B", () => Noon);
		for (int i = 0; i < 3; i++)
		{
			other.Beat();
		}
		Assert.Null(watcher.Poll());
		Assert.Null(backups.BackUpIfChanged());
	}
}
