using Newtonsoft.Json;
using Sde.Core;
using Sde.Data.Infrastructure;

namespace Sde.Data;

public sealed partial class SdeStore
{
	/// <summary>
	/// A per-database setting (stored as JSON in MacSetting), or <paramref name="fallback"/> when it isn't set or can't
	/// be read. Settings that belong to the person rather than the data (window size, recent files) live in the app's
	/// own settings file instead.
	/// </summary>
	public T GetSetting<T>(string key, T fallback = default)
	{
		return Database.Read(c => GetSetting(c, key, fallback));
	}

	/// <summary><see cref="GetSetting{T}(string, T)"/> over a connection (and transaction) the caller holds.</summary>
	internal static T GetSetting<T>(System.Data.IDbConnection c, string key, T fallback = default, System.Data.IDbTransaction tx = null)
	{
		string json = TableMap<MacSettingRecord>.Get(c, new { Key = key }, tx)?.Value;
		if (json == null)
		{
			return fallback;
		}
		try
		{
			return JsonConvert.DeserializeObject<T>(json);
		}
		catch (JsonException)
		{
			return fallback;
		}
	}

	/// <summary>Saves a per-database setting; null removes it.</summary>
	public void SetSetting<T>(string key, T value) => Database.InTransaction((c, tx) =>
	{
		if (value == null)
		{
			TableMap<MacSettingRecord>.Delete(c, "Key = @key", new { key }, tx);
			return;
		}
		TableMap<MacSettingRecord>.Upsert(c, new MacSettingRecord { Key = key, Value = JsonConvert.SerializeObject(value) }, tx);
	});

	/// <summary>The MacSetting key of <see cref="GetMethods"/>.</summary>
	public const string MethodsKey = "Methods.Settings";

	/// <summary>The limits this database's quality checks and high-water-mark estimates use (the defaults until changed).</summary>
	public MethodsSettings GetMethods() => (GetSetting<MethodsSettings>(MethodsKey) ?? new MethodsSettings()).Checked();

	/// <summary>Saves the limits for the quality checks and estimates; null puts the defaults back.</summary>
	public void SetMethods(MethodsSettings methods) => SetSetting(MethodsKey, methods);

	/// <summary>The MacSetting key of the community's logo for PDF reports (a PNG or JPEG, as base64).</summary>
	public const string ReportLogoKey = "Reports.Logo";

	/// <summary>The community's logo for PDF reports, or null when none is set (or it can't be read).</summary>
	public byte[] GetReportLogo()
	{
		string base64 = GetSetting<string>(ReportLogoKey);
		try
		{
			return string.IsNullOrEmpty(base64) ? null : Convert.FromBase64String(base64);
		}
		catch (FormatException)
		{
			return null;
		}
	}

	/// <summary>Keeps the logo in the database, so it travels with it to other Macs and into backups; null removes it.</summary>
	public void SetReportLogo(byte[] image) => SetSetting(ReportLogoKey, image == null ? null : Convert.ToBase64String(image));

	/// <summary>The Structures list's saved views, by name.</summary>
	public List<SavedViewRecord> GetSavedViews() => Database.Read(c => TableMap<SavedViewRecord>.Select(c, orderBy: "Name").ToList());

	/// <summary>Adds or replaces a saved view (names are matched ignoring case).</summary>
	public void SaveView(string name, string state) => Database.InTransaction((c, tx) =>
	{
		TableMap<SavedViewRecord>.Delete(c, "Name = @name", new { name }, tx);
		TableMap<SavedViewRecord>.Insert(c, new SavedViewRecord { Name = name.Trim(), State = state, UpdatedOn = Clock() }, tx);
	});

	public void DeleteView(string name) => Database.InTransaction((c, tx) => TableMap<SavedViewRecord>.Delete(c, "Name = @name", new { name }, tx));
}
