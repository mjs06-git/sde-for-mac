using Microsoft.Data.Sqlite;
using Sde.Cli;

namespace Sde.Tests.Data;

/// <summary>The sde command line: only "init" makes a new database.</summary>
[Collection("CommandLine")]
public class CommandLineTests
{
	/// <summary>Runs sde with <paramref name="args"/> and returns its exit code with what it printed.</summary>
	private static (int Code, string Output, string Errors) Run(params string[] args)
	{
		TextWriter oldOut = Console.Out;
		TextWriter oldError = Console.Error;
		StringWriter output = new StringWriter();
		StringWriter errors = new StringWriter();
		Console.SetOut(output);
		Console.SetError(errors);
		try
		{
			int code = Program.Main(args);
			return (code, output.ToString(), errors.ToString());
		}
		finally
		{
			Console.SetOut(oldOut);
			Console.SetError(oldError);
		}
	}

	/// <summary>Runs <paramref name="test"/> with a new temporary folder that doesn't exist yet, and deletes it afterwards.</summary>
	private static void InNewFolder(Action<string> test)
	{
		string folder = Path.Combine(Path.GetTempPath(), "sde-cli-" + Guid.NewGuid().ToString("N"));
		try
		{
			test(folder);
		}
		finally
		{
			SqliteConnection.ClearAllPools();
			if (Directory.Exists(folder))
			{
				Directory.Delete(folder, recursive: true);
			}
		}
	}

	[Theory]
	[InlineData("info")]
	[InlineData("list")]
	[InlineData("lookups")]
	public void MistypedDatabasePath_IsAnError_AndCreatesNothing(string command)
	{
		InNewFolder(folder =>
		{
			string typo = Path.Combine(folder, "sde.sqlte");
			(int code, string _, string errors) = Run("--db", typo, command);
			Assert.NotEqual(0, code);
			Assert.Contains("There is no SDE database at " + typo + ".", errors);
			Assert.False(File.Exists(typo));
			Assert.False(Directory.Exists(folder));
		});
	}

	[Fact]
	public void Init_MakesTheDatabase_ThatTheOtherCommandsOpen()
	{
		InNewFolder(folder =>
		{
			string path = Path.Combine(folder, "event.sqlite");
			Assert.Equal(0, Run("--db", path, "init").Code);
			Assert.True(File.Exists(path));
			(int code, string output, string _) = Run("--db", path, "info");
			Assert.Equal(0, code);
			Assert.Contains("Structures:  0", output);
		});
	}

	[Theory]
	[InlineData("empty")]
	[InlineData("another app's")]
	public void AFileThatIsNotAnSdeDatabase_IsAnError_AndIsLeftAsItWas(string kind)
	{
		InNewFolder(folder =>
		{
			Directory.CreateDirectory(folder);
			string path = Path.Combine(folder, "other.sqlite");
			File.WriteAllBytes(path, []);
			if (kind != "empty")
			{
				using SqliteConnection c = new SqliteConnection($"Data Source={path};Pooling=False");
				c.Open();
				using SqliteCommand create = c.CreateCommand();
				create.CommandText = "CREATE TABLE Song (Title TEXT)";
				create.ExecuteNonQuery();
			}
			byte[] before = File.ReadAllBytes(path);
			foreach (string command in new[] { "list", "events", "info" })
			{
				(int code, string _, string errors) = Run("--db", path, command);
				Assert.Equal(2, code);
				Assert.Equal($"error: {path} isn't an SDE database.", errors.Trim());
			}
			Assert.Equal(before, File.ReadAllBytes(path));
			Assert.Equal([path], Directory.GetFiles(folder));
		});
	}

	[Fact]
	public void AFileSqliteCannotRead_IsAnError()
	{
		InNewFolder(folder =>
		{
			Directory.CreateDirectory(folder);
			string path = Path.Combine(folder, "notes.txt");
			File.WriteAllText(path, new string('x', 2000));
			(int code, string _, string errors) = Run("--db", path, "list");
			Assert.Equal(2, code);
			Assert.StartsWith($"error: SDE couldn't use the database at {path} (", errors);
		});
	}

	[Fact]
	public void ABadCaseFile_AndAFolderItCannotWrite_AreErrors()
	{
		InNewFolder(folder =>
		{
			string path = Path.Combine(folder, "event.sqlite");
			Assert.Equal(0, Run("--db", path, "init").Code);
			string bad = Path.Combine(folder, "bad.json");
			File.WriteAllText(bad, "{ nope");
			Assert.Equal(2, Run("--db", path, "add", bad).Code);
			Assert.Equal(2, Run("--db", path, "lookups", "99999999999999").Code);
			if (OperatingSystem.IsWindows())
			{
				return;
			}
			string locked = Path.Combine(folder, "locked");
			Directory.CreateDirectory(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
			Assert.Equal(2, Run("--db", path, "export", Path.Combine(locked, "out")).Code);
		});
	}
}
