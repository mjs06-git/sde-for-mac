using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Sde.Core.Assessments;
using Sde.Core.Records;

namespace Sde.App.Services;

/// <summary>
/// Undo and redo for assessments: a snapshot of the whole assessment before each burst of edits (everything typed
/// between two autosaves counts as one step). Kept per assessment for as long as the app is open, so undo still works
/// after the editor reloads or after switching to another assessment and back. The editor's steps also hold the
/// structure's square-footage shapes (see <see cref="UndoStep"/>).
/// </summary>
public sealed class UndoService
{
	public const int MaxSteps = 50;

	private readonly Dictionary<Guid, (List<string> Undo, List<string> Redo)> _stacks = new();

	/// <summary>An assessment, or, with <paramref name="shapes"/>, an assessment and its structure's shapes.</summary>
	public static string Snapshot(AssessmentFile file, IEnumerable<ShapeRecord> shapes = null) => shapes == null
		? JsonConvert.SerializeObject(file)
		: JsonConvert.SerializeObject(new UndoStep { Assessment = file, Shapes = shapes.ToList() });

	/// <summary>The assessment of either kind of snapshot.</summary>
	public static AssessmentFile Read(string snapshot) => ReadStep(snapshot).Assessment;

	/// <summary>
	/// True when two lists of shapes hold the same values: 1450.0 and 1450.00 compare equal, and the ID a shape gets when
	/// saved doesn't count.
	/// </summary>
	public static bool SameShapes(IEnumerable<ShapeRecord> a, IEnumerable<ShapeRecord> b)
	{
		// Read as JSON numbers, so the values compare and not how many decimal places they were written with.
		static string Canonical(IEnumerable<ShapeRecord> shapes)
		{
			JArray copy = JArray.Parse(JsonConvert.SerializeObject(shapes?.ToList() ?? new List<ShapeRecord>()));
			foreach (JObject shape in copy.OfType<JObject>())
			{
				shape.Remove(nameof(ShapeRecord.ShapeID));
			}
			return copy.ToString(Formatting.None);
		}
		return Canonical(a) == Canonical(b);
	}

	/// <summary>Either kind of snapshot; <see cref="UndoStep.Shapes"/> is null for one taken without shapes.</summary>
	public static UndoStep ReadStep(string snapshot)
	{
		// The parsed copy only tells the kinds apart; each is read from the text itself, so amounts keep every digit.
		JObject json = JObject.Parse(snapshot);
		return json.ContainsKey(nameof(UndoStep.Shapes)) && !json.ContainsKey(nameof(AssessmentFile.Property))
			? JsonConvert.DeserializeObject<UndoStep>(snapshot)
			: new UndoStep { Assessment = JsonConvert.DeserializeObject<AssessmentFile>(snapshot) };
	}

	private (List<string> Undo, List<string> Redo) For(Guid id)
	{
		if (!_stacks.TryGetValue(id, out (List<string> Undo, List<string> Redo) s))
		{
			s = (new List<string>(), new List<string>());
			_stacks[id] = s;
		}
		return s;
	}

	/// <summary>Remembers how an assessment was before an edit; a new edit clears what could be redone.</summary>
	public void Push(Guid id, string before)
	{
		(List<string> undo, List<string> redo) = For(id);
		undo.Add(before);
		if (undo.Count > MaxSteps)
		{
			undo.RemoveAt(0);
		}
		redo.Clear();
	}

	public bool CanUndo(Guid id) => _stacks.TryGetValue(id, out (List<string> Undo, List<string> Redo) s) && s.Undo.Count > 0;

	public bool CanRedo(Guid id) => _stacks.TryGetValue(id, out (List<string> Undo, List<string> Redo) s) && s.Redo.Count > 0;

	/// <summary>The state to go back to; <paramref name="current"/> becomes redoable.</summary>
	public string Undo(Guid id, string current)
	{
		(List<string> undo, List<string> redo) = For(id);
		string back = undo[^1];
		undo.RemoveAt(undo.Count - 1);
		redo.Add(current);
		return back;
	}

	/// <summary>The state to go forward to; <paramref name="current"/> becomes undoable again.</summary>
	public string Redo(Guid id, string current)
	{
		(List<string> undo, List<string> redo) = For(id);
		string forward = redo[^1];
		redo.RemoveAt(redo.Count - 1);
		undo.Add(current);
		return forward;
	}

	/// <summary>
	/// Forgets one assessment's steps: after someone else's change was loaded, undoing would put their change back
	/// (every step is a snapshot of the whole assessment).
	/// </summary>
	public void Forget(Guid id) => _stacks.Remove(id);

	/// <summary>Forgets everything (another database was opened).</summary>
	public void Clear() => _stacks.Clear();
}

/// <summary>One undo step of the editor: the assessment and its structure's square-footage shapes as they were.</summary>
public sealed class UndoStep
{
	public AssessmentFile Assessment { get; set; }

	/// <summary>The shapes, or null when the step didn't record them (then undo leaves the shapes as they are).</summary>
	public List<ShapeRecord> Shapes { get; set; }
}
