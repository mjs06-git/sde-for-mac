using Avalonia.Headless.XUnit;
using Sde.App.Help;
using Sde.App.Services;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Shell;
using Sde.App.ViewModels.Sheets;

namespace Sde.App.Tests;

public class FuzzyMatchTests
{
	[Fact]
	public void Ranks_ExactThenPrefixThenWordStartThenInsideThenLettersInOrder()
	{
		int exact = FuzzyMatch.Score("phone form", "Phone form");
		int prefix = FuzzyMatch.Score("phone", "Phone form");
		int wordStart = FuzzyMatch.Score("form", "Phone form");
		int inside = FuzzyMatch.Score("hone", "Phone form");
		int letters = FuzzyMatch.Score("pfm", "Phone form");
		Assert.True(exact > prefix && prefix > wordStart && wordStart > inside && inside > letters && letters > 0, $"{exact} {prefix} {wordStart} {inside} {letters}");
	}

	[Fact]
	public void ShorterTitlesWinATie_AndNonMatchesScoreZero()
	{
		Assert.True(FuzzyMatch.Score("form", "Phone form") > FuzzyMatch.Score("form", "Phone form and sync"));
		Assert.Equal(0, FuzzyMatch.Score("xyz", "Phone form"));
		Assert.Equal(0, FuzzyMatch.Score("pf", "Phone form"));                  // two letters in order are too loose to count
		Assert.Equal(0, FuzzyMatch.Score("phone zzz", "Phone form"));           // every word has to fit
		Assert.True(FuzzyMatch.Score("form phone", "Phone form") > 0);
	}

	[AvaloniaFact]
	public void Palette_FindsSettingsAndHelp_AndOpensThem()
	{
		using UiSession ui = new UiSession();
		CommandPaletteViewModel palette = ui.Main.Palette;
		palette.Open();
		SettingsCategory category = ui.Main.Settings.Categories.Last().Category;
		string title = ui.Main.Settings.Categories.Last().Title;
		palette.Query = title;
		PaletteItem setting = palette.Results.First(r => r.Group == "Settings" && r.Title == title);
		palette.Run(setting);
		Assert.Equal(Page.Settings, ui.Main.ActivePage);
		Assert.Equal(category, ui.Main.Settings.SelectedCategory.Category);

		GuideSection section = UserGuide.Sections.First(s => s.Title.Length > 6);
		palette.Open();
		palette.Query = section.Title;
		PaletteItem help = palette.Results.First(r => r.Group == "Help" && r.Title == section.Title);
		palette.Run(help);
		ui.Pump();
		UserGuideSheetViewModel sheet = Assert.IsType<UserGuideSheetViewModel>(ui.Main.Sheets.Current);
		Assert.Same(section, sheet.Selected);
	}
}
