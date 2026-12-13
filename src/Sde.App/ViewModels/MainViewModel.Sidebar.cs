using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using Sde.App.Services;
using Sde.App.ViewModels.Shell;
using Sde.Core;
using Sde.Data;

namespace Sde.App.ViewModels;

/// <summary>
/// The sidebar's Pinned and Saved Views sections (their order), which sections are folded shut, which pages are hidden,
/// and the structures opened recently (the ⌘K palette's Recent group).
/// </summary>
public sealed partial class MainViewModel
{
	/// <summary>The per-database setting (MacSetting) that holds the pinned structures' property ids, in the order they were pinned.</summary>
	public const string PinnedSettingKey = "Pinned.Structures";

	/// <summary>The per-database setting that holds the saved views' order in the sidebar (their names); views not in it follow, by name.</summary>
	public const string SavedViewOrderKey = "SavedViews.Order";

	private IReadOnlyList<NavItemViewModel> _workflowPages;
	private IReadOnlyList<NavItemViewModel> _dataPages;
	private (SourceSectionViewModel Section, IReadOnlyList<NavItemViewModel> Pages)[] _pageSections;
	private List<Guid> _pinned = new();
	private readonly ObservableCollection<object> _pinnedRows = new();
	private readonly ObservableCollection<object> _savedViewRows = new();

	/// <summary>The pinned structures' property ids, in the order they were pinned (including any now deleted).</summary>
	public IReadOnlyList<Guid> PinnedIds => _pinned;

	/// <summary>Whether a structure is pinned to the sidebar.</summary>
	public bool IsPinned(Guid propertyId) => _pinned.Contains(propertyId);

	/// <summary>Pins a structure to the sidebar (at the end of Pinned) or unpins it, and remembers that in the database.</summary>
	public void SetPinned(Guid propertyId, bool pinned)
	{
		if (propertyId == Guid.Empty || pinned == IsPinned(propertyId))
		{
			return;
		}
		if (pinned)
		{
			_pinned.Add(propertyId);
		}
		else
		{
			_pinned.Remove(propertyId);
		}
		try
		{
			_app.Store.SetSetting(PinnedSettingKey, _pinned.Count == 0 ? null : _pinned);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppLog.Write("Couldn't remember the pinned structures", ex);
		}
		RebuildPinnedRows();
		Structures.PinsChanged();
		Editor?.PinsChanged();
	}

	/// <summary>Reads the open database's pins.</summary>
	private void LoadPins()
	{
		try
		{
			_pinned = _app.Store.GetSetting<List<Guid>>(PinnedSettingKey) ?? new List<Guid>();
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppLog.Write("Couldn't read the pinned structures", ex);
			_pinned = new List<Guid>();
		}
	}

	/// <summary>
	/// The Pinned rows, from the list the structure list last read: each pinned structure still in the database, with
	/// its latest assessment's result. A deleted structure has no row (it comes back if it is restored).
	/// </summary>
	private void RebuildPinnedRows()
	{
		Dictionary<Guid, StructureSummary> latest = new();
		foreach (StructureSummary s in Structures.Everything)
		{
			// The list is newest first, so the first row for a structure is its latest assessment.
			latest.TryAdd(s.PropertyID, s);
		}
		ReferenceData reference = null;
		_pinnedRows.Clear();
		foreach (Guid id in _pinned)
		{
			if (latest.TryGetValue(id, out StructureSummary s))
			{
				reference ??= _app.Store.Reference;
				_pinnedRows.Add(new PinnedRowViewModel(new StructureRowViewModel(s, reference), row => OpenStructure(row.Row.Summary), row => SetPinned(row.PropertyId, false), MovePinnedBy));
			}
		}
	}

	/// <summary>The Saved Views rows, one for each of the structure list's saved views.</summary>
	private void RebuildSavedViewRows()
	{
		_savedViewRows.Clear();
		List<string> order = SavedViewOrder();
		foreach (string name in Structures.SavedViews.OrderBy(n => order.FindIndex(o => string.Equals(o, n, StringComparison.OrdinalIgnoreCase)) is int i && i >= 0 ? i : int.MaxValue))
		{
			_savedViewRows.Add(new SavedViewRowViewModel(name, ShowSavedView, n => Structures.RenameViewCommand.ExecuteAsync(n), n => Structures.DeleteViewCommand.Execute(n), MoveSavedViewBy));
		}
		UpdateSidebar();
	}

	private List<string> SavedViewOrder()
	{
		try
		{
			return _app.Store.GetSetting<List<string>>(SavedViewOrderKey) ?? new List<string>();
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppLog.Write("Couldn't read the saved views' order", ex);
			return new List<string>();
		}
	}

	/// <summary>Moves <paramref name="item"/> to where <paramref name="target"/> is (the others shift), in <paramref name="list"/>.</summary>
	private static bool MoveTo<T>(List<T> list, T item, T target)
	{
		int from = list.IndexOf(item);
		int to = list.IndexOf(target);
		if (from < 0 || to < 0 || from == to)
		{
			return false;
		}
		list.RemoveAt(from);
		list.Insert(to, item);
		return true;
	}

	/// <summary>
	/// Drags and the menu's Move Up and Down reorder the Pinned and Saved Views rows: <paramref name="dragged"/> takes the
	/// place of <paramref name="target"/> (both the same kind of row). The order is remembered in the database.
	/// </summary>
	public void MoveSidebarRow(object dragged, object target)
	{
		if (dragged is PinnedRowViewModel p && target is PinnedRowViewModel pt)
		{
			if (MoveTo(_pinned, p.PropertyId, pt.PropertyId))
			{
				SaveOrder(PinnedSettingKey, _pinned.Count == 0 ? null : _pinned, "pinned structures");
				RebuildPinnedRows();
			}
		}
		else if (dragged is SavedViewRowViewModel v && target is SavedViewRowViewModel vt)
		{
			List<string> names = _savedViewRows.OfType<SavedViewRowViewModel>().Select(r => r.Title).ToList();
			if (MoveTo(names, v.Title, vt.Title))
			{
				SaveOrder(SavedViewOrderKey, names, "saved views");
				RebuildSavedViewRows();
			}
		}
	}

	private void MovePinnedBy(PinnedRowViewModel row, int delta)
	{
		int at = _pinnedRows.IndexOf(row) + delta;
		if (at >= 0 && at < _pinnedRows.Count)
		{
			MoveSidebarRow(row, _pinnedRows[at]);
		}
	}

	private void MoveSavedViewBy(string name, int delta)
	{
		List<object> rows = _savedViewRows.ToList();
		int from = rows.FindIndex(r => r is SavedViewRowViewModel v && v.Title == name);
		if (from >= 0 && from + delta >= 0 && from + delta < rows.Count)
		{
			MoveSidebarRow(rows[from], rows[from + delta]);
		}
	}

	private void SaveOrder<T>(string key, T value, string what)
	{
		try
		{
			_app.Store.SetSetting(key, value);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppLog.Write("Couldn't remember the order of the " + what, ex);
		}
	}

	/// <summary>Remembers a section folded shut or open again, on this Mac.</summary>
	private void RememberCollapsed(SourceSectionViewModel section)
	{
		List<string> collapsed = _app.Settings.CollapsedSidebarSections;
		collapsed.Remove(section.Title);
		if (section.IsCollapsed)
		{
			collapsed.Add(section.Title);
		}
		SaveSettings("which sidebar sections are folded");
	}

	private void SaveSettings(string what)
	{
		try
		{
			_app.Settings.Save();
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			AppLog.Write("Couldn't remember " + what, ex);
		}
	}

	/// <summary>True when at least one sidebar page is hidden (the sidebar's menu then offers Show Hidden Pages).</summary>
	public bool HasHiddenPages => _app.Settings.HiddenPages.Count > 0;

	/// <summary>Whether a page is hidden from the sidebar.</summary>
	public bool IsPageHidden(Page page) => _app.Settings.HiddenPages.Contains(page.ToString());

	/// <summary>
	/// Hides a page's row from the sidebar, on this Mac. The page stays in the View menu (with its ⌘ number) and the
	/// ⌘K palette, so it is still one step away.
	/// </summary>
	public void HidePage(Page page)
	{
		if (IsPageHidden(page))
		{
			return;
		}
		_app.Settings.HiddenPages.Add(page.ToString());
		SaveSettings("which sidebar pages are hidden");
		ShowVisiblePages();
	}

	/// <summary>The sidebar's menu: Show Hidden Pages puts every hidden page's row back.</summary>
	[RelayCommand]
	private void ShowHiddenPages()
	{
		_app.Settings.HiddenPages.Clear();
		SaveSettings("which sidebar pages are hidden");
		ShowVisiblePages();
	}

	/// <summary>Fills the Workflow and Data sections with the pages that are not hidden (a section with none is hidden).</summary>
	private void ShowVisiblePages()
	{
		foreach ((SourceSectionViewModel section, IReadOnlyList<NavItemViewModel> pages) in _pageSections)
		{
			section.Rows.Clear();
			foreach (NavItemViewModel page in pages.Where(p => !IsPageHidden(p.Page)))
			{
				section.Rows.Add(page);
			}
		}
		OnPropertyChanged(nameof(HasHiddenPages));
	}

	/// <summary>A saved view's row: Structures, with the view's filters, sort and columns.</summary>
	private void ShowSavedView(string name)
	{
		if (ActivePage != Page.Structures)
		{
			Show(Page.Structures);
		}
		Structures.ApplyViewCommand.Execute(name);
		UpdateSidebar();
	}

	private readonly ObservableCollection<object> _tagRows = new();

	/// <summary>The Tags rows: each tag with its colour and how many structures have it (hidden while there are no tags).</summary>
	private void RebuildTagRows()
	{
		Dictionary<long, int> counts;
		try
		{
			counts = _app.Store.GetTagCounts();
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppLog.Write("Couldn't count the tags", ex);
			counts = new Dictionary<long, int>();
		}
		_tagRows.Clear();
		foreach (TagViewModel tag in Structures.AllTags)
		{
			_tagRows.Add(new TagRowViewModel(tag, counts.GetValueOrDefault(tag.Id), ShowTag, () => Structures.ManageTagsCommand.ExecuteAsync(null)));
		}
		UpdateSidebar();
	}

	/// <summary>A tag's row (or the palette's "Tag: …"): Structures, filtered to the structures with that tag.</summary>
	public void ShowTag(long tagId)
	{
		if (ActivePage != Page.Structures)
		{
			Show(Page.Structures);
		}
		Structures.ShowTag(tagId);
		UpdateSidebar();
	}

	/// <summary>Puts a structure first in this database's recent structures (the palette's Recent group).</summary>
	private void RememberRecent(Guid propertyId)
	{
		try
		{
			_app.Settings.AddRecentStructure(_app.Store.Database.FilePath, propertyId);
			_app.Settings.Save();
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppLog.Write("Couldn't remember the recent structures", ex);
		}
	}

	/// <summary>The structures opened most recently in this database, newest first.</summary>
	public IReadOnlyList<Guid> RecentStructureIds => _app.Settings.RecentStructuresIn(_app.Store.Database.FilePath);
}
