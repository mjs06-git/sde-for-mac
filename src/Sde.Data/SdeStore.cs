using System.Data;
using Dapper;
using Microsoft.Data.Sqlite;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data.Infrastructure;

namespace Sde.Data;

/// <summary>One row of the structure list (the original's View/Search cards).</summary>
public sealed record StructureSummary(
	Guid PropertyID,
	Guid? AssessmentID,
	int? StructureTypeID,
	string Owner,
	string Address,
	string City,
	string NFIPCID,
	string NFIPCommunityName,
	DateTime? DateofInspection,
	string InspectorName,
	decimal? PercentDamage,
	string DamageMessage,
	DateTime? LastUpdate,
	string ExternalSource = null,
	string ExternalId = null,
	string StreetName = null,
	string ZipCode = null,
	string ParcelNumber = null,
	int? FIRMZone = null,
	string Status = null,
	bool CheckedOut = false);

/// <summary>Where the structure list stands: the newest save's sequence number, and a fingerprint of what the list shows that saves don't version.</summary>
public sealed record ListMark(long Seq, string Inputs);

/// <summary>The list rows of the structures saved since a <see cref="ListMark"/>, with the structures they belong to and the mark as of reading them.</summary>
public sealed record StructureDelta(ListMark Mark, IReadOnlySet<Guid> Properties, List<StructureSummary> Rows);

/// <summary>
/// Everything the app reads and writes. Replaces FEMA's 25 DAL services and the parts of the BLL that called them.
/// All SQL is parameterized; every multi-row save runs in one transaction.
/// </summary>
public sealed partial class SdeStore
{
	private readonly Lazy<ReferenceData> _reference;
	private readonly Lazy<AssessmentCalculator> _calculator;

	public SdeStore(SdeDatabase database)
	{
		Database = database;
		_reference = new Lazy<ReferenceData>(LoadReferenceData);
		_calculator = new Lazy<AssessmentCalculator>(() => new AssessmentCalculator(Reference));
	}

	public SdeDatabase Database { get; }

	public string AttachmentsFolder => Database.AttachmentsFolder;

	public ReferenceData Reference => _reference.Value;

	public AssessmentCalculator Calculator => _calculator.Value;

	private ReferenceData LoadReferenceData() => Database.Read(c => new ReferenceData(
		TableMap<LookupRecord>.Select(c).ToList(),
		TableMap<StateRecord>.Select(c, orderBy: "State").ToList(),
		TableMap<CountyRecord>.Select(c, orderBy: "County").ToList(),
		TableMap<StreetSuffixRecord>.Select(c).ToList(),
		TableMap<DepreciationValueRecord>.Select(c).ToList(),
		TableMap<CostAdjustmentResidenceTypeRecord>.Select(c).ToList(),
		TableMap<ValidationRuleRecord>.Select(c).ToList(),
		TableMap<LatLongValidationRecord>.Select(c).ToList(),
		TableMap<CustomFieldRecord>.Select(c, orderBy: "zOrder").ToList()));

	// ───────────────────────── Structures (properties) ─────────────────────────

	public PropertyRecord GetProperty(Guid id) => Database.Read(c => TableMap<PropertyRecord>.Get(c, new { PropertyID = id }));

	/// <summary>These structures (active or not) by ID, read together; IDs that don't exist are left out.</summary>
	public Dictionary<Guid, PropertyRecord> GetProperties(IEnumerable<Guid> ids) => Database.Read(c =>
	{
		Dictionary<Guid, PropertyRecord> found = new Dictionary<Guid, PropertyRecord>();
		foreach (Guid[] chunk in ids.Distinct().Chunk(500))
		{
			foreach (PropertyRecord p in TableMap<PropertyRecord>.Select(c, "PropertyID IN @chunk", new { chunk = IdText(chunk) }))
			{
				found[p.PropertyID] = p;
			}
		}
		return found;
	});

	/// <summary>The active structures' positions only (ID, latitude, longitude), for finding which have one.</summary>
	public List<PropertyRecord> GetPropertyPositions() => Database.Read(c =>
		c.Query<PropertyRecord>("SELECT PropertyID, Latitude, Longitude FROM Property WHERE Active = 1").Select(JetScaling.Apply).ToList());

	/// <summary>The positions (ID, latitude, longitude) of the requested active structures, by ID.</summary>
	public Dictionary<Guid, PropertyRecord> GetPropertyPositions(IEnumerable<Guid> propertyIds) => Database.Read(c =>
	{
		Dictionary<Guid, PropertyRecord> found = new Dictionary<Guid, PropertyRecord>();
		foreach (Guid[] chunk in propertyIds.Distinct().Chunk(500))
		{
			foreach (PropertyRecord p in c.Query<PropertyRecord>("SELECT PropertyID, Latitude, Longitude FROM Property WHERE Active = 1 AND PropertyID IN @chunk", new { chunk = IdText(chunk) }).Select(JetScaling.Apply))
			{
				found[p.PropertyID] = p;
			}
		}
		return found;
	});

	/// <summary>The active structures' positions for only the requested IDs.</summary>
	public HashSet<Guid> GetPropertyIdsWithCoordinates(IEnumerable<Guid> propertyIds) => Database.Read(c =>
	{
		HashSet<Guid> withCoords = new HashSet<Guid>();
		foreach (Guid[] chunk in propertyIds.Distinct().Chunk(500))
		{
			foreach (PropertyRecord p in c.Query<PropertyRecord>("SELECT PropertyID, Latitude, Longitude FROM Property WHERE Active = 1 AND PropertyID IN @chunk", new { chunk = IdText(chunk) }))
			{
				if (Sde.Core.Geo.GeoMath.IsPosition(p.Latitude, p.Longitude))
				{
					withCoords.Add(p.PropertyID);
				}
			}
		}
		return withCoords;
	});

	/// <summary>The active structures' address columns only, for duplicate-address checks without reading every column.</summary>
	public List<PropertyRecord> GetPropertyAddresses() => Database.Read(c =>
		c.Query<PropertyRecord>("SELECT PropertyID, StreetNumber, StreetName, StreetSuffixID, City, StateID, ZipCode, ParcelNumber FROM Property WHERE Active = 1").ToList());

	public List<PropertyRecord> GetProperties(bool activeOnly = true) =>
		Database.Read(c => TableMap<PropertyRecord>.Select(c, activeOnly ? "Active = 1" : null).ToList());

	/// <summary>
	/// Inserts or updates a property, writing edit history. New properties get an ID, Active = true and ImportDate = now.
	/// Structure fields aren't locked: a Final assessment keeps its own copy of what it was based on in its history.
	/// </summary>
	public PropertyRecord SaveProperty(PropertyRecord p, SaveContext context = null)
	{
		Database.InTransaction((c, tx) => SavePropertyTracked(c, tx, p, context ?? SaveContext.App));
		return p;
	}

	private static void SaveProperty(IDbConnection c, IDbTransaction tx, PropertyRecord p)
	{
		if (p.PropertyID == Guid.Empty)
		{
			p.PropertyID = Guid.NewGuid();
			p.Active = true;
			if (p.ImportDate == default)
			{
				p.ImportDate = DateTime.Now;
			}
		}
		p.LastUpdate = Now();
		TableMap<PropertyRecord>.Upsert(c, p, tx);
	}

	/// <summary>Saves many properties in one transaction (Enterprise Import, Lat/Long import), as one batch in edit history.</summary>
	public void SaveProperties(IEnumerable<PropertyRecord> properties, SaveContext context = null)
	{
		SaveContext ctx = context ?? SaveContext.Batch(SaveVia.Import);
		Database.InTransaction((c, tx) =>
		{
			foreach (PropertyRecord p in properties)
			{
				SavePropertyTracked(c, tx, p, ctx);
			}
		});
	}

	/// <summary>
	/// Permanently deletes a property, its assessments and all their rows and photo files.
	/// Port of PropertyService.DeleteStructureData (decomp/DAL/DAL.Services/PropertyService.cs:60-105).
	/// </summary>
	public void DeleteProperty(Guid propertyId)
	{
		List<string> files = new();
		Database.InTransaction((c, tx) =>
		{
			foreach (Guid aid in c.Query<Guid>("SELECT AssessmentID FROM Assessment WHERE PropertyID = @propertyId", new { propertyId }, tx).ToList())
			{
				files.AddRange(DeleteAssessmentRows(c, tx, aid));
				BumpVersion(c, tx, aid, VersionKind.Assessment);
			}
			BumpVersion(c, tx, propertyId, VersionKind.Property);
			TableMap<ShapeRecord>.Delete(c, "PropertyID = @propertyId", new { propertyId }, tx);
			TableMap<CustomFieldResultRecord>.Delete(c, "ObjectIdentifier = @propertyId", new { propertyId }, tx);
			TableMap<RecentAssessmentRecord>.Delete(c, "PropertyID = @propertyId", new { propertyId }, tx);
			TableMap<PropertyRecord>.Delete(c, "PropertyID = @propertyId", new { propertyId }, tx);
		});
		DeleteUnreferencedFiles(AttachmentsFolder, files);
	}

	// ───────────────────────── Assessments ─────────────────────────

	/// <summary>
	/// Creates a new assessment for a property, as AssessmentService.CreateNewInspection + InspectionService.AddInspection did:
	/// Active, inspection date and cost-data date = today, value basis = Computed ACV (390), repair basis = Computed Damages (393).
	/// With <paramref name="applyDefaults"/>, the "Enter Default Data" values are filled in (PropertyService.CreateNewInspection).
	/// The new assessment is calculated and saved.
	/// </summary>
	public AssessmentFile CreateAssessment(Guid propertyId, bool applyDefaults)
	{
		PropertyRecord p = GetProperty(propertyId) ?? throw new ArgumentException("No property " + propertyId);
		AssessmentFile file = NewDraft(p, applyDefaults);
		SaveAssessment(file);
		return file;
	}

	/// <summary>
	/// A new assessment that isn't saved yet: for a new structure (<paramref name="property"/> with PropertyID
	/// Guid.Empty) or an existing one. The editor saves it on the first edit, so opening "New structure" and closing it
	/// again leaves nothing behind. With <paramref name="applyDefaults"/>, the "Enter Default Data" values are filled in.
	/// </summary>
	public AssessmentFile NewDraft(PropertyRecord property, bool applyDefaults)
	{
		DefaultValuesRecord defaults = applyDefaults ? GetDefaults() : null;
		if (property.PropertyID == Guid.Empty)
		{
			property.Active = true;
			if (defaults != null)
			{
				DefaultValues.ApplyToProperty(defaults, property);
			}
		}
		AssessmentFile file = AssessmentFile.CreateNew(property, defaults);
		Calculator.Recalculate(file);
		return file;
	}

	/// <summary>Reads an existing structure and its version together for an assessment's first save.</summary>
	public (PropertyRecord Property, VersionStamp Stamp) LoadPropertyForDraft(Guid propertyId) => Database.Read(c =>
	{
		using IDbTransaction tx = c.BeginTransaction(deferred: true);
		PropertyRecord property = TableMap<PropertyRecord>.Get(c, new { PropertyID = propertyId }, tx);
		return property?.Active == true
			? (property, new VersionStamp(0, GetVersion(c, tx, propertyId), null, property.LastUpdate))
			: (null, null);
	});

	public AssessmentFile LoadAssessment(Guid assessmentId) => LoadAssessments(new[] { assessmentId }).FirstOrDefault();

	/// <summary>Loads only an assessment and its structure (no child rows), or null when it doesn't exist.</summary>
	public AssessmentFile LoadAssessmentHeader(Guid assessmentId) => Database.Read(c =>
	{
		AssessmentRecord a = TableMap<AssessmentRecord>.Get(c, new { AssessmentID = assessmentId });
		if (a == null)
		{
			return null;
		}
		return new AssessmentFile
		{
			Assessment = a,
			Property = TableMap<PropertyRecord>.Get(c, new { a.PropertyID }),
		};
	});

	/// <summary>Loads only the assessment and structure rows (no child rows) for several IDs, in the order given, over one connection.</summary>
	public List<AssessmentFile> LoadAssessmentHeaders(IEnumerable<Guid> assessmentIds) => Database.Read(c =>
	{
		using IDbTransaction tx = c.BeginTransaction(deferred: true);
		List<Guid> ids = assessmentIds.ToList();
		List<AssessmentFile> files = new List<AssessmentFile>(ids.Count);
		foreach (Guid[] chunk in ids.Chunk(500))
		{
			Dictionary<Guid, AssessmentRecord> assessments = TableMap<AssessmentRecord>.Select(c, "AssessmentID IN @ids", new { ids = IdText(chunk) }, tx).ToDictionary(a => a.AssessmentID);
			if (assessments.Count == 0)
			{
				continue;
			}
			Dictionary<Guid, PropertyRecord> properties = TableMap<PropertyRecord>.Select(c, "PropertyID IN @ids", new { ids = IdText(assessments.Values.Select(a => a.PropertyID)) }, tx)
				.ToDictionary(p => p.PropertyID);
			HashSet<Guid> propertyUsed = new HashSet<Guid>();
			foreach (Guid id in chunk)
			{
				if (!assessments.TryGetValue(id, out AssessmentRecord a))
				{
					continue;
				}
				PropertyRecord prop = properties.GetValueOrDefault(a.PropertyID);
				files.Add(new AssessmentFile
				{
					Assessment = a,
					Property = prop == null ? null : (propertyUsed.Add(a.PropertyID) ? prop : TableMap<PropertyRecord>.Clone(prop)),
				});
			}
		}
		return files;
	});

	/// <summary>True when the assessment and its structure both exist and are active (not in Recently deleted).</summary>
	public bool AssessmentExistsActive(Guid assessmentId) => Database.Read(c =>
		c.ExecuteScalar<int>("SELECT EXISTS(SELECT 1 FROM Assessment a JOIN Property p ON p.PropertyID = a.PropertyID WHERE a.AssessmentID = @id AND a.Active = 1 AND p.Active = 1)", new { id = assessmentId }) != 0);

	/// <summary>Which of the given assessment IDs are active on an active structure.</summary>
	public HashSet<Guid> FilterActiveAssessmentIds(IEnumerable<Guid> assessmentIds) => Database.Read(c =>
	{
		HashSet<Guid> active = new HashSet<Guid>();
		foreach (Guid[] chunk in assessmentIds.Distinct().Chunk(500))
		{
			foreach (Guid id in c.Query<Guid>("SELECT a.AssessmentID FROM Assessment a JOIN Property p ON p.PropertyID = a.PropertyID WHERE a.AssessmentID IN @chunk AND a.Active = 1 AND p.Active = 1", new { chunk = IdText(chunk) }))
			{
				active.Add(id);
			}
		}
		return active;
	});

	/// <summary>Active assessment IDs (on active structures) belonging to an event, newest first.</summary>
	public List<Guid> ActiveAssessmentIdsInEvent(Guid eventId) => Database.Read(c => c.Query<Guid>("""
		SELECT ea.AssessmentID
		FROM EventAssessment ea
		JOIN Assessment a ON a.AssessmentID = ea.AssessmentID AND a.Active = 1
		JOIN Property p ON p.PropertyID = a.PropertyID AND p.Active = 1
		WHERE ea.EventID = @eventId
		ORDER BY COALESCE(a.LastUpdate, p.LastUpdate) DESC
		""", new { eventId }).ToList());

	/// <summary>An assessment with the versions it was loaded at (in one read, so they belong together), or null.</summary>
	public (AssessmentFile File, VersionStamp Stamp) LoadAssessmentWithStamp(Guid assessmentId) => Database.Read(c =>
	{
		using IDbTransaction tx = c.BeginTransaction(deferred: true);
		AssessmentFile file = LoadAssessment(c, tx, assessmentId);
		return file == null ? (null, null) : (file, GetStamp(c, tx, assessmentId, file.Property.PropertyID));
	});

	internal static AssessmentFile LoadAssessment(IDbConnection c, IDbTransaction tx, Guid assessmentId)
	{
		AssessmentRecord a = TableMap<AssessmentRecord>.Get(c, new { AssessmentID = assessmentId }, tx);
		if (a == null)
		{
			return null;
		}
		object args = new { id = assessmentId };
		return new AssessmentFile
		{
			Assessment = a,
			Property = TableMap<PropertyRecord>.Get(c, new { a.PropertyID }, tx),
			CostAdjustments = TableMap<CostAdjustmentResultRecord>.Select(c, "AssessmentID = @id", args, tx).ToList(),
			AdditionalAdjustments = TableMap<AdditionalAdjustmentRecord>.Select(c, "AssessmentID = @id", args, tx, orderBy: "zOrder").ToList(),
			ElementPercentages = TableMap<ElementPercentageRecord>.Select(c, "AssessmentID = @id", args, tx).ToList(),
			Attachments = TableMap<AttachmentRecord>.Select(c, "AssessmentID = @id AND Active = 1", args, tx, orderBy: "AttachmentID").ToList(),
			CustomFields = TableMap<CustomFieldResultRecord>.Select(c, "ObjectIdentifier = @id", args, tx, orderBy: "zOrder").ToList(),
		};
	}

	/// <summary>Loads several assessments (skipping IDs that don't exist), in the order given, over one connection.</summary>
	public List<AssessmentFile> LoadAssessments(IEnumerable<Guid> assessmentIds) => Database.Read(c =>
	{
		// One snapshot: the per-table queries must not straddle another window's save.
		using IDbTransaction tx = c.BeginTransaction(deferred: true);
		return LoadAssessments(c, tx, assessmentIds.ToList());
	});

	/// <summary>All active assessments of active structures.</summary>
	public List<AssessmentFile> LoadAllAssessments() => Database.Read(c => LoadAssessments(c, null, c.Query<Guid>(
			"SELECT a.AssessmentID FROM Assessment a JOIN Property p ON p.PropertyID = a.PropertyID WHERE a.Active = 1 AND p.Active = 1 ORDER BY a.DateofInspection DESC")
		.ToList()));

	/// <summary>
	/// The same as <see cref="LoadAssessment(IDbConnection, IDbTransaction, Guid)"/> for each ID in turn (skipping IDs
	/// that don't exist), but one query per table for each 100 IDs instead of seven per assessment. Child rows come in
	/// the same order as the single load's; each file gets its own records, even two assessments of one structure.
	/// </summary>
	internal static List<AssessmentFile> LoadAssessments(IDbConnection c, IDbTransaction tx, IReadOnlyList<Guid> ids)
	{
		List<AssessmentFile> files = new List<AssessmentFile>(ids.Count);
		HashSet<Guid> seen = new HashSet<Guid>();
		// 100, not the usual 500: binding a list takes time that grows with its square, about a third of a load at 500.
		foreach (Guid[] chunk in ids.Chunk(100))
		{
			object args = new { ids = IdText(chunk) };
			Dictionary<Guid, AssessmentRecord> assessments = TableMap<AssessmentRecord>.Select(c, "AssessmentID IN @ids", args, tx).ToDictionary(a => a.AssessmentID);
			if (assessments.Count == 0)
			{
				continue;
			}
			ILookup<Guid, CostAdjustmentResultRecord> costs = TableMap<CostAdjustmentResultRecord>.Select(c, "AssessmentID IN @ids", args, tx, orderBy: "rowid").ToLookup(r => r.AssessmentID);
			ILookup<Guid, AdditionalAdjustmentRecord> additional = TableMap<AdditionalAdjustmentRecord>.Select(c, "AssessmentID IN @ids", args, tx, orderBy: "zOrder, rowid").ToLookup(r => r.AssessmentID);
			ILookup<Guid, ElementPercentageRecord> elements = TableMap<ElementPercentageRecord>.Select(c, "AssessmentID IN @ids", args, tx, orderBy: "rowid").ToLookup(r => r.AssessmentID);
			ILookup<Guid, AttachmentRecord> attachments = TableMap<AttachmentRecord>.Select(c, "AssessmentID IN @ids AND Active = 1", args, tx, orderBy: "AttachmentID").ToLookup(r => r.AssessmentID);
			ILookup<Guid, CustomFieldResultRecord> custom = TableMap<CustomFieldResultRecord>.Select(c, "ObjectIdentifier IN @ids", args, tx, orderBy: "zOrder, CustomFieldID").ToLookup(r => r.ObjectIdentifier);
			Dictionary<Guid, PropertyRecord> properties = TableMap<PropertyRecord>.Select(c, "PropertyID IN @ids", new { ids = IdText(assessments.Values.Select(a => a.PropertyID)) }, tx)
				.ToDictionary(p => p.PropertyID);
			HashSet<Guid> propertyUsed = new HashSet<Guid>();
			foreach (Guid id in chunk)
			{
				if (!seen.Add(id))
				{
					files.Add(LoadAssessment(c, tx, id));   // asked for twice: a copy of its own
					continue;
				}
				if (!assessments.TryGetValue(id, out AssessmentRecord a))
				{
					continue;
				}
				PropertyRecord prop = properties.GetValueOrDefault(a.PropertyID);
				files.Add(new AssessmentFile
				{
					Assessment = a,
					// A second assessment of the same structure gets its own copy, as when loaded alone.
					Property = prop == null ? null : (propertyUsed.Add(a.PropertyID) ? prop : TableMap<PropertyRecord>.Clone(prop)),
					CostAdjustments = costs[id].ToList(),
					AdditionalAdjustments = additional[id].ToList(),
					ElementPercentages = elements[id].ToList(),
					Attachments = attachments[id].ToList(),
					CustomFields = custom[id].ToList(),
				});
			}
		}
		files.RemoveAll(f => f == null);
		return files;
	}

	public List<AssessmentRecord> GetAssessmentsForProperty(Guid propertyId) =>
		Database.Read(c => TableMap<AssessmentRecord>.Select(c, "PropertyID = @propertyId AND Active = 1", new { propertyId }, orderBy: "DateofInspection DESC").ToList());

	/// <summary>
	/// Recalculates and saves an assessment and its property in one transaction. Child rows are replaced
	/// (the original deleted and re-inserted them per tab). Also updates the recent-assessments list, writes edit
	/// history and refuses to change a locked assessment (see <see cref="SaveTracked"/>). Nothing is written when
	/// nothing changed. With <paramref name="shapes"/>, the structure's square-footage shapes are replaced in the same
	/// transaction. Returns the versions after the save, which a writer that keeps the assessment open expects next time.
	/// </summary>
	public VersionStamp SaveAssessment(AssessmentFile file, SaveContext context = null, IReadOnlyList<ShapeRecord> shapes = null)
	{
		Calculator.Recalculate(file);
		return Database.InTransaction((c, tx) => SaveTracked(c, tx, file, context ?? SaveContext.App, shapes));
	}

	/// <summary>
	/// Loads one assessment, changes it and saves it, all in one transaction, so nothing another program saves can
	/// slip in between (the phone form, the AI assistant server, the map's spatial join). The change runs before the
	/// assessment is recalculated; locks, history and versions are as for any save. Returns the saved assessment.
	/// </summary>
	public AssessmentFile Apply(Guid assessmentId, Action<AssessmentFile> change, SaveContext context = null)
	{
		AssessmentCalculator calc = Calculator;
		return Database.InTransaction((c, tx) =>
		{
			AssessmentFile file = LoadAssessment(c, tx, assessmentId) ?? throw new ArgumentException("That assessment no longer exists.");
			// Recheck inside the write transaction. A second pairing may have saved the same photo
			// during conversion. A failed save rolls back the receipt along with the attachment.
			if (context?.PhonePhotoUploadId is { Length: > 0 } uploadId && c.Execute("""
				INSERT INTO PhonePhotoReceipt (AssessmentID, UploadID) VALUES (@assessmentId, @uploadId)
				ON CONFLICT (AssessmentID, UploadID) DO NOTHING
				""", new { assessmentId, uploadId }, tx) == 0)
			{
				return file;
			}
			change(file);
			calc.Recalculate(file);
			SaveTracked(c, tx, file, context ?? SaveContext.App);
			return file;
		});
	}

	/// <summary>
	/// Writes an assessment's rows: the structure row only when it changed, then the assessment and its child rows.
	/// <paramref name="stored"/> is the copy in the database (null for a new assessment).
	/// </summary>
	private static void SaveAssessment(IDbConnection c, IDbTransaction tx, AssessmentFile file, bool writeProperty, AssessmentFile stored)
	{
		AssessmentRecord a = file.Assessment;
		if (writeProperty || file.Property.PropertyID == Guid.Empty)
		{
			SaveProperty(c, tx, file.Property);
		}
		a.PropertyID = file.Property.PropertyID;
		a.LastUpdate = Now();
		TableMap<AssessmentRecord>.Upsert(c, a, tx);
		file.CostAdjustments.ForEach(r => r.AssessmentID = a.AssessmentID);
		file.AdditionalAdjustments.ForEach(r => r.AssessmentID = a.AssessmentID);
		file.ElementPercentages.ForEach(r => r.AssessmentID = a.AssessmentID);
		ReplaceRows(c, tx, a.AssessmentID, stored?.CostAdjustments, file.CostAdjustments);
		ReplaceRows(c, tx, a.AssessmentID, stored?.AdditionalAdjustments, file.AdditionalAdjustments);
		ReplaceRows(c, tx, a.AssessmentID, stored?.ElementPercentages, file.ElementPercentages);
		TableMap<CustomFieldResultRecord>.Delete(c, "ObjectIdentifier = @id", new { id = a.AssessmentID }, tx);
		foreach (CustomFieldResultRecord r in file.CustomFields)
		{
			r.ObjectIdentifier = a.AssessmentID;
			r.ResultType = "assessment";
			TableMap<CustomFieldResultRecord>.Insert(c, r, tx);
		}
		RenumberPhotosInOrder(c, tx, file);
		foreach (AttachmentRecord r in file.Attachments)
		{
			r.AssessmentID = a.AssessmentID;
			TableMap<AttachmentRecord>.Upsert(c, r, tx);
		}
		// Attachments no longer in the file are removed from the table (the caller deletes the photo files). Photos the
		// editor removed stay in the file with Active = 0 (Recently deleted); inactive rows are never removed here.
		List<int> keep = file.Attachments.Select(x => x.AttachmentID).ToList();
		TableMap<AttachmentRecord>.Delete(c, "AssessmentID = @id AND Active = 1" + (keep.Count > 0 ? " AND AttachmentID NOT IN @keep" : ""), new { id = a.AssessmentID, keep }, tx);
		RememberRecent(c, tx, file);
	}

	/// <summary>
	/// Replaces an assessment's rows in one child table, or leaves them alone when every column of every row is already
	/// stored, in this order: most edits change none of them, and writing all 25 again was nearly half the time of a save.
	/// </summary>
	private static void ReplaceRows<T>(IDbConnection c, IDbTransaction tx, Guid assessmentId, List<T> stored, List<T> rows)
		where T : class, new()
	{
		// Exact, unlike SameRows: an empty text and no text are different values here, because the rows would be.
		if (stored?.Count == rows.Count && stored.Zip(rows, (a, b) => (a, b: JetScaling.Apply(b)))
			.All(r => TableMap<T>.Columns.All(p => Equals(p.GetValue(r.a), p.GetValue(r.b)))))
		{
			return;
		}
		TableMap<T>.Delete(c, "AssessmentID = @assessmentId", new { assessmentId }, tx);
		foreach (T r in rows)
		{
			TableMap<T>.Insert(c, r, tx);
		}
	}

	/// <summary>Permanently deletes one assessment, its rows and its photo files.</summary>
	public void DeleteAssessment(Guid assessmentId)
	{
		List<string> files = Database.InTransaction((c, tx) =>
		{
			List<string> removed = DeleteAssessmentRows(c, tx, assessmentId);
			BumpVersion(c, tx, assessmentId, VersionKind.Assessment);
			return removed;
		});
		DeleteUnreferencedFiles(AttachmentsFolder, files);
	}

	private static List<string> DeleteAssessmentRows(IDbConnection c, IDbTransaction tx, Guid id)
	{
		object args = new { id };
		List<string> files = c.Query<string>("SELECT FileName FROM Attachment WHERE AssessmentID = @id", args, tx).Where(f => !string.IsNullOrEmpty(f)).ToList();
		TableMap<AttachmentRecord>.Delete(c, "AssessmentID = @id", args, tx);
		TableMap<DeletedItemRecord>.Delete(c, "AssessmentID = @id AND Kind = 'Photo'", args, tx);
		TableMap<CostAdjustmentResultRecord>.Delete(c, "AssessmentID = @id", args, tx);
		TableMap<AdditionalAdjustmentRecord>.Delete(c, "AssessmentID = @id", args, tx);
		TableMap<ElementPercentageRecord>.Delete(c, "AssessmentID = @id", args, tx);
		TableMap<CustomFieldResultRecord>.Delete(c, "ObjectIdentifier = @id", args, tx);
		TableMap<RecentAssessmentRecord>.Delete(c, "AssessmentID = @id", args, tx);
		DeleteLinks(c, tx, id);   // also ON DELETE CASCADE, so versions that don't know the table can still delete
		TableMap<AssessmentRecord>.Delete(c, "AssessmentID = @id", args, tx);
		return files;
	}

	private void DeleteUnreferencedFiles(string folder, IEnumerable<string> fileNames)
	{
		string[] names = fileNames.Select(Path.GetFileName).Where(f => !string.IsNullOrEmpty(f)).Distinct(StringComparer.Ordinal).ToArray();
		if (names.Length == 0)
		{
			return;
		}
		// The owning rows have committed their deletes. Ignore locally orphaned photo details and markup.
		HashSet<string> inUse = SharedFileReferences.Read(Database);
		if (inUse == null)
		{
			return;
		}
		foreach (string f in names.Where(f => !inUse.Contains(f)))
		{
			string path = Path.Combine(folder, f);
			if (File.Exists(path))
			{
				File.Delete(path);
			}
		}
	}

	// ───────────────────────── Listing and search ─────────────────────────

	/// <summary>
	/// One row per active assessment, plus one per active property with no assessment
	/// (the original's View/Search, decomp/BLL/BLL.Service/SearchViewService.cs). The external source and ID are the
	/// record the assessment was imported from, otherwise the record the structure was last imported from.
	/// </summary>
	public List<StructureSummary> ListStructures() => Database.Read(c => ReadStructures(c, "", null));

	private const string StructureSelect = """
		SELECT p.PropertyID, a.AssessmentID, p.StructureTypeID,
		       TRIM(COALESCE(p.OwnerFirstName, '') || ' ' || COALESCE(p.OwnerLastName, '')) AS Owner,
		       TRIM(COALESCE(p.StreetNumber, '') || ' ' || COALESCE(p.StreetName, '') || ' ' || COALESCE(s.LookupFieldName, '')) AS Address,
		       p.City, p.NFIPCID, p.NFIPCommunityName, a.DateofInspection, a.InspectorName,
		       a.PercentDamage, a.DamageMessage, COALESCE(a.LastUpdate, p.LastUpdate) AS LastUpdate,
		       COALESCE(x.Source, l.Source) AS ExternalSource,
		       COALESCE(x.RecordId, l.RecordId) AS ExternalId,
		       p.StreetName, p.ZipCode, p.ParcelNumber, p.FIRMZone, st.Status,
		       EXISTS (SELECT 1 FROM CheckOut co WHERE co.AssessmentID = a.AssessmentID) AS CheckedOut
		FROM Property p
		LEFT JOIN Assessment a ON a.PropertyID = p.PropertyID AND a.Active = 1
		LEFT JOIN Lookup s ON s.LookupID = p.StreetSuffixID
		LEFT JOIN ExternalLink x ON x.AssessmentID = a.AssessmentID
		LEFT JOIN StructureLink l ON x.AssessmentID IS NULL AND l.rowid = (SELECT l2.rowid FROM StructureLink l2 WHERE l2.PropertyID = p.PropertyID ORDER BY l2.ImportedOn DESC LIMIT 1)
		LEFT JOIN AssessmentStatus st ON st.AssessmentID = a.AssessmentID
		WHERE p.Active = 1
		""";

	/// <summary>The list's rows (<see cref="StructureSelect"/>), newest first, narrowed by <paramref name="and"/> (empty, or "AND ...").</summary>
	private static List<StructureSummary> ReadStructures(IDbConnection c, string and, object args) =>
		c.Query<SummaryRow>($"{StructureSelect} {and} ORDER BY COALESCE(a.LastUpdate, p.LastUpdate) DESC", args).Select(r => new StructureSummary(
			r.PropertyID, r.AssessmentID, r.StructureTypeID, r.Owner, r.Address, r.City, r.NFIPCID, r.NFIPCommunityName,
			r.DateofInspection, r.InspectorName, r.PercentDamage is decimal pd ? JetScaling.WithScale(pd, 1) : null,
			r.DamageMessage, r.LastUpdate, r.ExternalSource, r.ExternalId, r.StreetName, r.ZipCode, r.ParcelNumber, r.FIRMZone, r.Status, r.CheckedOut)).ToList();

	/// <summary>
	/// Where the list stands: the newest <c>RowVersion.Seq</c> and a fingerprint of what the list shows but saves don't
	/// version (check-outs, import links, tags). Read just before <see cref="ListStructures"/>, so a save that lands
	/// in between is read again next time.
	/// </summary>
	public ListMark GetListMark() => Database.Read(ReadListMark);

	private static readonly string[] ListInputQueries =
	{
		// A check-out or take-back doesn't version the assessment, so the check-outs themselves are listed.
		"SELECT COUNT(*) || ',' || COALESCE(group_concat(AssessmentID), '') FROM (SELECT AssessmentID FROM CheckOut ORDER BY AssessmentID)",
		// An import writes a link with the time of the import, even when the structure itself didn't change.
		"SELECT COUNT(*) || ',' || COALESCE(MAX(ImportedOn), '') || ',' || TOTAL(length(Source) + length(RecordId)) FROM ExternalLink",
		"SELECT COUNT(*) || ',' || COALESCE(MAX(ImportedOn), '') || ',' || TOTAL(length(Source) + length(RecordId)) FROM StructureLink",
		"SELECT COUNT(*) || ',' || TOTAL(TagID * 31 + length(Name) + length(Colour) + COALESCE(SortOrder, 0)) FROM Tag",
		"SELECT COUNT(*) || ',' || TOTAL(TagID + unicode(PropertyID) + 3 * unicode(substr(PropertyID, 2, 1)) + 7 * unicode(substr(PropertyID, 36, 1)) + 11 * unicode(substr(PropertyID, 20, 1))) FROM PropertyTag",
	};

	private static ListMark ReadListMark(IDbConnection c) => new ListMark(
		c.ExecuteScalar<long?>("SELECT MAX(Seq) FROM RowVersion") ?? 0,
		string.Join("|", ListInputQueries.Select(sql => c.ExecuteScalar<string>(sql))));

	/// <summary>
	/// The list rows of the structures saved since <paramref name="seq"/> (a <see cref="ListMark"/>'s Seq): every row
	/// of those structures as <see cref="ListStructures"/> gives it, and which structures they are, so the caller can
	/// replace its rows for them and drop the ones that are gone. Null when it can't be told what changed (a saved
	/// assessment that no longer exists) or when more than <paramref name="limit"/> saves came in; read the whole
	/// list then.
	/// </summary>
	public StructureDelta ListStructuresChangedSince(long seq, int limit) => Database.Read(c =>
	{
		ListMark mark = ReadListMark(c);
		List<RowVersionRecord> saved = c.Query<RowVersionRecord>("SELECT ObjectID, Kind FROM RowVersion WHERE Seq > @seq", new { seq }).ToList();
		if (saved.Count > limit)
		{
			return null;
		}
		HashSet<Guid> properties = saved.Where(v => v.Value == VersionKind.Property).Select(v => v.ObjectID).ToHashSet();
		List<Guid> assessments = saved.Where(v => v.Value == VersionKind.Assessment).Select(v => v.ObjectID).ToList();
		if (assessments.Count > 0)
		{
			Dictionary<Guid, Guid> owners = c.Query<(Guid AssessmentID, Guid PropertyID)>("SELECT AssessmentID, PropertyID FROM Assessment WHERE AssessmentID IN @ids", new { ids = IdText(assessments) })
				.ToDictionary(a => a.AssessmentID, a => a.PropertyID);
			// A saved assessment that is gone (deleted for good) leaves no way to find its structure.
			if (assessments.Any(a => !owners.ContainsKey(a)))
			{
				return null;
			}
			properties.UnionWith(owners.Values);
		}
		List<StructureSummary> rows = new List<StructureSummary>();
		if (properties.Count > 0)
		{
			rows = ReadStructures(c, "AND p.PropertyID IN @ids", new { ids = IdText(properties) });
		}
		return new StructureDelta(mark, properties, rows);
	});

	private sealed class SummaryRow
	{
		public Guid PropertyID { get; set; }
		public Guid? AssessmentID { get; set; }
		public int? StructureTypeID { get; set; }
		public string Owner { get; set; }
		public string Address { get; set; }
		public string City { get; set; }
		public string NFIPCID { get; set; }
		public string NFIPCommunityName { get; set; }
		public DateTime? DateofInspection { get; set; }
		public string InspectorName { get; set; }
		public decimal? PercentDamage { get; set; }
		public string DamageMessage { get; set; }
		public DateTime? LastUpdate { get; set; }
		public string ExternalSource { get; set; }
		public string ExternalId { get; set; }
		public string StreetName { get; set; }
		public string ZipCode { get; set; }
		public string ParcelNumber { get; set; }
		public int? FIRMZone { get; set; }
		public string Status { get; set; }
		public bool CheckedOut { get; set; }
	}

	public List<RecentAssessmentRecord> RecentAssessments(int count = 5) =>
		Database.Read(c => c.Query<RecentAssessmentRecord>(
			"SELECT AssessmentID, PropertyID, StreetAddress, StructureType, LastUpdate FROM LastFiveAssesments ORDER BY LastUpdate DESC LIMIT @count",
			new { count }).Select(JetScaling.Apply).ToList());

	private static void RememberRecent(IDbConnection c, IDbTransaction tx, AssessmentFile f)
	{
		PropertyRecord p = f.Property;
		RecentAssessmentRecord r = new RecentAssessmentRecord
		{
			AssessmentID = f.Assessment.AssessmentID,
			PropertyID = p.PropertyID,
			StreetAddress = $"{p.StreetNumber} {p.StreetName}".Trim(),
			StructureType = p.StructureTypeID == 1 ? "Residential" : "Non-Residential",
			LastUpdate = Now(),
		};
		TableMap<RecentAssessmentRecord>.Upsert(c, r, tx);
	}

	// ───────────────────────── Square footage shapes ─────────────────────────

	public List<ShapeRecord> GetShapes(Guid propertyId) =>
		Database.Read(c => TableMap<ShapeRecord>.Select(c, "PropertyID = @propertyId", new { propertyId }, orderBy: "ShapeID").ToList());

	/// <summary>Shapes for several structures together, grouped by PropertyID in ShapeID order.</summary>
	public Dictionary<Guid, List<ShapeRecord>> GetShapes(IEnumerable<Guid> propertyIds) => Database.Read(c =>
	{
		Dictionary<Guid, List<ShapeRecord>> found = new Dictionary<Guid, List<ShapeRecord>>();
		foreach (Guid[] chunk in propertyIds.Distinct().Chunk(500))
		{
			foreach (ShapeRecord s in TableMap<ShapeRecord>.Select(c, "PropertyID IN @chunk", new { chunk = IdText(chunk) }, orderBy: "ShapeID"))
			{
				if (!found.TryGetValue(s.PropertyID, out List<ShapeRecord> list))
				{
					list = new List<ShapeRecord>();
					found[s.PropertyID] = list;
				}
				list.Add(s);
			}
		}
		return found;
	});

	/// <summary>Replaces shapes for many structures in one transaction (Enterprise Import).</summary>
	public void SaveShapesBatch(IEnumerable<(Guid PropertyID, IReadOnlyList<ShapeRecord> Shapes)> items)
	{
		List<(Guid PropertyID, IReadOnlyList<ShapeRecord> Shapes)> list = items.ToList();
		if (list.Count == 0)
		{
			return;
		}
		Database.InTransaction((c, tx) =>
		{
			foreach ((Guid propertyId, IReadOnlyList<ShapeRecord> shapes) in list)
			{
				decimal total = shapes.Sum(s => s.TotalSqFt ?? 0m);
				decimal? stored = c.ExecuteScalar<decimal?>("SELECT SquareFootage FROM Property WHERE PropertyID = @propertyId", new { propertyId }, tx);
				if (SameShapes(c, tx, propertyId, shapes) && stored == total)
				{
					continue;
				}
				ReplaceShapes(c, tx, propertyId, shapes);
				c.Execute("UPDATE Property SET SquareFootage = @total, LastUpdate = @now WHERE PropertyID = @propertyId", new { total, now = Now(), propertyId }, tx);
				BumpVersion(c, tx, propertyId, VersionKind.Property);
			}
		});
	}

	/// <summary>
	/// Replaces a property's shapes and sets its SquareFootage to their total (ShapeViewService.UpdateTotalSquareFootage).
	/// Nothing is written when the shapes and total are already the same.
	/// </summary>
	public decimal SaveShapes(Guid propertyId, IEnumerable<ShapeRecord> shapes)
	{
		List<ShapeRecord> list = shapes.ToList();
		decimal total = list.Sum(s => s.TotalSqFt ?? 0m);
		Database.InTransaction((c, tx) =>
		{
			decimal? stored = c.ExecuteScalar<decimal?>("SELECT SquareFootage FROM Property WHERE PropertyID = @propertyId", new { propertyId }, tx);
			if (SameShapes(c, tx, propertyId, list) && stored == total)
			{
				return;
			}
			ReplaceShapes(c, tx, propertyId, list);
			c.Execute("UPDATE Property SET SquareFootage = @total, LastUpdate = @now WHERE PropertyID = @propertyId", new { total, now = Now(), propertyId }, tx);
			BumpVersion(c, tx, propertyId, VersionKind.Property);
		});
		return total;
	}

	/// <summary>True when a structure's stored shapes are these (their IDs aside).</summary>
	private static bool SameShapes(IDbConnection c, IDbTransaction tx, Guid propertyId, IReadOnlyList<ShapeRecord> shapes)
	{
		List<ShapeRecord> stored = TableMap<ShapeRecord>.Select(c, "PropertyID = @propertyId", new { propertyId }, tx, orderBy: "ShapeID").ToList();
		return SameRows(stored, shapes, nameof(ShapeRecord.ShapeID), nameof(ShapeRecord.PropertyID));
	}

	private static void ReplaceShapes(IDbConnection c, IDbTransaction tx, Guid propertyId, IEnumerable<ShapeRecord> shapes)
	{
		TableMap<ShapeRecord>.Delete(c, "PropertyID = @propertyId", new { propertyId }, tx);
		foreach (ShapeRecord s in shapes)
		{
			s.ShapeID = null;
			s.PropertyID = propertyId;
			TableMap<ShapeRecord>.Insert(c, s, tx);
		}
	}

	// ───────────────────────── Photos ─────────────────────────

	/// <summary>Copies a photo into the attachments folder under a new GUID name (as ucFilePhoto did) and returns the record (not yet saved).</summary>
	public AttachmentRecord ImportPhoto(Guid assessmentId, string sourceFile, string description = null)
	{
		Directory.CreateDirectory(AttachmentsFolder);
		string name = Guid.NewGuid() + Path.GetExtension(sourceFile).ToLowerInvariant();
		File.Copy(sourceFile, Path.Combine(AttachmentsFolder, name));
		return new AttachmentRecord { AssessmentID = assessmentId, FileName = name, Description = description, Active = true, AttachmentType = "Photo" };
	}

	public string PhotoPath(AttachmentRecord a) => Path.Combine(AttachmentsFolder, Path.GetFileName(a.FileName ?? ""));

	// ───────────────────────── Settings ─────────────────────────

	public DefaultValuesRecord GetDefaults() => Database.Read(c => TableMap<DefaultValuesRecord>.Select(c, orderBy: "DefaultValueID").FirstOrDefault());

	public void SaveDefaults(DefaultValuesRecord d) =>
		Database.InTransaction((c, tx) =>
		{
			TableMap<DefaultValuesRecord>.Delete(c, "DefaultValueID <> @id", new { id = d.DefaultValueID }, tx);
			TableMap<DefaultValuesRecord>.Upsert(c, d, tx);
		});

	public UserPreferencesRecord GetPreferences() =>
		Database.Read(c => TableMap<UserPreferencesRecord>.Select(c, orderBy: "UserDefaultID").FirstOrDefault()) ?? new UserPreferencesRecord { UserDefaultID = 1 };

	public void SavePreferences(UserPreferencesRecord p) => Database.InTransaction((c, tx) => TableMap<UserPreferencesRecord>.Upsert(c, p, tx));

	public void RenameCustomField(Guid customFieldId, string name)
	{
		Database.InTransaction((c, tx) => c.Execute("UPDATE CustomField SET CustomField = @name, DateOfLastMod = @now WHERE CustomFieldID = @customFieldId",
			new { name, now = Now(), customFieldId }, tx));
		if (_reference.IsValueCreated)
		{
			CustomFieldRecord f = Reference.CustomFields.FirstOrDefault(x => x.CustomFieldID == customFieldId);
			if (f != null)
			{
				f.CustomField = name;
			}
		}
	}

	public List<CustomFieldResultRecord> GetCustomFieldResults(Guid objectId) =>
		Database.Read(c => TableMap<CustomFieldResultRecord>.Select(c, "ObjectIdentifier = @objectId", new { objectId }, orderBy: "zOrder").ToList());

	public void SaveCustomFieldResults(Guid objectId, string resultType, IEnumerable<CustomFieldResultRecord> results) =>
		Database.InTransaction((c, tx) =>
		{
			TableMap<CustomFieldResultRecord>.Delete(c, "ObjectIdentifier = @objectId", new { objectId }, tx);
			foreach (CustomFieldResultRecord r in results)
			{
				r.ObjectIdentifier = objectId;
				r.ResultType = resultType;
				TableMap<CustomFieldResultRecord>.Insert(c, r, tx);
			}
			BumpVersion(c, tx, objectId, string.Equals(resultType, "property", StringComparison.OrdinalIgnoreCase) ? VersionKind.Property : VersionKind.Assessment);
		});

	public List<NoteRecord> GetNotes() => Database.Read(c => TableMap<NoteRecord>.Select(c, "Active = 1", orderBy: "NoteName").ToList());

	public void SaveNote(NoteRecord n)
	{
		if (n.NoteID == Guid.Empty)
		{
			n.NoteID = Guid.NewGuid();
			n.Active = true;
		}
		Database.InTransaction((c, tx) => TableMap<NoteRecord>.Upsert(c, n, tx));
	}

	public void DeleteNote(Guid noteId) => Database.InTransaction((c, tx) => TableMap<NoteRecord>.Delete(c, "NoteID = @noteId", new { noteId }, tx));

	/// <summary>Saved Enterprise Import column mappings (EnterpriseImportSettings table).</summary>
	public List<EnterpriseImportSettingsRecord> GetEnterpriseMappings() =>
		Database.Read(c => TableMap<EnterpriseImportSettingsRecord>.Select(c, orderBy: "EIS_ID").ToList());

	/// <summary>Inserts (EIS_ID 0) or updates a saved mapping; EIS_ID is filled in on insert.</summary>
	public void SaveEnterpriseMapping(EnterpriseImportSettingsRecord mapping) =>
		Database.InTransaction((c, tx) => TableMap<EnterpriseImportSettingsRecord>.Upsert(c, mapping, tx));

	public void DeleteEnterpriseMapping(int id) =>
		Database.InTransaction((c, tx) => TableMap<EnterpriseImportSettingsRecord>.Delete(c, "EIS_ID = @id", new { id }, tx));

	public (int Properties, int Assessments) Counts() => Database.Read(c => (
		c.ExecuteScalar<int>("SELECT COUNT(*) FROM Property WHERE Active = 1"),
		c.ExecuteScalar<int>("SELECT COUNT(*) FROM Assessment a JOIN Property p ON p.PropertyID = a.PropertyID WHERE a.Active = 1 AND p.Active = 1")));

	/// <summary>Local time without fractional seconds (Jet DateTime precision).</summary>
	internal static DateTime Now()
	{
		DateTime n = DateTime.Now;
		return new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, n.Second, DateTimeKind.Unspecified);
	}
}
