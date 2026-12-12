using Newtonsoft.Json;
using Sde.Data;

namespace Sde.Reports;

/// <summary>The blocks of the Detail report that can be left out or moved. The header and the signature lines always print.</summary>
public enum DetailSection
{
	Photos = 0,
	StructureInformation = 1,
	CustomFields = 2,
	SquareFootage = 3,
	CostAdjustments = 4,
	AdditionalAdjustments = 5,
	ComputedActualCashValue = 6,
	ElementPercentages = 7,
	PercentDamaged = 8,
	DamageSummary = 9,
	OptionalUserData = 10,
	/// <summary>The "Why This Number" trace page (also what the menu's "-Explained" reports add).</summary>
	WhyThisNumber = 11,
	/// <summary>The Methods appendix (the database's limits, as on the event summary).</summary>
	Methods = 12,
}

/// <summary>
/// Which sections the Detail report prints, in what order, and how many photos go on a page. The default prints FEMA's
/// layout: every section in its original order, two photos, and no trace page or Methods appendix. Kept per database
/// (<see cref="Key"/>).
/// </summary>
public sealed class DetailLayout
{
	/// <summary>The MacSetting key.</summary>
	public const string Key = "Reports.DetailLayout";

	/// <summary>FEMA's order, then the two appendices.</summary>
	public static IReadOnlyList<DetailSection> DefaultOrder { get; } = Enum.GetValues<DetailSection>();

	/// <summary>Every section, in the order chosen (a section left out keeps its place here).</summary>
	[JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
	public List<DetailSection> Order { get; set; } = new(DefaultOrder);

	/// <summary>Sections not printed.</summary>
	[JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
	public List<DetailSection> LeftOut { get; set; } = new() { DetailSection.WhyThisNumber, DetailSection.Methods };

	/// <summary>2 (FEMA's primary and additional photo), 4 or 6 (all the photos, two across).</summary>
	public int PhotosPerPage { get; set; } = 2;

	/// <summary>The sections to print, in order. Sections a saved layout does not know (added later) go last.</summary>
	public IEnumerable<DetailSection> Printed() =>
		Order.Distinct().Concat(DefaultOrder.Except(Order)).Where(s => !LeftOut.Contains(s));

	/// <summary>The database's layout, or the default one.</summary>
	public static DetailLayout Load(SdeStore store)
	{
		DetailLayout l = store.GetSetting<DetailLayout>(Key) ?? new DetailLayout();
		l.PhotosPerPage = l.PhotosPerPage is 4 or 6 ? l.PhotosPerPage : 2;
		return l;
	}

	public void Save(SdeStore store) => store.SetSetting(Key, this);
}
