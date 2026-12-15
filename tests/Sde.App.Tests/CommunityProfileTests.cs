using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json.Linq;
using Sde.App.Services;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Costs;
using Sde.Core.Depth;
using Sde.Core.Quality;
using Sde.Data;
using Sde.TestSupport;

namespace Sde.App.Tests;

/// <summary>The community profile file: what export writes, what import replaces, and what it refuses.</summary>
public sealed class CommunityProfileTests : IDisposable
{
	private readonly List<IDisposable> _toDispose = new();
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "sde-profile-" + Guid.NewGuid().ToString("N"));

	public CommunityProfileTests() => Directory.CreateDirectory(_folder);

	public void Dispose()
	{
		foreach (IDisposable d in _toDispose)
		{
			d.Dispose();
		}
		try
		{
			Directory.Delete(_folder, recursive: true);
		}
		catch (IOException)
		{
		}
	}

	/// <summary>One Mac: a database, a depth tables folder and a letter templates folder.</summary>
	private sealed class Mac
	{
		public TempDatabase Db;
		public DepthTables Tables;
		public string Templates;
		public CommunityProfileService Service;
		public SdeStore Store => Db.Store;
	}

	private Mac NewMac()
	{
		TempDatabase db = new TempDatabase();
		_toDispose.Add(db);
		Mac mac = new Mac { Db = db, Tables = new DepthTables(Path.Combine(db.Folder, "Depth Tables")), Templates = Path.Combine(db.Folder, "Letter Templates") };
		mac.Service = new CommunityProfileService(db.Store, mac.Tables, mac.Templates, () => new BackupService(db.Database));
		return mac;
	}

	private static byte[] Docx(string marker) => new byte[] { (byte)'P', (byte)'K', 3, 4 }.Concat(System.Text.Encoding.UTF8.GetBytes(marker)).ToArray();

	private static DepthDamageTable Table(Mac mac, string name, DepthTableBuildingType type = DepthTableBuildingType.Residential)
	{
		string element = DepthDamageTable.ElementNames(type, mac.Store.Reference)[0];
		return new DepthDamageTable
		{
			Name = name,
			BuildingType = type,
			Rows = new List<DepthDamageRow>
			{
				new DepthDamageRow { DepthFt = 0m, Percents = new Dictionary<string, decimal?> { [element] = 10m } },
				new DepthDamageRow { DepthFt = 2m, Percents = new Dictionary<string, decimal?> { [element] = 40m } },
			},
		};
	}

	private static void CostSet(Mac mac, string name, decimal cost) =>
		mac.Store.SaveCostDataSet(name, 2025, "County schedule", 1.1m, new List<CostDataRowRecord>
		{
			new CostDataRowRecord { StructureTypeID = 1, CostPerSqFt = cost },
			new CostDataRowRecord { StructureTypeID = 2, CostPerSqFt = cost + 10m },
		});

	/// <summary>A Mac with every section filled in.</summary>
	private Mac FullMac()
	{
		Mac m = NewMac();
		m.Store.SetMethods(new MethodsSettings { SubstantialPercent = 45m, ClosePercent = 35m, Qa = new QaOptions { MadLimit = 4 }, Marks = new HighWaterMarkOptions { NearestCount = 3 } });
		m.Tables.Save(Table(m, "Riverine residential"));
		m.Tables.Save(Table(m, "Coastal commercial", DepthTableBuildingType.NonResidential));
		CostSet(m, "2025 schedule", 150m);
		CostSet(m, "2024 schedule", 140m);
		m.Store.SetTaxFactors(new Dictionary<int, decimal> { [2024] = 1.25m, [2025] = 1.3m });
		m.Store.SaveView("Zone AE", "{\"Search\":\"AE\"}");
		m.Store.SaveView("Not reviewed", "{\"Search\":\"\"}");
		Directory.CreateDirectory(m.Templates);
		File.WriteAllBytes(Path.Combine(m.Templates, "Substantial damage.docx"), Docx("one"));
		File.WriteAllBytes(Path.Combine(m.Templates, "Not damaged.docx"), Docx("two"));
		return m;
	}

	private string ExportAll(Mac from, string name = "all.sdeprofile")
	{
		string path = Path.Combine(_folder, name);
		from.Service.Export(path, CommunityProfileService.AllSections);
		return path;
	}

	private static CommunityProfile Read(Mac on, string path) => CommunityProfileFile.Read(path, on.Store.Reference);

	[Theory]
	[InlineData("format", "FORMAT")]
	[InlineData("FORMAT", "format")]
	[InlineData("formatVersion", "FORMATVERSION")]
	[InlineData("FORMATVERSION", "formatVersion")]
	public void ConflictingHeaderSpellings_AreRejectedInEitherOrder(string first, string second)
	{
		Mac mac = NewMac();
		bool version = first.Length > "format".Length;
		JObject json = new JObject
		{
			[version ? "Format" : "FormatVersion"] = version ? new JValue(CommunityProfile.FormatName) : new JValue(1),
			[first] = version ? new JValue(1) : new JValue(CommunityProfile.FormatName),
			[second] = version ? new JValue(2) : new JValue("another format"),
			["TaxFactors"] = new JObject { ["2025"] = 1.25m },
		};
		CommunityProfileException ex = Assert.Throws<CommunityProfileException>(() => CommunityProfileFile.Parse(json.ToString(), mac.Store.Reference));
		Assert.Contains("more than once", ex.Message);
	}

	[Fact]
	public void LegacyCostSet_ExplainsHowToCorrectOrOmitItWithoutChangingTheSavedRow()
	{
		Mac mac = NewMac();
		mac.Store.SaveCostDataSet("Legacy", 2025, "Test", 1m, new List<CostDataRowRecord>
		{
			new CostDataRowRecord { StructureTypeID = 1, StoriesID = 101, CostPerSqFt = 115m },
		});
		CommunityProfileException ex = Assert.Throws<CommunityProfileException>(() => ExportAll(mac));
		Assert.Contains("Legacy", ex.Message);
		Assert.Contains("corrected CSV", ex.Message);
		Assert.Contains("uncheck Cost data sets", ex.Message);
		string path = Path.Combine(_folder, "remaining.sdeprofile");
		mac.Service.Export(path, CommunityProfileService.AllSections.Where(s => s != ProfileSection.CostData).ToList());
		CommunityProfile remaining = Read(mac, path);
		Assert.Null(remaining.CostDataSets);
		Assert.Equal(5, remaining.Sections.Count);
		StoredCostData saved = mac.Store.GetCostDataSet(Assert.Single(mac.Store.GetCostDataSets()).SetID);
		Assert.Equal(101, Assert.Single(saved.Rows).StoriesID);
	}

	[Fact]
	public void ExportThenImport_IntoAFreshDatabase_ReproducesEverySection()
	{
		Mac source = FullMac();
		string path = ExportAll(source);
		Mac fresh = NewMac();

		CommunityProfile profile = Read(fresh, path);
		Assert.Equal(CommunityProfile.CurrentVersion, profile.FormatVersion);
		Assert.Equal(6, profile.Sections.Count);
		ProfileApplyResult result = fresh.Service.Apply(profile, CommunityProfileService.AllSections);

		Assert.Equal(6, result.Lines.Count);
		Assert.NotNull(result.Backup);
		MethodsSettings m = fresh.Store.GetMethods();
		Assert.Equal(45m, m.SubstantialPercent);
		Assert.Equal(35m, m.ClosePercent);
		Assert.Equal(4, m.Qa.MadLimit);
		Assert.Equal(3, m.Marks.NearestCount);
		Assert.Equal(new[] { "Coastal commercial", "Riverine residential" }, fresh.Tables.Names());
		Assert.Equal(DepthTableBuildingType.NonResidential, fresh.Tables.Load("Coastal commercial").BuildingType);
		Assert.Equal(40m, fresh.Tables.Load("Riverine residential").Rows[1].Percents.Values.Single());
		Assert.Equal(new[] { "2024 schedule", "2025 schedule" }, fresh.Store.GetCostDataSets().Select(s => s.Name).Order().ToArray());
		StoredCostData set = fresh.Store.GetCostDataSet(fresh.Store.GetCostDataSets().Single(s => s.Name == "2025 schedule").SetID);
		Assert.Equal(1.1m, set.Set.GeographicFactor);
		Assert.Equal(new[] { 150m, 160m }, set.Rows.Select(r => r.CostPerSqFt).Order().ToArray());
		Assert.Equal(1.3m, fresh.Store.GetTaxFactors()[2025]);
		Assert.Equal(2, fresh.Store.GetTaxFactors().Count);
		Assert.Equal(new[] { "Not reviewed", "Zone AE" }, fresh.Store.GetSavedViews().Select(v => v.Name).ToArray());
		Assert.Equal(Docx("one"), File.ReadAllBytes(Path.Combine(fresh.Templates, "Substantial damage.docx")));
		Assert.Equal(2, Directory.GetFiles(fresh.Templates, "*.docx").Length);
	}

	[Fact]
	public void ThePreviewSaysWhatEachSectionReplaces()
	{
		Mac source = FullMac();
		string path = ExportAll(source);
		Mac target = NewMac();
		target.Tables.Save(Table(target, "Old one"));
		target.Tables.Save(Table(target, "Old two"));
		target.Tables.Save(Table(target, "Old three"));

		IReadOnlyList<ProfileSectionPreview> preview = target.Service.Preview(Read(target, path));

		Assert.Equal(6, preview.Count);
		Assert.Equal("Replaces 3 tables (Old one, Old three, Old two) with 2 (Coastal commercial, Riverine residential).", preview.Single(p => p.Section == ProfileSection.DepthTables).Detail);
		Assert.StartsWith("You have none. Brings in 2 sets: 2024 schedule, 2025 schedule.", preview.Single(p => p.Section == ProfileSection.CostData).Detail);
		Assert.StartsWith("Replaces substantial damage at 50 percent (Close at 40) with 45 percent (Close at 35)", preview.Single(p => p.Section == ProfileSection.Methods).Detail);
	}

	[Fact]
	public void PickingSomeSections_LeavesTheOthersAlone()
	{
		Mac source = FullMac();
		string path = ExportAll(source);
		Mac target = NewMac();
		target.Store.SetTaxFactors(new Dictionary<int, decimal> { [2020] = 1.1m });
		target.Store.SaveView("Mine", "{\"Search\":\"mine\"}");
		target.Tables.Save(Table(target, "Mine"));
		CostSet(target, "Mine", 99m);

		target.Service.Apply(Read(target, path), new[] { ProfileSection.TaxFactors, ProfileSection.DepthTables });

		Assert.Equal(new[] { 2024, 2025 }, target.Store.GetTaxFactors().Keys.Order().ToArray());
		Assert.Equal(2, target.Tables.Names().Count);
		Assert.Equal(new[] { "Mine" }, target.Store.GetSavedViews().Select(v => v.Name).ToArray());
		Assert.Equal(new[] { "Mine" }, target.Store.GetCostDataSets().Select(s => s.Name).ToArray());
		Assert.Equal(50m, target.Store.GetMethods().SubstantialPercent);
		Assert.False(Directory.Exists(target.Templates));
	}

	[Fact]
	public void ASectionReplacesTheCurrentOne_NotMergesWithIt()
	{
		Mac source = FullMac();
		string path = ExportAll(source);
		Mac target = NewMac();
		target.Store.SetTaxFactors(new Dictionary<int, decimal> { [2020] = 1.1m, [2024] = 9m });
		target.Store.SaveView("Mine", "{\"Search\":\"mine\"}");
		CostSet(target, "Mine", 99m);
		target.Tables.Save(Table(target, "Mine"));
		Directory.CreateDirectory(target.Templates);
		File.WriteAllBytes(Path.Combine(target.Templates, "Mine.docx"), Docx("mine"));

		ProfileApplyResult result = target.Service.Apply(Read(target, path), CommunityProfileService.AllSections);

		Assert.Equal(new[] { 2024, 2025 }, target.Store.GetTaxFactors().Keys.Order().ToArray());
		Assert.Equal(1.25m, target.Store.GetTaxFactors()[2024]);
		Assert.DoesNotContain(target.Store.GetSavedViews(), v => v.Name == "Mine");
		Assert.DoesNotContain(target.Store.GetCostDataSets(), s => s.Name == "Mine");
		Assert.DoesNotContain("Mine", target.Tables.Names());
		Assert.False(File.Exists(Path.Combine(target.Templates, "Mine.docx")));
		// What was replaced is set aside, not deleted.
		Assert.NotNull(result.ReplacedFolderNote);
		Assert.Single(Directory.GetFiles(Directory.GetDirectories(target.Templates).Single(), "Mine.docx"));
	}

	[Fact]
	public void RepeatedImportsInTheSameSecond_KeepBothSetsOfReplacedFiles()
	{
		Mac target = NewMac();
		Directory.CreateDirectory(target.Templates);
		string templateName = "Letter.docx";
		string current = Path.Combine(target.Templates, templateName);
		File.WriteAllBytes(current, Docx("original"));
		BackupService backup = new BackupService(target.Db.Database, clock: () => new DateTime(2026, 9, 14, 12, 0, 0));
		CommunityProfileService service = new CommunityProfileService(target.Store, target.Tables, target.Templates, () => backup);
		CommunityProfile first = new CommunityProfile { LetterTemplates = new List<ProfileLetterTemplate> { new() { Name = templateName, Content = Docx("first") } } };
		CommunityProfile second = new CommunityProfile { LetterTemplates = new List<ProfileLetterTemplate> { new() { Name = templateName, Content = Docx("second") } } };

		ProfileApplyResult firstResult = service.Apply(first, CommunityProfileService.AllSections);
		ProfileApplyResult secondResult = service.Apply(second, CommunityProfileService.AllSections);

		string[] archives = Directory.GetDirectories(target.Templates, "Replaced 2026-09-14 120000*");
		Assert.Equal(2, archives.Length);
		Assert.Contains(archives, path => firstResult.ReplacedFolderNote.Contains(path, StringComparison.Ordinal) && File.ReadAllBytes(Path.Combine(path, templateName)).SequenceEqual(Docx("original")));
		Assert.Contains(archives, path => secondResult.ReplacedFolderNote.Contains(path, StringComparison.Ordinal) && File.ReadAllBytes(Path.Combine(path, templateName)).SequenceEqual(Docx("first")));
		Assert.Equal(Docx("second"), File.ReadAllBytes(current));
	}

	[Fact]
	public void AStagingFailure_LeavesLiveFilesAndTheDatabaseUnchanged()
	{
		Mac target = NewMac();
		target.Store.SaveView("Mine", "{}");
		target.Tables.Save(Table(target, "Mine"));
		File.WriteAllText(target.Templates, "This path is a file.");
		CommunityProfile profile = Read(target, ExportAll(FullMac()));

		Assert.ThrowsAny<IOException>(() => target.Service.Apply(profile, CommunityProfileService.AllSections));

		Assert.Equal("Mine", Assert.Single(target.Store.GetSavedViews()).Name);
		Assert.Equal(new[] { "Mine" }, target.Tables.Names());
		Assert.Empty(Directory.GetDirectories(target.Tables.Folder));
		Assert.Equal("This path is a file.", File.ReadAllText(target.Templates));
	}

	[Fact]
	public void AFileReplacementFailure_RestoresBothFoldersAndLeavesTheDatabaseUnchanged()
	{
		Mac target = NewMac();
		target.Store.SaveView("Mine", "{}");
		target.Tables.Save(Table(target, "Mine"));
		string oldTable = File.ReadAllText(target.Tables.PathFor("Mine"));
		string oldTemplate = Path.Combine(target.Templates, "Mine.docx");
		string blocked = Path.Combine(target.Templates, "Not damaged.docx");
		Directory.CreateDirectory(blocked);
		File.WriteAllBytes(oldTemplate, Docx("mine"));
		CommunityProfile profile = Read(target, ExportAll(FullMac()));

		Exception error = Record.Exception(() => target.Service.Apply(profile, CommunityProfileService.AllSections));

		Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
		Assert.Equal("Mine", Assert.Single(target.Store.GetSavedViews()).Name);
		Assert.Equal(50m, target.Store.GetMethods().SubstantialPercent);
		Assert.Empty(target.Store.GetCostDataSets());
		Assert.Empty(target.Store.GetTaxFactors());
		Assert.Equal(new[] { "Mine" }, target.Tables.Names());
		Assert.Equal(oldTable, File.ReadAllText(target.Tables.PathFor("Mine")));
		Assert.Equal(oldTemplate, Assert.Single(Directory.GetFiles(target.Templates, "*.docx")));
		Assert.Equal(Docx("mine"), File.ReadAllBytes(oldTemplate));
		Assert.Equal(blocked, Assert.Single(Directory.GetDirectories(target.Templates)));
		Assert.Empty(Directory.GetDirectories(target.Tables.Folder));

		Directory.Delete(blocked);
		target.Service.Apply(profile, CommunityProfileService.AllSections);
		Assert.Equal(45m, target.Store.GetMethods().SubstantialPercent);
		Assert.Equal(Docx("two"), File.ReadAllBytes(blocked));
	}

	[Fact]
	public async Task AnInterruptedImportRecoversItsFilesWhenTheDatabaseDidNotCommit()
	{
		// Run the same test alone in a scratch process. Exit during SQLite's insert, bypassing catch and finally.
		const string worker = "SDE_TEST_PROFILE_WORKER";
		if (Environment.GetEnvironmentVariable(worker) is string token)
		{
			Assert.True(Guid.TryParseExact(token, "N", out _));
			string folder = Path.Combine(Path.GetTempPath(), "sde-test-" + token);
			Directory.Delete(_folder);
			SdeStore store = new SdeStore(SdeDatabase.Open(Path.Combine(folder, "sde.sqlite")));
			CommunityProfileService service = new CommunityProfileService(store, new DepthTables(Path.Combine(folder, "Depth Tables")),
				Path.Combine(folder, "Letter Templates"), () => null);
			CommunityProfile profile = CommunityProfileFile.Read(Path.Combine(folder, "incoming.sdeprofile"), store.Reference);
			store.Clock = () =>
			{
				Environment.Exit(79);
				return DateTime.Now;
			};
			service.Apply(profile, CommunityProfileService.AllSections);
			Assert.Fail("The worker did not reach the insert.");
		}

		Mac target = NewMac();
		target.Store.SaveView("Mine", "{}");
		target.Tables.Save(Table(target, "Mine"));
		Directory.CreateDirectory(target.Templates);
		string template = Path.Combine(target.Templates, "Not damaged.docx");
		File.WriteAllBytes(template, Docx("original"));
		FullMac().Service.Export(Path.Combine(target.Db.Folder, "incoming.sdeprofile"), CommunityProfileService.AllSections);
		ProcessStartInfo start = new ProcessStartInfo("dotnet")
		{
			ArgumentList =
			{
				typeof(CommunityProfileTests).Assembly.Location, "-method",
				typeof(CommunityProfileTests).FullName + "." + nameof(AnInterruptedImportRecoversItsFilesWhenTheDatabaseDidNotCommit),
			},
			RedirectStandardOutput = true,
			RedirectStandardError = true,
		};
		start.Environment[worker] = Path.GetFileName(target.Db.Folder)["sde-test-".Length..];
		using Process process = Process.Start(start);
		CancellationToken cancellation = TestContext.Current.CancellationToken;
		Task<string> output = process.StandardOutput.ReadToEndAsync(cancellation);
		Task<string> error = process.StandardError.ReadToEndAsync(cancellation);
		try
		{
			await process.WaitForExitAsync(cancellation).WaitAsync(TimeSpan.FromSeconds(30), cancellation);
			Assert.True(process.ExitCode == 79, await output + await error);
		}
		finally
		{
			if (!process.HasExited)
			{
				process.Kill();
			}
		}
		Assert.Equal(Docx("two"), File.ReadAllBytes(template));
		Assert.DoesNotContain("Mine", target.Tables.Names());
		Assert.Equal("Mine", Assert.Single(target.Store.GetSavedViews()).Name);
		Assert.Equal(50m, target.Store.GetMethods().SubstantialPercent);

		Mac other = NewMac();
		CommunityProfileService wrong = new CommunityProfileService(other.Store, target.Tables, target.Templates, () => null);
		Assert.Throws<CommunityProfileException>(wrong.RecoverFiles);
		ProfileFileJournal journal = new ProfileFileJournal(target.Store, target.Tables.Folder, target.Templates);
		using (journal.TakeLock())
		{
			Assert.Throws<IOException>(target.Service.RecoverFiles);
		}
		Assert.Equal(Docx("two"), File.ReadAllBytes(template));
		target.Service.RecoverFiles();
		target.Service.RecoverFiles();
		Assert.Equal(Docx("original"), File.ReadAllBytes(template));
		Assert.Equal("Mine", Assert.Single(target.Tables.Names()));
		Assert.Single(Directory.GetFiles(target.Templates, "*.docx"));
	}

	[Fact]
	public void ACommittedImportWithAPendingJournalKeepsTheNewFiles()
	{
		Mac target = NewMac();
		Guid id = Guid.NewGuid();
		string staged = Directory.CreateDirectory(Path.Combine(target.Templates, ProfileFileJournal.StageName(id))).FullName;
		Directory.CreateDirectory(Path.Combine(target.Templates, "Replaced test"));
		string live = Path.Combine(target.Templates, "Letter.docx");
		File.WriteAllBytes(live, Docx("before"));
		File.WriteAllBytes(Path.Combine(staged, "Letter.docx"), Docx("after"));
		ProfileFileJournal journal = new ProfileFileJournal(target.Store, target.Tables.Folder, target.Templates);
		List<ProfileFileJournal.Replacement> plan = new()
		{
			ProfileFileJournal.Describe(".docx", "Replaced test", new[] { live }, staged),
		};
		journal.Begin(id, plan);
		journal.Publish(id, plan);
		CommunityProfile profile = new CommunityProfile { TaxFactors = new Dictionary<int, decimal> { [2026] = 1.2m } };
		target.Store.ApplyProfile(profile, CommunityProfileService.AllSections, id);
		target.Service.RecoverFiles();
		Assert.False(journal.Pending);
		Assert.Equal(Docx("after"), File.ReadAllBytes(live));
		Assert.Equal(1.2m, target.Store.GetTaxFactors()[2026]);
		Assert.Equal(Docx("before"), File.ReadAllBytes(Path.Combine(target.Templates, "Replaced test", "Letter.docx")));
	}

	[Fact]
	public void AFailedRollbackKeepsTheOriginalAndDoesNotOverwriteANewerFile()
	{
		Mac target = NewMac();
		Directory.CreateDirectory(target.Templates);
		string live = Path.Combine(target.Templates, "Not damaged.docx");
		File.WriteAllBytes(live, Docx("before"));
		CommunityProfile profile = Read(target, ExportAll(FullMac()));
		target.Store.Clock = () =>
		{
			File.WriteAllBytes(live, Docx("edited outside SDE"));
			throw new IOException("Synthetic database failure");
		};
		CommunityProfileException failure = Assert.Throws<CommunityProfileException>(() => target.Service.Apply(profile, CommunityProfileService.AllSections));
		Assert.Contains("Replaced folders", failure.Message);
		Assert.Equal(Docx("edited outside SDE"), File.ReadAllBytes(live));
		string archive = Assert.Single(Directory.GetDirectories(target.Templates, "Replaced *"));
		Assert.Equal(Docx("before"), File.ReadAllBytes(Path.Combine(archive, "Not damaged.docx")));
		Assert.Throws<IOException>(target.Service.RecoverFiles);
		File.WriteAllBytes(live, Docx("two"));
		target.Service.RecoverFiles();
		Assert.Equal(Docx("before"), File.ReadAllBytes(live));
		Assert.Equal(50m, target.Store.GetMethods().SubstantialPercent);
	}

	[Fact]
	public void ADatabaseFailure_RollsBackPublishedFilesInBothFolders()
	{
		Mac target = NewMac();
		target.Store.SaveView("Mine", "{}");
		target.Tables.Save(Table(target, "Mine"));
		Directory.CreateDirectory(target.Templates);
		string oldTemplate = Path.Combine(target.Templates, "Mine.docx");
		File.WriteAllBytes(oldTemplate, Docx("mine"));
		CommunityProfile profile = Read(target, ExportAll(FullMac()));
		using (SqliteConnection c = target.Db.Database.Connect())
		{
			using SqliteCommand command = c.CreateCommand();
			command.CommandText = "CREATE TRIGGER fail_profile BEFORE INSERT ON SavedView BEGIN SELECT RAISE(ABORT, 'test write failure'); END";
			command.ExecuteNonQuery();
		}

		Assert.Throws<SqliteException>(() => target.Service.Apply(profile, CommunityProfileService.AllSections));

		Assert.Equal("Mine", Assert.Single(target.Store.GetSavedViews()).Name);
		Assert.Equal(50m, target.Store.GetMethods().SubstantialPercent);
		Assert.Equal(new[] { "Mine" }, target.Tables.Names());
		Assert.Equal(oldTemplate, Assert.Single(Directory.GetFiles(target.Templates, "*.docx")));
		Assert.Equal(Docx("mine"), File.ReadAllBytes(oldTemplate));
		Assert.Empty(Directory.GetDirectories(target.Tables.Folder));
		Assert.Empty(Directory.GetDirectories(target.Templates));
	}

	[Fact]
	public void ASectionThatIsEmptyInTheFile_EmptiesTheCurrentOne()
	{
		Mac source = NewMac();
		string path = Path.Combine(_folder, "empty.sdeprofile");
		source.Service.Export(path, new[] { ProfileSection.SavedViews });
		Mac target = NewMac();
		target.Store.SaveView("Mine", "{\"Search\":\"mine\"}");

		target.Service.Apply(Read(target, path), new[] { ProfileSection.SavedViews });

		Assert.Empty(target.Store.GetSavedViews());
	}

	[Fact]
	public void ImportTakesABackupFirst()
	{
		Mac source = FullMac();
		string path = ExportAll(source);
		Mac target = NewMac();
		target.Store.SaveView("Mine", "{\"Search\":\"mine\"}");

		ProfileApplyResult result = target.Service.Apply(Read(target, path), new[] { ProfileSection.SavedViews });

		Assert.Contains("before profile import", result.Backup.Reason);
		Assert.True(File.Exists(Path.Combine(result.Backup.Folder, "sde.sqlite")));
		// The backup has the saved view the import then replaced.
		SdeDatabase old = SdeDatabase.Open(Path.Combine(result.Backup.Folder, "sde.sqlite"));
		Assert.Equal("Mine", new SdeStore(old).GetSavedViews().Single().Name);
	}

	[Fact]
	public void IfTheBackupFails_NothingChanges()
	{
		Mac source = FullMac();
		string path = ExportAll(source);
		Mac target = NewMac();
		target.Store.SaveView("Mine", "{\"Search\":\"mine\"}");
		CommunityProfile profile = Read(target, path);
		CommunityProfileService broken = new CommunityProfileService(target.Store, target.Tables, target.Templates, () => throw new IOException("disk full"));

		Assert.Throws<IOException>(() => broken.Apply(profile, CommunityProfileService.AllSections));

		Assert.Equal("Mine", target.Store.GetSavedViews().Single().Name);
		Assert.Empty(target.Tables.Names());
	}

	[Theory]
	[InlineData("Riverside A:B", "Riverside A-B")]
	[InlineData("Import", "Depth table")]
	public void TwoTablesThatWouldShareAFileName_AreRefusedBeforeAnythingChanges(string firstName, string secondName)
	{
		Mac source = FullMac();
		string path = ExportAll(source);
		Mac target = NewMac();
		target.Store.SaveView("Mine", "{\"Search\":\"mine\"}");
		CommunityProfile profile = Read(target, path);
		DepthDamageTable first = profile.DepthTables[0];
		first.Name = firstName;
		profile.DepthTables.Add(new DepthDamageTable { Name = secondName, BuildingType = first.BuildingType, Rows = first.Rows });
		bool backedUp = false;
		CommunityProfileService service = new CommunityProfileService(target.Store, target.Tables, target.Templates, () =>
		{
			backedUp = true;
			return null;
		});

		CommunityProfileException e = Assert.Throws<CommunityProfileException>(() => service.Apply(profile, CommunityProfileService.AllSections));

		Assert.Contains("same file", e.Message);
		Assert.False(backedUp);
		Assert.Equal("Mine", target.Store.GetSavedViews().Single().Name);
		Assert.Empty(target.Tables.Names());
	}

	[Fact]
	public void TheDatabaseSectionsAreAppliedInOneTransaction()
	{
		Mac source = FullMac();
		string path = ExportAll(source);
		Mac target = NewMac();
		target.Store.SaveView("Mine", "{\"Search\":\"mine\"}");
		CommunityProfile profile = Read(target, path);
		// Something only the database can refuse, after the earlier sections were written in the same transaction.
		profile.SavedViews.Add(new ProfileSavedView { Name = profile.SavedViews[0].Name.ToUpperInvariant(), State = "{}" });

		Assert.ThrowsAny<Exception>(() => target.Store.ApplyProfile(profile, new[] { ProfileSection.TaxFactors, ProfileSection.CostData, ProfileSection.SavedViews }));

		Assert.Empty(target.Store.GetTaxFactors());
		Assert.Empty(target.Store.GetCostDataSets());
		Assert.Equal("Mine", target.Store.GetSavedViews().Single().Name);
	}

	[Fact]
	public void AFileOfAnotherKind_OrOfAnUnknownVersion_IsRefused()
	{
		Mac mac = NewMac();
		string good = ExportAll(FullMac());
		JObject newer = JObject.Parse(File.ReadAllText(good));
		newer["FormatVersion"] = 99;
		JObject none = JObject.Parse(File.ReadAllText(good));
		none.Remove("FormatVersion");
		JObject other = JObject.Parse(File.ReadAllText(good));
		other["Format"] = "Something else";

		CommunityProfileException e1 = Assert.Throws<CommunityProfileException>(() => CommunityProfileFile.Parse(newer.ToString(), mac.Store.Reference));
		Assert.Contains("format version 99", e1.Message);
		Assert.Contains("Update SDE", e1.Message);
		Assert.Contains("which version", Assert.Throws<CommunityProfileException>(() => CommunityProfileFile.Parse(none.ToString(), mac.Store.Reference)).Message);
		Assert.Contains("isn't an SDE community profile", Assert.Throws<CommunityProfileException>(() => CommunityProfileFile.Parse(other.ToString(), mac.Store.Reference)).Message);
		Assert.Contains("isn't a readable", Assert.Throws<CommunityProfileException>(() => CommunityProfileFile.Parse("not json at all", mac.Store.Reference)).Message);
		Assert.Contains("isn't a readable", Assert.Throws<CommunityProfileException>(() => CommunityProfileFile.Parse("{\"Format\":\"SDE community profile\",\"FormatVersion\":1,\"TaxFactors\":{\"abc\":1}}", mac.Store.Reference)).Message);
	}

	[Theory]
	[InlineData("[]", "1", "isn't an SDE community profile")]
	[InlineData("{}", "1", "isn't an SDE community profile")]
	[InlineData("\"SDE community profile\"", "9999999999999999999999999", "isn't a readable SDE community profile")]
	[InlineData("\"SDE community profile\"", "\"1\"", "which version")]
	public void MalformedProfileHeaders_ReturnAProfileError(string format, string version, string expected)
	{
		Mac mac = NewMac();
		string path = Path.Combine(_folder, "bad-header.sdeprofile");
		File.WriteAllText(path, $$"""{"format":{{format}},"formatVersion":{{version}},"SavedViews":[]}""");
		Assert.Contains(expected, Assert.Throws<CommunityProfileException>(() => Read(mac, path)).Message);
	}

	[Theory]
	[InlineData("Methods", "SubstantialPercent", 80, "substantial-damage threshold")]
	[InlineData("TaxFactors", "2030", 0, "factor for 2030")]
	[InlineData("TaxFactors", "1500", 1.5, "1500 isn't a damage year")]
	public void ABadValue_IsRefusedBeforeAnythingChanges(string section, string key, double value, string expected)
	{
		Mac mac = NewMac();
		string good = ExportAll(FullMac());
		JObject root = JObject.Parse(File.ReadAllText(good));
		if (section == "Methods")
		{
			root["Methods"][key] = value;
		}
		else
		{
			((JObject)root["TaxFactors"])[key] = value;
		}

		CommunityProfileException ex = Assert.Throws<CommunityProfileException>(() => CommunityProfileFile.Parse(root.ToString(), mac.Store.Reference));

		Assert.Contains(expected, ex.Message);
		Assert.Empty(mac.Store.GetTaxFactors());
	}

	[Fact]
	public void BadDepthTables_CostSets_ViewsAndTemplates_AreRefused()
	{
		Mac mac = NewMac();
		string good = ExportAll(FullMac());
		void Refused(Action<JObject> change, string expected)
		{
			JObject root = JObject.Parse(File.ReadAllText(good));
			change(root);
			Assert.Contains(expected, Assert.Throws<CommunityProfileException>(() => CommunityProfileFile.Parse(root.ToString(), mac.Store.Reference)).Message);
		}

		Refused(r => r["DepthTables"][0]["Rows"][0]["DepthFt"] = 5, "depths must increase");
		Refused(r => r["DepthTables"][0]["Rows"][0]["Percents"] = JObject.Parse("{\"Roof\":150}"), "building element");
		Refused(r => ((JObject)r["DepthTables"][0]["Rows"][0]["Percents"]).Properties().First().Value = 150, "0 to 100 percent");
		Refused(r => r["DepthTables"][1]["Name"] = r["DepthTables"][0]["Name"], "two tables are named");
		Refused(r => r["CostDataSets"][0]["Rows"][0]["CostPerSqFt"] = -5, "per sq ft");
		Refused(r => r["CostDataSets"][0]["Rows"][0]["StoriesID"] = 99999, "doesn't have");
		Refused(r => r["CostDataSets"][0]["Rows"] = new JArray(), "from 1 to");
		Refused(r => r["SavedViews"][0]["State"] = "[1,2]", "doesn't hold a view");
		Refused(r => r["SavedViews"][0]["State"] = new string('x', CommunityProfileFile.MaxViewStateChars + 1), "no filters or more than");
		Refused(r => r["LetterTemplates"][0]["Name"] = "../evil.docx", "usable template name");
		Refused(r => r["LetterTemplates"][0]["Name"] = "letter.exe", "usable template name");
		Refused(r => r["LetterTemplates"][0]["Content"] = Convert.ToBase64String(new byte[] { 1, 2, 3, 4, 5 }), "isn't a Word document");
	}

	[Fact]
	public void CostSetStoriesMustMatchTheStructureType()
	{
		Mac mac = FullMac();
		JObject root = JObject.Parse(File.ReadAllText(ExportAll(mac)));
		JToken residential = root["CostDataSets"][0]["Rows"][0];
		JToken nonResidential = root["CostDataSets"][0]["Rows"][1];
		residential["StoriesID"] = 101;
		CommunityProfileException wrongResidential = Assert.Throws<CommunityProfileException>(() => CommunityProfileFile.Parse(root.ToString(), mac.Store.Reference));
		Assert.Contains("\"1 Story\"", wrongResidential.Message);
		Assert.Contains("One Story (Standard)", wrongResidential.Message);
		residential["StoriesID"] = 104;

		nonResidential["StoriesID"] = 104;
		CommunityProfileException wrongNonResidential = Assert.Throws<CommunityProfileException>(() => CommunityProfileFile.Parse(root.ToString(), mac.Store.Reference));
		Assert.Contains("\"One Story (Standard)\"", wrongNonResidential.Message);
		Assert.Contains("1 Story", wrongNonResidential.Message);
		nonResidential["StoriesID"] = 101;

		CommunityProfile accepted = CommunityProfileFile.Parse(root.ToString(), mac.Store.Reference);
		Assert.Equal(new[] { 104, 101 }, accepted.CostDataSets[0].Rows.Select(r => r.StoriesID));
	}

	[Fact]
	public void AnOversizedFile_OrOversizedTemplates_AreRefused()
	{
		Mac mac = NewMac();
		string big = Path.Combine(_folder, "big.sdeprofile");
		using (FileStream f = File.Create(big))
		{
			f.SetLength(CommunityProfileFile.MaxFileBytes + 1);
		}
		Assert.Contains("never more than", Assert.Throws<CommunityProfileException>(() => CommunityProfileFile.Read(big, mac.Store.Reference)).Message);

		CommunityProfile p = new CommunityProfile
		{
			LetterTemplates = new List<ProfileLetterTemplate> { new ProfileLetterTemplate { Name = "Big.docx", Content = Docx("x").Concat(new byte[CommunityProfileFile.MaxTemplateBytes]).ToArray() } },
		};
		Assert.Contains("larger than", Assert.Throws<CommunityProfileException>(() => CommunityProfileFile.Validate(p, mac.Store.Reference)).Message);
		p.LetterTemplates = Enumerable.Range(0, CommunityProfileFile.MaxTemplates + 1).Select(i => new ProfileLetterTemplate { Name = $"T{i}.docx", Content = Docx("x") }).ToList();
		Assert.Contains("The most allowed", Assert.Throws<CommunityProfileException>(() => CommunityProfileFile.Validate(p, mac.Store.Reference)).Message);
	}

	[Fact]
	public void ExportRefusesATableTheImportWouldRefuse_AndSortsRowsByDepth()
	{
		Mac mac = NewMac();
		DepthDamageTable table = Table(mac, "Typed backwards");
		table.Rows.Reverse();
		mac.Tables.Save(table);
		string path = Path.Combine(_folder, "tables.sdeprofile");

		mac.Service.Export(path, new[] { ProfileSection.DepthTables });
		Assert.Equal(new[] { 0m, 2m }, Read(mac, path).DepthTables[0].Rows.Select(r => r.DepthFt).ToArray());

		table.Rows.Add(new DepthDamageRow { DepthFt = 2m });
		mac.Tables.Save(table);
		Assert.Contains("depths must increase", Assert.Throws<CommunityProfileException>(() => mac.Service.Export(path, new[] { ProfileSection.DepthTables })).Message);
	}

	[Fact]
	public void TheHeaderCarriesTheVersionAndTheCommunityName()
	{
		Mac mac = FullMac();
		string path = ExportAll(mac);

		JObject root = JObject.Parse(File.ReadAllText(path));

		Assert.Equal("SDE community profile", (string)root["Format"]);
		Assert.Equal(1, (int)root["FormatVersion"]);
		Assert.False(string.IsNullOrEmpty((string)root["AppVersion"]));
		Assert.NotNull(root["WrittenOn"]);
	}
}
