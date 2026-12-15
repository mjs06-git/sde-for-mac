using System.Reflection;
using ClosedXML.Excel;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.Interop.Tests;

/// <summary>Bringing an edited Excel export back in: the column table, the preview, the save and Revert.</summary>
public class ExcelRoundTripTests
{
	private static string Export(TempDatabase t, bool leaveOutOwner = false, string name = "export.xlsx")
	{
		string path = Path.Combine(t.Folder, name);
		ExcelExport.Write(t.Store.LoadAllAssessments(), t.Store.Reference, path, leaveOutOwner);
		return path;
	}

	/// <summary>Sets cells of one data row (row 2 unless given) of an exported file; the value is text, a number or a date, as Excel would keep it.</summary>
	private static void Edit(string path, IReadOnlyDictionary<string, object> cells, int row = 2)
	{
		using XLWorkbook wb = new XLWorkbook(path);
		IXLWorksheet ws = wb.Worksheet(1);
		Dictionary<string, int> columns = new();
		for (int c = 1; c <= 218; c++)
		{
			columns.TryAdd(ws.Cell(1, c).GetString(), c);
		}
		foreach ((string header, object value) in cells)
		{
			IXLCell cell = ws.Cell(row, columns[header]);
			switch (value)
			{
				case string s:
					cell.SetValue(s);
					break;
				case DateTime d:
					cell.SetValue(d);
					break;
				case double n:
					cell.SetValue(n);
					break;
				default:
					throw new ArgumentException("Unsupported cell value.");
			}
		}
		wb.Save();
	}

	private static RoundTripPreview Preview(TempDatabase t, string path)
	{
		SourceTable table = ExcelRoundTrip.ReadExport(path);
		Assert.NotNull(table);
		return ExcelRoundTrip.Preview(table, t.Store);
	}

	[Fact]
	public void SharedStructure_EditsOnDifferentRowsDoNotOverwriteEachOther()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile first = SampleCases.RanchFlood(t.Store);
		t.Store.CreateAssessment(first.Property.PropertyID, false);
		string path = Export(t);
		Edit(path, new Dictionary<string, object> { ["Base Flood Elevation"] = 12d }, 2);
		Edit(path, new Dictionary<string, object> { ["Inspector Name"] = "Second row" }, 3);
		RoundTripPreview preview = Preview(t, path);
		Assert.All(preview.Rows, r => Assert.Empty(r.Problems));
		RoundTripResult result = ExcelRoundTrip.Import(t.Store, preview, path);
		Assert.Equal(2, result.Changed);
		Assert.Equal(12m, t.Store.GetProperty(first.Property.PropertyID).BFE);
		Assert.Single(t.Store.GetBatch(result.BatchId), h => h.Field == "Property.BFE");
		Assert.Contains(preview.Rows, r => t.Store.LoadAssessment(r.AssessmentID.Value).Assessment.InspectorName == "Second row");
	}

	[Theory]
	[InlineData(false, false)]
	[InlineData(false, true)]
	[InlineData(true, false)]
	[InlineData(true, true)]
	public void SharedStructure_UndoWaitsForALockedSiblingInEitherWorkbookOrder(bool reverse, bool checkedOut)
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile first = SampleCases.RanchFlood(t.Store);
		AssessmentFile second = t.Store.CreateAssessment(first.Property.PropertyID, false);
		Guid id = second.Assessment.AssessmentID;
		string path = Path.Combine(t.Folder, "reordered.xlsx");
		ExcelExport.Write(reverse ? new[] { second, first } : new[] { first, second }, t.Store.Reference, path);
		Edit(path, new Dictionary<string, object> { ["Base Flood Elevation"] = 12d }, reverse ? 3 : 2);
		Edit(path, new Dictionary<string, object> { ["Inspector Name"] = "Second inspector" }, reverse ? 2 : 3);
		RoundTripResult result = ExcelRoundTrip.Import(t.Store, Preview(t, path), path);
		Assert.Equal(2, result.Changed);
		Assert.Equal(first.Assessment.AssessmentID, Assert.Single(t.Store.GetBatch(result.BatchId), h => h.Field == "Property.BFE").AssessmentID);
		if (checkedOut)
		{
			WorkPackages.CheckOut(t.Store, new[] { id }, Path.Combine(t.Folder, "out.sdework"), "Team");
		}
		else
		{
			t.Store.SetStatus(id, AssessmentStatus.Final);
		}

		BulkResult blocked = t.Store.RevertBatch(result.BatchId);
		Assert.Equal(id, Assert.Single(blocked.Locked));
		Assert.Equal(0, blocked.Changed);
		Assert.Equal(12m, t.Store.GetProperty(first.Property.PropertyID).BFE);
		Assert.Equal("Second inspector", t.Store.LoadAssessment(id).Assessment.InspectorName);
		Assert.False(t.Store.ListBatches().Single(b => b.BatchId == result.BatchId).Reverted);
		if (checkedOut)
		{
			t.Store.TakeBack(id);
		}
		else
		{
			t.Store.SetStatus(id, AssessmentStatus.Reviewed, "Reopen");
		}
		BulkResult retry = t.Store.RevertBatch(result.BatchId);
		Assert.Empty(retry.Locked);
		Assert.Equal(0, retry.ChangedSince);
		Assert.Null(t.Store.GetProperty(first.Property.PropertyID).BFE);
		Assert.Null(t.Store.LoadAssessment(id).Assessment.InspectorName);
		Assert.True(t.Store.ListBatches().Single(b => b.BatchId == result.BatchId).Reverted);
	}

	[Theory]
	[InlineData(false, false)]
	[InlineData(false, true)]
	[InlineData(true, false)]
	[InlineData(true, true)]
	public void SharedStructure_ResolvesCountiesAgainstTheCombinedStateInEitherOrder(bool reverse, bool compatible)
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile first = SampleCases.RanchFlood(t.Store);
		t.Store.CreateAssessment(first.Property.PropertyID, false);
		string path = Export(t);
		int stateRow = reverse ? 3 : 2;
		int countyRow = reverse ? 2 : 3;
		Edit(path, new Dictionary<string, object> { ["Structure State"] = "Alabama" }, stateRow);
		Edit(path, new Dictionary<string, object>
		{
			["Structure County/Parish"] = compatible ? "Autauga" : "Adams",
			["Inspector Name"] = "An independent edit",
		}, countyRow);
		RoundTripPreview preview = Preview(t, path);
		Assert.Equal(compatible ? 0 : 2, preview.ProblemCount);
		Assert.Equal(compatible ? 3 : 1, preview.ChangeCount);
		if (!compatible)
		{
			Assert.Contains(preview.Rows[stateRow - 2].Problems, s => s.Contains("Structure State"));
			Assert.Contains(preview.Rows[countyRow - 2].Problems, s => s.Contains("Structure County/Parish"));
		}

		RoundTripResult result = ExcelRoundTrip.Import(t.Store, preview, path);
		PropertyRecord saved = t.Store.GetProperty(first.Property.PropertyID);
		Assert.Equal(compatible ? 1 : 36, saved.StateID);
		Assert.Equal(compatible ? 1 : (int?)null, saved.CountyID);
		Assert.Equal("An independent edit", t.Store.LoadAssessment(preview.Rows[countyRow - 2].AssessmentID.Value).Assessment.InspectorName);
		List<EditHistoryRecord> history = t.Store.GetBatch(result.BatchId);
		Assert.Equal(preview.ChangeCount, history.Count(h => h.Field != null));
		if (compatible)
		{
			Assert.Equal(preview.Rows[stateRow - 2].AssessmentID, Assert.Single(history, h => h.Field == "Property.StateID").AssessmentID);
			Assert.Equal(preview.Rows[countyRow - 2].AssessmentID, Assert.Single(history, h => h.Field == "Property.CountyID").AssessmentID);
		}
	}

	[Fact]
	public void ParentOnlyEdits_CannotLeaveAnExistingCountyOrMailingCountyInTheWrongState()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile first = SampleCases.RanchFlood(t.Store);
		first.Property.MailingStateID = 36;
		first.Property.CountyID = first.Property.MailingCountyID = t.Store.Reference.CountiesIn(36).First().CountyID;
		t.Store.SaveAssessment(first);
		string path = Export(t);
		Edit(path, new Dictionary<string, object> { ["Structure State"] = "Alabama", ["Mailing State"] = "Alabama" });
		RoundTripPreview preview = Preview(t, path);
		Assert.Equal(2, preview.ProblemCount);
		Assert.False(preview.CanImport);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void SharedStructure_StoriesAndUseSeeTheCombinedType(bool reverse)
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile first = SampleCases.RanchFlood(t.Store);
		t.Store.CreateAssessment(first.Property.PropertyID, false);
		string path = Export(t);
		Edit(path, new Dictionary<string, object> { ["Structure Type"] = "Non-Residential" }, reverse ? 3 : 2);
		Edit(path, new Dictionary<string, object>
		{
			["Number of Stories"] = "1 Story",
			["Structure Use (Only for Non-Residential Structures)"] = "Restaurants",
		}, reverse ? 2 : 3);
		RoundTripPreview preview = Preview(t, path);
		Assert.All(preview.Rows, r => Assert.Empty(r.Problems));
		Assert.Equal(2, ExcelRoundTrip.Import(t.Store, preview, path).Changed);
		PropertyRecord saved = t.Store.GetProperty(first.Property.PropertyID);
		Assert.Equal(2, saved.StructureTypeID);
		Assert.Equal(101, saved.StoryTypeID);
		Assert.Equal(109, saved.StructureUseID);
	}

	[Fact]
	public void ATypeReset_CannotEraseAConflictingStoriesChoice()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile first = SampleCases.RanchFlood(t.Store);
		t.Store.CreateAssessment(first.Property.PropertyID, false);
		string path = Export(t);
		Edit(path, new Dictionary<string, object> { ["Structure Type"] = "Non-Residential", ["Number of Stories"] = "1 Story" }, 2);
		Edit(path, new Dictionary<string, object> { ["Number of Stories"] = "2 thru 4", ["Structure City"] = "Newtown" }, 3);
		RoundTripPreview preview = Preview(t, path);
		Assert.All(preview.Rows, r => Assert.Contains(r.Problems, p => p.Contains("Number of Stories")));
		Assert.Equal("Property.City", Assert.Single(preview.Rows.SelectMany(r => r.Changes)).Key);

		ExcelRoundTrip.Import(t.Store, preview, path);
		PropertyRecord saved = t.Store.GetProperty(first.Property.PropertyID);
		Assert.Equal(1, saved.StructureTypeID);
		Assert.Equal(104, saved.StoryTypeID);
		Assert.Equal("Newtown", saved.City);
	}

	[Fact]
	public void Import_ReplaysOnlyPreviewedEditsOverCurrentAssessmentAndChildren()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		Guid id = f.Assessment.AssessmentID;
		string path = Export(t);
		Edit(path, new Dictionary<string, object> { ["Base Flood Elevation"] = 12d, ["Base Cost"] = 135d });
		RoundTripPreview preview = Preview(t, path);
		Assert.Equal(2, preview.ChangeCount);
		t.Store.Apply(id, current =>
		{
			current.Assessment.InspectorName = "Later inspector";
			current.ElementPercentages[0].UserDamage = 81m;
			current.AdditionalAdjustments[0].AdjustmentName = "Later adjustment";
			current.Attachments.Add(new AttachmentRecord { FileName = "photo.jpg", Active = true, AttachmentType = "Photo" });
		});

		RoundTripResult result = ExcelRoundTrip.Import(t.Store, preview, path);
		AssessmentFile after = t.Store.LoadAssessment(id);
		Assert.Equal(12m, after.Property.BFE);
		Assert.Equal(135m, after.Assessment.BaseCost);
		Assert.Equal("Later inspector", after.Assessment.InspectorName);
		Assert.Equal(81m, after.ElementPercentages[0].UserDamage);
		Assert.Equal("Later adjustment", after.AdditionalAdjustments[0].AdjustmentName);
		Assert.Equal("photo.jpg", Assert.Single(after.Attachments).FileName);
		Assert.Equal(new[] { "Assessment.BaseCost", "Property.BFE" }, t.Store.GetBatch(result.BatchId).Where(h => h.Field != null).Select(h => h.Field).Order());
	}

	[Theory]
	[InlineData("assessment")]
	[InlineData("structure")]
	[InlineData("dependent")]
	public void StalePreview_RefusesTheWholeImportWhenAProposedOrDependentValueChanged(string change)
	{
		using TempDatabase t = new TempDatabase();
		SampleCases.RanchFlood(t.Store);
		SampleCases.RanchFlood(t.Store);
		string path = Export(t);
		Edit(path, new Dictionary<string, object> { ["Inspector Name"] = "First row" }, 2);
		Edit(path, new Dictionary<string, object>
		{
			["Inspector Name"] = "Second row",
			["Base Flood Elevation"] = 12d,
			["Cause of Damage"] = t.Store.Reference.LookupName(22),
		}, 3);
		RoundTripPreview preview = Preview(t, path);
		Guid id = preview.Rows[1].AssessmentID.Value;
		t.Store.Apply(id, f =>
		{
			if (change == "assessment")
			{
				f.Assessment.InspectorName = "Later";
			}
			else if (change == "structure")
			{
				f.Property.BFE = 18m;
			}
			else
			{
				f.Assessment.DurationOfFlood = 40m;
			}
		});
		VersionStamp stamp = t.Store.GetStamp(id);
		InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => ExcelRoundTrip.Import(t.Store, preview, path));
		Assert.Contains("preview", error.Message);
		Assert.Equal(stamp, t.Store.GetStamp(id));
		Assert.Equal("Inspector A", t.Store.LoadAssessment(preview.Rows[0].AssessmentID.Value).Assessment.InspectorName);
		Assert.DoesNotContain(t.Store.GetHistory(id), h => h.Via == SaveVia.Import);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void Import_RevalidatesChoicesAfterAStateChangeOrLateLock(bool lockStateRow)
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile first = SampleCases.RanchFlood(t.Store);
		t.Store.CreateAssessment(first.Property.PropertyID, false);
		string path = Export(t);
		if (lockStateRow)
		{
			Edit(path, new Dictionary<string, object> { ["Structure State"] = "Alabama" }, 2);
		}
		Edit(path, new Dictionary<string, object> { ["Structure County/Parish"] = lockStateRow ? "Autauga" : "Adams" }, 3);
		RoundTripPreview preview = Preview(t, path);
		Assert.Equal(0, preview.ProblemCount);
		if (lockStateRow)
		{
			t.Store.SetStatus(preview.Rows[0].AssessmentID.Value, AssessmentStatus.Final);
		}
		else
		{
			t.Store.Apply(first.Assessment.AssessmentID, f => f.Property.StateID = 1);
		}
		Assert.Throws<InvalidOperationException>(() => ExcelRoundTrip.Import(t.Store, preview, path));
		Assert.Null(t.Store.GetProperty(first.Property.PropertyID).CountyID);
	}

	[Fact]
	public void SharedStructure_LockingAnEditedRowAfterPreviewDoesNotApplyItsStructureEdit()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile first = SampleCases.RanchFlood(t.Store);
		t.Store.CreateAssessment(first.Property.PropertyID, false);
		string path = Export(t);
		Edit(path, new Dictionary<string, object> { ["Base Flood Elevation"] = 12d }, 2);
		Edit(path, new Dictionary<string, object> { ["Inspector Name"] = "Other" }, 3);
		RoundTripPreview preview = Preview(t, path);
		t.Store.SetStatus(preview.Rows[0].AssessmentID.Value, AssessmentStatus.Final);
		PropertyRecord current = t.Store.GetProperty(first.Property.PropertyID);
		current.City = "Changed after preview";
		t.Store.SaveProperty(current);
		RoundTripResult result = ExcelRoundTrip.Import(t.Store, preview, path);
		Assert.Equal(1, result.Locked);
		Assert.Equal(1, result.Changed);
		Assert.Null(t.Store.GetProperty(first.Property.PropertyID).BFE);
		Assert.Equal("Changed after preview", t.Store.GetProperty(first.Property.PropertyID).City);
		Assert.Equal("Other", t.Store.LoadAssessment(preview.Rows[1].AssessmentID.Value).Assessment.InspectorName);
	}

	[Fact]
	public void SharedStructure_MatchingEditsAreRecordedOnceAndUnchangedRowsStayUnchanged()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile first = SampleCases.RanchFlood(t.Store);
		t.Store.CreateAssessment(first.Property.PropertyID, false);
		t.Store.CreateAssessment(first.Property.PropertyID, false);
		string path = Export(t);
		Edit(path, new Dictionary<string, object> { ["Base Flood Elevation"] = 12d }, 2);
		Edit(path, new Dictionary<string, object> { ["Base Flood Elevation"] = 12d }, 3);
		RoundTripPreview preview = Preview(t, path);
		Assert.Equal(RoundTripStatus.Unchanged, preview.Rows[2].Status);
		RoundTripResult result = ExcelRoundTrip.Import(t.Store, preview, path);
		Assert.Equal(12m, t.Store.GetProperty(first.Property.PropertyID).BFE);
		Assert.Single(t.Store.GetBatch(result.BatchId), h => h.Field == "Property.BFE");
	}

	[Fact]
	public void SharedStructure_ConflictingEditsAreReportedAndNeitherValueIsImported()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile first = SampleCases.RanchFlood(t.Store);
		t.Store.CreateAssessment(first.Property.PropertyID, false);
		string path = Export(t);
		Edit(path, new Dictionary<string, object> { ["Base Flood Elevation"] = 12d, ["Inspector Name"] = "First" }, 2);
		Edit(path, new Dictionary<string, object> { ["Base Flood Elevation"] = 15d, ["Inspector Name"] = "Second" }, 3);
		RoundTripPreview preview = Preview(t, path);
		Assert.All(preview.Rows, r => Assert.Contains(r.Problems, p => p.Contains("Base Flood Elevation")));
		RoundTripResult result = ExcelRoundTrip.Import(t.Store, preview, path);
		Assert.Null(t.Store.GetProperty(first.Property.PropertyID).BFE);
		Assert.DoesNotContain(t.Store.GetBatch(result.BatchId), h => h.Field == "Property.BFE");
	}

	[Fact]
	public void SharedStructure_ConflictsDoNotDiscardOtherStructureEdits()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile first = SampleCases.RanchFlood(t.Store);
		t.Store.CreateAssessment(first.Property.PropertyID, false);
		string path = Export(t);
		Edit(path, new Dictionary<string, object> { ["Base Flood Elevation"] = 12d, ["Structure City"] = "Newtown" }, 2);
		Edit(path, new Dictionary<string, object> { ["Base Flood Elevation"] = 15d }, 3);
		RoundTripPreview preview = Preview(t, path);
		Assert.All(preview.Rows, r => Assert.Contains(r.Problems, p => p.Contains("Base Flood Elevation")));
		Assert.Equal(RoundTripStatus.Unchanged, preview.Rows[1].Status);
		ExcelRoundTrip.Import(t.Store, preview, path);
		PropertyRecord saved = t.Store.GetProperty(first.Property.PropertyID);
		Assert.Null(saved.BFE);
		Assert.Equal("Newtown", saved.City);
	}

	[Fact]
	public void EveryExportColumn_IsMappedToAnEditableFieldOrLeftOutWithAReason()
	{
		IReadOnlyList<ExportColumn> info = ExcelExport.ColumnInfo;
		Assert.Equal(ExcelExport.Headers, info.Select(c => c.Header).ToList());
		Assert.Equal(info.Count, info.Select(c => c.Header).Distinct().Count());
		foreach (ExportColumn c in info)
		{
			if (c.IsImported)
			{
				Assert.NotNull(FieldCatalog.Get(c.FieldKey));
				Assert.Null(c.NotImportedReason);
			}
			else
			{
				Assert.False(string.IsNullOrWhiteSpace(c.NotImportedReason), c.Header);
			}
		}
		// A field is filled by one column only.
		Assert.Equal(info.Count(c => c.IsImported), info.Where(c => c.IsImported).Select(c => c.FieldKey).Distinct().Count());
		// The values that identify or are worked out are never read back.
		Assert.All(new[] { "AssessmentID", "PropertyID", "Percent Damaged", "Replacement Cost", "Computed Damages", "Damage Message", "Total Square Footage" },
			h => Assert.False(info.Single(c => c.Header == h).IsImported, h));
		Assert.Equal(79, info.Count(c => c.IsImported));
	}

	[Fact]
	public void OwnerMembers_AreExactlyWhatWithoutOwnerDetailsBlanks()
	{
		PropertyRecord filled = new PropertyRecord();
		foreach (PropertyInfo p in typeof(PropertyRecord).GetProperties().Where(p => p.CanWrite))
		{
			Type type = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
			if (type == typeof(string))
			{
				p.SetValue(filled, "x");
			}
			else if (type == typeof(int))
			{
				p.SetValue(filled, 7);
			}
		}
		PropertyRecord stripped = filled.WithoutOwnerDetails();
		HashSet<string> blanked = typeof(PropertyRecord).GetProperties().Where(p => p.CanWrite && !Equals(p.GetValue(filled), p.GetValue(stripped))).Select(p => p.Name).ToHashSet();
		Assert.Equal(blanked.Order(), ExcelRoundTrip.OwnerMembers.Order());
	}

	[Fact]
	public void UnchangedExport_ChangesNothing_EvenWhereTheExportRoundsForDisplay()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		f.Property.BFE = 10.126m;
		f.Property.Latitude = 39.1234567m;
		f.Assessment.BaseCost = 118.756m;
		t.Store.SaveAssessment(f);
		string path = Export(t);

		RoundTripPreview preview = Preview(t, path);

		RoundTripRow row = Assert.Single(preview.Rows);
		Assert.Equal(RoundTripStatus.Unchanged, row.Status);
		Assert.Empty(row.Changes);
		Assert.Empty(row.Problems);
		Assert.False(preview.CanImport);
		Assert.Empty(preview.MissingColumns);
		Assert.False(preview.OwnerDetailsLeftOut);
	}

	[Theory]
	[InlineData("\r")]
	[InlineData("\r\n")]
	[InlineData("\n")]
	public void EquivalentWorkbookLineEndings_LeaveOriginalTextAndHistoryIntact(string lineBreak)
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		string original = "First line" + lineBreak + "Second line";
		f.Property.StructureInformation = original;
		f.Assessment.InspectorName = original;
		t.Store.SaveAssessment(f);
		string path = Export(t);
		Assert.Equal(RoundTripStatus.Unchanged, Assert.Single(Preview(t, path).Rows).Status);

		Edit(path, new Dictionary<string, object> { ["Structure City"] = "Newtown" });
		RoundTripPreview preview = Preview(t, path);
		Assert.Equal("Property.City", Assert.Single(Assert.Single(preview.Rows).Changes).Key);
		RoundTripResult result = ExcelRoundTrip.Import(t.Store, preview, path);
		Assert.Equal("Property.City", Assert.Single(t.Store.GetBatch(result.BatchId), h => h.Field != null).Field);
		AssessmentFile after = t.Store.LoadAssessment(f.Assessment.AssessmentID);
		Assert.Equal(original, after.Property.StructureInformation);
		Assert.Equal(original, after.Assessment.InspectorName);
	}

	[Fact]
	public void EditedCells_ArePreviewedFieldByField_SavedAsOneBatch_AndRevertPutsThemBack()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile saved = SampleCases.RanchFlood(t.Store);
		Guid id = saved.Assessment.AssessmentID;
		ReferenceData reference = t.Store.Reference;
		string otherFoundation = reference.OfType(LookupTypes.Foundation).First(l => l.LookupID != 45).LookupFieldName;
		string county = reference.CountiesIn(36).First().County;
		string path = Export(t);
		Edit(path, new Dictionary<string, object>
		{
			["Inspector Name"] = "Inspector B",
			["Date of Damage"] = new DateTime(2026, 9, 20),
			["Base Cost"] = 120.5d,
			["Foundation (Only for Residential Structures)"] = otherFoundation,
			["Year of Construction"] = 1975d,
			["Structure County/Parish"] = county,
			["Structure City"] = "Newtown",
			["Appraisal"] = "$250,000.00",
			["Duration of Flood"] = "1,450",
		});

		RoundTripPreview preview = Preview(t, path);

		RoundTripRow row = Assert.Single(preview.Rows);
		Assert.Equal(RoundTripStatus.Changed, row.Status);
		Assert.Empty(row.Problems);
		Dictionary<string, RoundTripChange> changes = row.Changes.ToDictionary(c => c.Key);
		Assert.Equal(9, changes.Count);
		Assert.Equal("Inspector A", changes["Assessment.InspectorName"].OldValue);
		Assert.Equal("Inspector B", changes["Assessment.InspectorName"].NewValue);
		Assert.Equal("Sep 14, 2026", changes["Assessment.DateDamageOccurred"].OldValue);
		Assert.Equal("Sep 20, 2026", changes["Assessment.DateDamageOccurred"].NewValue);
		Assert.Equal("$118.75", changes["Assessment.BaseCost"].OldValue);
		Assert.Equal("$120.50", changes["Assessment.BaseCost"].NewValue);
		Assert.Equal("Crawlspace", changes["Property.FoundationTypeID"].OldValue);
		Assert.Equal(otherFoundation, changes["Property.FoundationTypeID"].NewValue);
		Assert.Equal(county, changes["Property.CountyID"].NewValue);
		Assert.Equal("$250,000.00", changes["Assessment.MarketAppraisal"].NewValue);
		Assert.Equal(1, preview.Count(RoundTripStatus.Changed));
		Assert.True(preview.CanImport);
		// Nothing is saved by a preview.
		Assert.Equal("Inspector A", t.Store.LoadAssessment(id).Assessment.InspectorName);

		RoundTripResult result = ExcelRoundTrip.Import(t.Store, preview, path);

		Assert.Equal(1, result.Changed);
		Assert.NotNull(result.BatchId);
		AssessmentFile after = t.Store.LoadAssessment(id);
		Assert.Equal("Inspector B", after.Assessment.InspectorName);
		Assert.Equal(new DateTime(2026, 9, 20), after.Assessment.DateDamageOccurred);
		Assert.Equal(120.5m, after.Assessment.BaseCost);
		Assert.Equal(1975, after.Property.YearOfConstruction);
		Assert.Equal("Newtown", after.Property.City);
		Assert.Equal(250000m, after.Assessment.MarketAppraisal);
		Assert.Equal(1450m, after.Assessment.DurationOfFlood);
		Assert.Equal(otherFoundation, reference.LookupName(after.Property.FoundationTypeID));
		// The percent damaged follows the new base cost, as it does after an edit in the editor.
		Assert.NotEqual(saved.Assessment.PercentDamage, after.Assessment.PercentDamage);
		Assert.All(t.Store.GetBatch(result.BatchId), h => Assert.Equal(result.BatchId, h.BatchId));
		Assert.True(t.Store.GetBatch(result.BatchId).Count >= 9);

		BulkResult reverted = t.Store.RevertBatch(result.BatchId);

		Assert.Equal(1, reverted.Changed);
		AssessmentFile back = t.Store.LoadAssessment(id);
		Assert.Equal("Inspector A", back.Assessment.InspectorName);
		Assert.Equal(new DateTime(2026, 9, 14), back.Assessment.DateDamageOccurred);
		Assert.Equal(118.75m, back.Assessment.BaseCost);
		Assert.Equal(1962, back.Property.YearOfConstruction);
		Assert.Equal(45, back.Property.FoundationTypeID);
		Assert.Null(back.Property.CountyID);
		Assert.Equal(saved.Assessment.PercentDamage, back.Assessment.PercentDamage);
	}

	[Fact]
	public void CalculatedColumns_AreIgnoredAndListed()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile saved = SampleCases.RanchFlood(t.Store);
		string path = Export(t);
		Edit(path, new Dictionary<string, object>
		{
			["Percent Damaged"] = "5.00",
			["Replacement Cost"] = "$1.00",
			["Damage Message"] = "Nothing to see",
			["Damage Element 1 Percent Damaged"] = "99.00",
			["Cost Adjustment 1 Quantity"] = "9.00",
			["Total Square Footage"] = "5,000.00",
		});

		RoundTripPreview preview = Preview(t, path);

		Assert.Equal(RoundTripStatus.Unchanged, preview.Rows.Single().Status);
		Assert.False(preview.CanImport);
		Dictionary<string, ExportColumn> left = preview.NotImported.ToDictionary(c => c.Header);
		Assert.Contains("Percent Damaged", left.Keys);
		Assert.Contains("Replacement Cost", left.Keys);
		Assert.Contains("Total Square Footage", left.Keys);
		Assert.Contains("Cost Adjustment 1 Quantity", left.Keys);
		Assert.All(left.Values, c => Assert.False(string.IsNullOrWhiteSpace(c.NotImportedReason)));
		Assert.Equal(saved.Assessment.PercentDamage, t.Store.LoadAssessment(saved.Assessment.AssessmentID).Assessment.PercentDamage);
	}

	[Fact]
	public void ExportWithoutOwnerDetails_NeverErasesAnOwner()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile saved = SampleCases.RanchFlood(t.Store);
		saved.Property.MailingOwnerLastName = "Mailer";
		saved.Property.PhoneNumber = "555-0100";
		t.Store.SaveAssessment(saved);
		string path = Export(t, leaveOutOwner: true);
		Edit(path, new Dictionary<string, object> { ["Inspector Name"] = "Inspector B" });

		RoundTripPreview preview = Preview(t, path);

		Assert.True(preview.OwnerDetailsLeftOut);
		RoundTripRow row = Assert.Single(preview.Rows);
		Assert.Equal(new[] { "Assessment.InspectorName" }, row.Changes.Select(c => c.Key).ToArray());
		Assert.Contains(preview.NotImported, c => c.Header == "Structure Owner First Name");
		Assert.Contains(preview.NotImported, c => c.Header == "Mailing Phone Number");
		ExcelRoundTrip.Import(t.Store, preview, path);
		AssessmentFile after = t.Store.LoadAssessment(saved.Assessment.AssessmentID);
		Assert.Equal("Pat", after.Property.OwnerFirstName);
		Assert.Equal("Example", after.Property.OwnerLastName);
		Assert.Equal("Mailer", after.Property.MailingOwnerLastName);
		Assert.Equal("555-0100", after.Property.PhoneNumber);
		Assert.Equal("Inspector B", after.Assessment.InspectorName);
	}

	[Fact]
	public void ExportWithoutOwnerDetails_OneTypedOwner_ChangesThatRowOnly()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile first = SampleCases.RanchFlood(t.Store);
		AssessmentFile second = SampleCases.RanchFlood(t.Store);
		string path = Export(t, leaveOutOwner: true);
		Edit(path, new Dictionary<string, object> { ["Structure Owner First Name"] = "Sam" });

		RoundTripPreview preview = Preview(t, path);

		Assert.True(preview.OwnerDetailsLeftOut);
		RoundTripRow typed = Assert.Single(preview.Rows, r => r.Status == RoundTripStatus.Changed);
		RoundTripChange change = Assert.Single(typed.Changes);
		Assert.Equal(("Pat", "Sam"), (change.OldValue, change.NewValue));
		ExcelRoundTrip.Import(t.Store, preview, path);
		AssessmentFile[] after = { t.Store.LoadAssessment(first.Assessment.AssessmentID), t.Store.LoadAssessment(second.Assessment.AssessmentID) };
		Assert.Equal(new[] { "Pat", "Sam" }, after.Select(f => f.Property.OwnerFirstName).Order());
		Assert.All(after, f => Assert.Equal("Example", f.Property.OwnerLastName));
	}

	[Fact]
	public void UnmarkedExportWithoutOwnerDetails_AsFrom400_StillLeavesTheBlankOwnerColumnsOut()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile saved = SampleCases.RanchFlood(t.Store);
		string path = Export(t, leaveOutOwner: true);
		Assert.True(ExcelExport.OwnersLeftOut(path));
		using (XLWorkbook wb = new XLWorkbook(path))
		{
			wb.CustomProperties.Delete(ExcelExport.OwnersLeftOutProperty);
			wb.Save();
		}
		Assert.False(ExcelExport.OwnersLeftOut(path));
		Assert.False(ExcelExport.OwnersLeftOut(Export(t, name: "full.xlsx")));

		RoundTripPreview preview = Preview(t, path);

		Assert.True(preview.OwnerDetailsLeftOut);
		Assert.Equal(RoundTripStatus.Unchanged, Assert.Single(preview.Rows).Status);
		Assert.Equal("Pat", t.Store.LoadAssessment(saved.Assessment.AssessmentID).Property.OwnerFirstName);
	}

	[Fact]
	public void FullExport_BlankedOwnerCell_IsAnEdit()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile saved = SampleCases.RanchFlood(t.Store);
		string path = Export(t);
		Edit(path, new Dictionary<string, object> { ["Structure Owner First Name"] = "" });

		RoundTripPreview preview = Preview(t, path);

		Assert.False(preview.OwnerDetailsLeftOut);
		RoundTripChange change = Assert.Single(preview.Rows.Single().Changes);
		Assert.Equal("Pat", change.OldValue);
		Assert.True(string.IsNullOrEmpty(change.NewValue));
		ExcelRoundTrip.Import(t.Store, preview, path);
		Assert.True(string.IsNullOrEmpty(t.Store.LoadAssessment(saved.Assessment.AssessmentID).Property.OwnerFirstName));
	}

	[Fact]
	public void FinalAssessments_AreSkippedAndCounted_AndNoRowMatchesByAnythingButItsId()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile first = SampleCases.RanchFlood(t.Store);
		AssessmentFile second = SampleCases.RanchFlood(t.Store);
		t.Store.SetStatus(first.Assessment.AssessmentID, AssessmentStatus.Final);
		string path = Export(t);
		int rows;
		using (XLWorkbook wb = new XLWorkbook(path))
		{
			rows = wb.Worksheet(1).LastRowUsed().RowNumber() - 1;
		}
		Assert.Equal(2, rows);
		// Edit both rows, then add a row with an ID that isn't in the database and a copy of the first row's ID.
		foreach (int r in new[] { 2, 3 })
		{
			Edit(path, new Dictionary<string, object> { ["Inspector Name"] = "Inspector C" }, r);
		}
		using (XLWorkbook wb = new XLWorkbook(path))
		{
			IXLWorksheet ws = wb.Worksheet(1);
			int idColumn = Enumerable.Range(1, 218).First(c => ws.Cell(1, c).GetString() == "AssessmentID");
			foreach (int c in Enumerable.Range(1, 218))
			{
				ws.Cell(4, c).Value = ws.Cell(2, c).Value;
				ws.Cell(5, c).Value = ws.Cell(3, c).Value;
			}
			ws.Cell(4, idColumn).SetValue(Guid.NewGuid().ToString());
			wb.Save();
		}

		RoundTripPreview preview = Preview(t, path);

		Assert.Equal(4, preview.Rows.Count);
		Assert.Equal(1, preview.Count(RoundTripStatus.Locked));
		Assert.Equal(1, preview.Count(RoundTripStatus.Changed));
		Assert.Equal(1, preview.Count(RoundTripStatus.NotFound));
		Assert.Equal(1, preview.Count(RoundTripStatus.Duplicate));
		RoundTripResult result = ExcelRoundTrip.Import(t.Store, preview, path);
		Assert.Equal(1, result.Changed);
		Assert.Equal("Inspector A", t.Store.LoadAssessment(first.Assessment.AssessmentID).Assessment.InspectorName);
		Assert.Equal("Inspector C", t.Store.LoadAssessment(second.Assessment.AssessmentID).Assessment.InspectorName);
	}

	[Fact]
	public void ValuesThatAreNotTheEditors_AreReportedAndLeftAsTheyWere()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile saved = SampleCases.RanchFlood(t.Store);
		string path = Export(t);
		Edit(path, new Dictionary<string, object>
		{
			["Year of Construction"] = "19x5",
			["Foundation (Only for Residential Structures)"] = "Not a foundation",
			["Date of Damage"] = "31/12/2026",
			["Base Cost"] = "1,5",
			["Sprinkler System (Only for Non-Residential Structures)"] = "Yes",
			["Duration of Flood"] = "2.5",
			["Inspector Name"] = "Inspector D",
		});

		RoundTripPreview preview = Preview(t, path);

		RoundTripRow row = Assert.Single(preview.Rows);
		Assert.Equal(6, row.Problems.Count);
		Assert.Contains(row.Problems, p => p.StartsWith("Duration of Flood:", StringComparison.Ordinal));
		Assert.Contains(row.Problems, p => p.StartsWith("Year of Construction:", StringComparison.Ordinal));
		Assert.Contains(row.Problems, p => p.StartsWith("Foundation", StringComparison.Ordinal) && p.Contains("isn't one of the choices"));
		Assert.Contains(row.Problems, p => p.StartsWith("Sprinkler System", StringComparison.Ordinal));
		Assert.Equal(new[] { "Assessment.InspectorName" }, row.Changes.Select(c => c.Key).ToArray());
		ExcelRoundTrip.Import(t.Store, preview, path);
		AssessmentFile after = t.Store.LoadAssessment(saved.Assessment.AssessmentID);
		Assert.Equal(1962, after.Property.YearOfConstruction);
		Assert.Equal(118.75m, after.Assessment.BaseCost);
		Assert.Equal(new DateTime(2026, 9, 14), after.Assessment.DateDamageOccurred);
	}

	[Fact]
	public void ADifferentSpreadsheet_IsNotRecognizedAsAnExport()
	{
		using TempDatabase t = new TempDatabase();
		string path = Path.Combine(t.Folder, "other.xlsx");
		using (XLWorkbook wb = new XLWorkbook())
		{
			IXLWorksheet ws = wb.Worksheets.Add("Sheet1");
			ws.Cell(1, 1).SetValue("Record ID");
			ws.Cell(1, 2).SetValue("Address");
			ws.Cell(2, 1).SetValue("A-1");
			wb.SaveAs(path);
		}
		Assert.Null(ExcelRoundTrip.ReadExport(path));
		Assert.NotNull(ExcelRoundTrip.ReadExport(Export(t)));
	}
}
