using CommunityToolkit.Mvvm.ComponentModel;
using Sde.Data;

namespace Sde.App.Services;

/// <summary>
/// "Leave out owner details" for the Excel export, the list exports and the PDF reports, kept per database like the GIS
/// export's choice. Every page that offers it binds to this one object, so they always agree.
/// </summary>
public sealed class ExportPrivacy : ObservableObject
{
	private readonly Func<SdeStore> _store;

	public ExportPrivacy(Func<SdeStore> store) => _store = store;

	/// <summary>On: owner name, mailing address and phone numbers are left out. Off (the default): everything prints as before.</summary>
	public bool LeaveOutOwnerDetails
	{
		get => _store()?.GetExportsLeaveOutOwnerDetails() ?? false;
		set
		{
			if (value != LeaveOutOwnerDetails)
			{
				_store()?.SetExportsLeaveOutOwnerDetails(value);
				OnPropertyChanged();
			}
		}
	}

	/// <summary>Called when another database is opened.</summary>
	public void Refresh() => OnPropertyChanged(nameof(LeaveOutOwnerDetails));
}
