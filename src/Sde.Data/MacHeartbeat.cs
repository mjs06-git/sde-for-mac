using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Sde.Data;

/// <summary>Which Mac has a database open, and when it last said so.</summary>
public sealed class MacPresence
{
	public string MachineId { get; set; }

	/// <summary>The Mac's name, for the person to recognize it by.</summary>
	public string MachineName { get; set; }

	public string UserName { get; set; }

	public string AppVersion { get; set; }

	/// <summary>When the Mac last wrote its heartbeat (UTC).</summary>
	public DateTime SeenUtc { get; set; }
}

/// <summary>
/// Tells when another Mac has the same database open through a shared folder. File locks (see
/// <see cref="DatabaseLease"/>) don't work across a network share, so each copy of the app writes a small heartbeat
/// file beside the database, named "&lt;database&gt;.mac-&lt;machine&gt;", every <see cref="Interval"/> and removes it when it
/// closes. Each Mac writes only its own file, so two Macs never write the same one. Another Mac's heartbeat seen
/// within <see cref="FreshFor"/> is a warning; an older one (a Mac that crashed or lost its connection) is ignored and
/// removed after a day. The heartbeat is a file and not a table in the database on purpose: a write to the database
/// every 30 seconds would make every other copy reload its lists and count as a change for the quit backup, and SDE's
/// write-ahead log mode doesn't work across Macs at all, so the other Mac might never see the row. A clock that is
/// off by more than a minute between the two Macs makes a heartbeat look older or newer than it is.
/// </summary>
public sealed class MacHeartbeat : IDisposable
{
	public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

	/// <summary>A heartbeat seen within twice the interval counts as a Mac that has the database open.</summary>
	public static readonly TimeSpan FreshFor = TimeSpan.FromSeconds(60);

	private static readonly TimeSpan Forget = TimeSpan.FromDays(1);

	private static readonly Lazy<string> ThisMac = new Lazy<string>(ReadMachineId);

	private readonly string _databasePath;
	private readonly MacPresence _own;
	private readonly Func<DateTime> _clock;
	private readonly string _file;

	public MacHeartbeat(string databasePath, string userName, string appVersion, string machineId = null, string machineName = null, Func<DateTime> clock = null)
	{
		_databasePath = Path.GetFullPath(databasePath);
		_clock = clock ?? (() => DateTime.UtcNow);
		_own = new MacPresence
		{
			MachineId = machineId ?? MachineId,
			MachineName = machineName ?? Environment.MachineName,
			UserName = userName,
			AppVersion = appVersion,
		};
		_file = FileFor(_databasePath, _own.MachineId);
	}

	/// <summary>A stable identifier of this Mac (a hash of its hardware UUID), the same for every program on it, such as the AI assistant server.</summary>
	public static string MachineId => ThisMac.Value;

	private static string FileFor(string databasePath, string machineId) => databasePath + ".mac-" + new string(machineId.Where(char.IsLetterOrDigit).ToArray());

	private static string ReadMachineId()
	{
		if (OperatingSystem.IsMacOS())
		{
			try
			{
				ProcessStartInfo psi = new ProcessStartInfo("/usr/sbin/ioreg") { RedirectStandardOutput = true, UseShellExecute = false };
				psi.ArgumentList.Add("-rd1");
				psi.ArgumentList.Add("-c");
				psi.ArgumentList.Add("IOPlatformExpertDevice");
				using Process p = Process.Start(psi);
				string output = p?.StandardOutput.ReadToEnd() ?? "";
				p?.WaitForExit(2000);
				const string key = "\"IOPlatformUUID\" = \"";
				int at = output.IndexOf(key, StringComparison.Ordinal);
				int end = at < 0 ? -1 : output.IndexOf('"', at + key.Length);
				if (end > 0)
				{
					// Hashed, so the Mac's hardware UUID itself never sits in a shared folder.
					string uuid = output.Substring(at + key.Length, end - at - key.Length);
					byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes("SDE heartbeat " + uuid));
					return Convert.ToHexString(hash, 0, 16);
				}
			}
			catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
			{
			}
		}
		return Environment.MachineName;
	}

	/// <summary>
	/// Writes this Mac's heartbeat and returns the freshest heartbeat of another Mac, or null. Never throws: a share that
	/// can't be written to just means no warning.
	/// </summary>
	public MacPresence Beat()
	{
		_own.SeenUtc = _clock();
		try
		{
			string temp = _file + ".tmp";
			File.WriteAllText(temp, JsonSerializer.Serialize(_own));
			File.Move(temp, _file, overwrite: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
		return OtherMac(_databasePath, _own.MachineId, _own.SeenUtc);
	}

	/// <summary>The freshest heartbeat of a Mac other than <paramref name="machineId"/> that has <paramref name="databasePath"/> open, or null.</summary>
	public static MacPresence OtherMac(string databasePath, string machineId = null, DateTime? nowUtc = null)
	{
		string full = Path.GetFullPath(databasePath);
		string own = FileFor(full, machineId ?? MachineId);
		DateTime now = nowUtc ?? DateTime.UtcNow;
		MacPresence found = null;
		try
		{
			string folder = Path.GetDirectoryName(full)!;
			foreach (string file in Directory.GetFiles(folder, Path.GetFileName(full) + ".mac-*"))
			{
				if (file == own || file.EndsWith(".tmp", StringComparison.Ordinal))
				{
					continue;
				}
				MacPresence other = Read(file);
				if (other == null)
				{
					continue;
				}
				if (now - other.SeenUtc > Forget)
				{
					TryDelete(file);
				}
				else if (now - other.SeenUtc <= FreshFor && (found == null || other.SeenUtc > found.SeenUtc))
				{
					found = other;
				}
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
		return found;
	}

	private static MacPresence Read(string file)
	{
		try
		{
			MacPresence p = JsonSerializer.Deserialize<MacPresence>(File.ReadAllText(file));
			return string.IsNullOrEmpty(p?.MachineId) ? null : p;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
		{
			return null;
		}
	}

	private static void TryDelete(string file)
	{
		try
		{
			File.Delete(file);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}

	/// <summary>What the warning says about another Mac: its name, who is using it and when it was last seen.</summary>
	public static string Describe(MacPresence other, DateTime nowUtc)
	{
		int seconds = Math.Max(0, (int)(nowUtc - other.SeenUtc).TotalSeconds);
		string ago = seconds < 45 ? "just now" : string.Create(CultureInfo.InvariantCulture, $"{Math.Max(1, (seconds + 30) / 60)} min ago");
		string who = string.IsNullOrWhiteSpace(other.UserName) ? "" : $" ({other.UserName})";
		return $"{other.MachineName}{who}, last seen {ago}";
	}

	/// <summary>The warning's text, shared by the prompt on opening and the notice while open.</summary>
	public static string Warning(MacPresence other, DateTime nowUtc) =>
		$"{Describe(other, nowUtc)}, has this database open. Two Macs saving to one database on a shared folder can lose or damage work. Close it there first, or work in a copy.";

	/// <summary>Removes this Mac's heartbeat (a clean close).</summary>
	public void Dispose() => TryDelete(_file);
}
