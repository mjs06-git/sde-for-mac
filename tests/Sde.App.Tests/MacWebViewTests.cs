using Avalonia.Headless.XUnit;
using Sde.App.Controls;

namespace Sde.App.Tests;

public class MacWebViewTests
{
	private const string Map = "http://127.0.0.1:45678/map-token/";
	private const string Pdf = "file:///tmp/Synthetic%20Report.pdf";

	[AvaloniaTheory]
	[InlineData(Map, true)]
	[InlineData(Map + "index.html#map", true)]
	[InlineData("about:blank", true)]
	[InlineData("about:blank?extra", false)]
	[InlineData("http://127.0.0.1:45678/map-token", false)]
	[InlineData("http://127.0.0.1:45678/map-token-other/", false)]
	[InlineData("http://127.0.0.1:45678/MAP-TOKEN/", false)]
	[InlineData("http://127.0.0.1:45678/other/map-token/", false)]
	[InlineData("http://127.0.0.1:45679/map-token/", false)]
	[InlineData("http://localhost:45678/map-token/", false)]
	[InlineData("https://127.0.0.1:45678/map-token/", false)]
	[InlineData("http://user@127.0.0.1:45678/map-token/", false)]
	[InlineData(Map + "../other/", false)]
	[InlineData(Map + "%2e%2e/other/", false)]
	[InlineData("https://example.invalid/" + Map, false)]
	[InlineData("file:///tmp/synthetic.html", false)]
	[InlineData("data:text/html,synthetic", false)]
	[InlineData(null, false)]
	public void MapNavigationRequiresTheLoopbackOriginAndToken(string url, bool allowed)
	{
		MacWebView view = new() { EnableScriptMessages = true, AllowedUrl = new Uri(Map) };
		Assert.Equal(allowed, view.AllowsNavigation(url));
	}

	[AvaloniaTheory]
	[InlineData(true, Map, true)]
	[InlineData(false, Map, false)]
	[InlineData(true, "http://127.0.0.1:45678/old-token/", false)]
	[InlineData(true, "http://127.0.0.1:45679/map-token/", false)]
	[InlineData(true, "about:blank", false)]
	[InlineData(true, Pdf, false)]
	[InlineData(true, null, false)]
	public void ScriptMessagesRequireTheCurrentMapMainFrame(bool isMainFrame, string url, bool allowed)
	{
		MacWebView view = new() { EnableScriptMessages = true, AllowedUrl = new Uri(Map) };
		Assert.Equal(allowed, view.AllowsScriptMessage(isMainFrame, url));
		view.AllowedUrl = null;
		Assert.False(view.AllowsScriptMessage(isMainFrame, url));
	}

	[AvaloniaTheory]
	[InlineData(Pdf, true)]
	[InlineData(Pdf + "#page=2", true)]
	[InlineData("about:blank", true)]
	[InlineData(Pdf + ".html", false)]
	[InlineData(Pdf + "?other", false)]
	[InlineData("file://example.invalid/tmp/Synthetic%20Report.pdf", false)]
	[InlineData("file:///tmp/sibling.pdf", false)]
	[InlineData("https://example.invalid/synthetic.pdf", false)]
	[InlineData(Map, false)]
	public void PreviewNavigationAllowsOnlyItsOwnFileAndHasNoBridge(string url, bool allowed)
	{
		MacWebView view = new() { AllowedUrl = new Uri(Pdf) };
		Assert.Equal(allowed, view.AllowsNavigation(url));
		Assert.False(view.AllowsScriptMessage(true, url));
	}

	[AvaloniaFact]
	public void AViewWithoutAnAllowedUrlCanOnlyNavigateToBlank()
	{
		MacWebView view = new();
		Assert.True(view.AllowsNavigation("about:blank"));
		Assert.False(view.AllowsNavigation(Map));
		Assert.False(view.AllowsNavigation(Pdf));
	}
}
