using System.Net;
using System.Text.Json;
using NetTopologySuite.Geometries;
using Sde.App.Maps;
using Sde.Gis.Features;
using Sde.Gis.Styles;

namespace Sde.App.Tests;

/// <summary>
/// Loopback server behind the Option B native WKWebView map: strict token/host checks, bundled offline MapLibre
/// assets, TileCache tile proxying, and styled GeoJSON feature-layer streaming.
/// </summary>
public class MapWebServerTests
{
	[Fact]
	public async Task RefusesMissingOrWrongToken_AndServesBundledAssetsWithToken()
	{
		CancellationToken ct = TestContext.Current.CancellationToken;
		await using MapWebServer server = await MapWebServer.StartAsync();
		using HttpClient client = new();

		// No token -> 403
		using HttpResponseMessage noToken = await client.GetAsync(server.BaseUrl + "/", ct);
		Assert.Equal(HttpStatusCode.Forbidden, noToken.StatusCode);

		// Wrong token -> 403
		using HttpResponseMessage badToken = await client.GetAsync(server.BaseUrl + "/wrong/", ct);
		Assert.Equal(HttpStatusCode.Forbidden, badToken.StatusCode);

		// Valid entry URL -> 200 HTML
		using HttpResponseMessage html = await client.GetAsync(server.EntryUrl, ct);
		Assert.Equal(HttpStatusCode.OK, html.StatusCode);
		string body = await html.Content.ReadAsStringAsync(ct);
		Assert.Contains("maplibre-gl.js", body);
		// The content policy forbids inline scripts, so the page must have none.
		Assert.DoesNotMatch(@"<script(?![^>]*\bsrc=)[^>]*>", body);
		Assert.Equal(MapWebServer.ContentSecurityPolicy, string.Join(";", html.Headers.GetValues("Content-Security-Policy")));
		Assert.Equal("nosniff", Assert.Single(html.Headers.GetValues("X-Content-Type-Options")));

		// Valid token prefix serves bundled MapLibre, HUD, map script, styles and Public Sans fonts
		foreach (string path in new[] { "maplibre-gl.js", "maplibre-gl.css", "errors.js", "edit.js", "hud.js", "map.js", "map.css", "fonts/PublicSans-Regular.ttf", "fonts/PublicSans-SemiBold.ttf" })
		{
			using HttpResponseMessage res = await client.GetAsync($"{server.EntryUrl}{path}", ct);
			Assert.Equal(HttpStatusCode.OK, res.StatusCode);
			Assert.Equal("nosniff", Assert.Single(res.Headers.GetValues("X-Content-Type-Options")));
			byte[] bytes = await res.Content.ReadAsByteArrayAsync(ct);
			Assert.True(bytes.Length > 100, $"{path} should be non-empty");
		}
	}

	/// <summary>The legend card's Show as switch has a button for each way of drawing the structures, named as the app parses them.</summary>
	[Fact]
	public async Task ThePageHasAShowAsButtonForEachStructureDisplay()
	{
		CancellationToken ct = TestContext.Current.CancellationToken;
		await using MapWebServer server = await MapWebServer.StartAsync();
		using HttpClient client = new();
		string body = await client.GetStringAsync(server.EntryUrl, ct);
		string[] buttons = System.Text.RegularExpressions.Regex.Matches(body, "data-display=\"(\\w+)\"").Select(m => m.Groups[1].Value).ToArray();
		Assert.Equal(Enum.GetNames<StructureDisplay>(), buttons);
	}

	[Fact]
	public async Task ProxiesTilesThroughTileCache_AndStreamsStyledFeatureGeoJson()
	{
		CancellationToken ct = TestContext.Current.CancellationToken;
		byte[] fakePng = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00 };
		string tempDir = Path.Combine(Path.GetTempPath(), "sde-mapweb-test-" + Guid.NewGuid().ToString("N"));
		try
		{
			TileCache cache = new(tempDir, (_, _) => Task.FromResult(fakePng));
			await using MapWebServer server = await MapWebServer.StartAsync();
			server.Tiles = cache;

			using HttpClient client = new();

			// Tile proxy hits our fake TileCache downloader and returns image/png
			using HttpResponseMessage tile = await client.GetAsync($"{server.EntryUrl}tiles/usgs-topo/12/1086/1566", ct);
			Assert.Equal(HttpStatusCode.OK, tile.StatusCode);
			Assert.Equal("image/png", tile.Content.Headers.ContentType?.MediaType);
			Assert.Equal(fakePng, await tile.Content.ReadAsByteArrayAsync(ct));
			Assert.Equal(1, cache.Downloads);
			Assert.Equal(TimeSpan.FromHours(1), tile.Headers.CacheControl?.MaxAge);

			// The page doesn't keep an old tile for an hour: a new one is on its way
			File.SetLastWriteTimeUtc(Directory.GetFiles(tempDir, "*.tile", SearchOption.AllDirectories).Single(), DateTime.UtcNow - TileCache.MaxAge - TimeSpan.FromDays(1));
			using HttpResponseMessage old = await client.GetAsync($"{server.EntryUrl}tiles/usgs-topo/12/1086/1566", ct);
			Assert.Equal(fakePng, await old.Content.ReadAsByteArrayAsync(ct));
			Assert.True(old.Headers.CacheControl?.NoCache);

			// Feature layer GeoJSON includes resolved style and selection flags
			FeatureLayer fl = new("flood", GeometryKind.Point);
			fl.AddField("Zone", FieldType.Text);
			Feature feat = fl.AddFeature(new Point(-84.512, 39.103), id: 42);
			feat[0] = "AE";
			server.SetFeatureLayers(new[]
			{
				new MapFeatureLayer
				{
					Key = "flood-layer",
					Name = "Flood",
					Data = fl,
					Style = LayerStyle.SingleSymbol(new Symbol { Fill = "#CC3311", Stroke = "#112233", StrokeWidth = 2 }),
					Labels = new LabelStyle { Field = "Zone" },
					Selected = new long[] { 42 },
				},
			});

			using HttpResponseMessage geo = await client.GetAsync($"{server.EntryUrl}layers/flood-layer.geojson", ct);
			Assert.Equal(HttpStatusCode.OK, geo.StatusCode);
			using JsonDocument doc = JsonDocument.Parse(await geo.Content.ReadAsStringAsync(ct));
			JsonElement f0 = doc.RootElement.GetProperty("features")[0];
			JsonElement props = f0.GetProperty("properties");
			Assert.Equal(42, props.GetProperty("_id").GetInt64());
			Assert.Equal("#CC3311", props.GetProperty("_fill").GetString());
			Assert.Equal("#112233", props.GetProperty("_stroke").GetString());
			Assert.True(props.GetProperty("_selected").GetBoolean());
			Assert.Equal("AE", props.GetProperty("_label").GetString());
		}
		finally
		{
			if (Directory.Exists(tempDir))
			{
				Directory.Delete(tempDir, recursive: true);
			}
		}
	}

	[Fact]
	public async Task AStoredCutDrawsOnlyTheOriginalPolygonAndHoleOutlines()
	{
		await using MapWebServer server = await MapWebServer.StartAsync();
		using HttpClient client = new HttpClient();
		Geometry source = new NetTopologySuite.IO.WKTReader().Read(
			"POLYGON ((178 10, 179 10, 179 12, 178 12, 178 10), (178.2 10.5, 178.8 10.5, 178.8 11.5, 178.2 11.5, 178.2 10.5))");
		FeatureLayer data = new FeatureLayer("seam", GeometryKind.Polygon);
		data.AddFeature(MapDateLine.Move(source, 1.5, 0), 99);
		server.SetFeatureLayers(new[] { new MapFeatureLayer { Key = "seam", Data = data, Selected = new long[] { 99 } } });

		using JsonDocument document = JsonDocument.Parse(await client.GetStringAsync($"{server.EntryUrl}layers/seam.geojson", TestContext.Current.CancellationToken));
		JsonElement features = document.RootElement.GetProperty("features");
		Assert.Equal(2, features.GetArrayLength());
		Assert.Equal("MultiPolygon", features[0].GetProperty("geometry").GetProperty("type").GetString());
		Assert.True(features[0].GetProperty("properties").GetProperty("_fillOnly").GetBoolean());
		Assert.Equal(99, features[1].GetProperty("properties").GetProperty("_id").GetInt64());
		Assert.True(features[1].GetProperty("properties").GetProperty("_selected").GetBoolean());
		JsonElement stroke = features[1].GetProperty("geometry");
		Assert.Equal("MultiLineString", stroke.GetProperty("type").GetString());
		HashSet<double> borders = new HashSet<double>();
		foreach (JsonElement line in stroke.GetProperty("coordinates").EnumerateArray())
		{
			for (int i = 1; i < line.GetArrayLength(); i++)
			{
				double x = line[i][0].GetDouble();
				if (line[i - 1][0].GetDouble() == x)
				{
					borders.Add(Math.Round(x, 6));
				}
			}
		}
		Assert.Equal(new[] { -179.7, -179.5, 179.5, 179.7 }, borders.Order());
	}

	[Fact]
	public async Task LabelsMatchClassicWhenDisabledBlankOrPadded()
	{
		await using MapWebServer server = await MapWebServer.StartAsync();
		using HttpClient client = new HttpClient();
		FeatureLayer data = new FeatureLayer("synthetic", GeometryKind.Point);
		data.AddField("label", FieldType.Text);
		data.AddFeature(new Point(1, 1), 1)[0] = "  North  ";
		data.AddFeature(new Point(2, 2), 2)[0] = "  ";
		LabelStyle labels = new LabelStyle { Field = "label", Enabled = false };
		MapFeatureLayer layer = new MapFeatureLayer { Key = "synthetic", Data = data, Labels = labels };
		server.SetFeatureLayers(new[] { layer });
		using JsonDocument off = JsonDocument.Parse(await client.GetStringAsync($"{server.EntryUrl}layers/synthetic.geojson"));
		Assert.False(off.RootElement.GetProperty("features")[0].GetProperty("properties").TryGetProperty("_label", out _));
		labels.Enabled = true;
		server.SetFeatureLayers(new[] { layer });
		using JsonDocument on = JsonDocument.Parse(await client.GetStringAsync($"{server.EntryUrl}layers/synthetic.geojson"));
		JsonElement features = on.RootElement.GetProperty("features");
		Assert.Equal("North", features[0].GetProperty("properties").GetProperty("_label").GetString());
		Assert.False(features[1].GetProperty("properties").TryGetProperty("_label", out _));
	}

	/// <summary>
	/// On a repeated copy of the world MapLibre gives longitudes past 180, which the app refuses (ValidLatLon), so every
	/// message the page sends with a longitude wraps it first. A line that posts a longitude must name a wrap.
	/// </summary>
	[Fact]
	public void EveryLongitudeThePageSends_IsWrapped()
	{
		string web = Path.Combine(TestPaths.Root, "src", "Sde.App", "Maps", "Web");
		var unwrapped = new[] { "map.js", "edit.js" }
			.SelectMany(f => File.ReadAllLines(Path.Combine(web, f)).Select((line, i) => (f, line, i)))
			.Where(x => x.line.Contains("post(") && System.Text.RegularExpressions.Regex.IsMatch(x.line, @"\blon\b|Lon\b|\.lng\b") && !x.line.Contains("wrap"))
			.Select(x => $"{x.f}:{x.i + 1}: {x.line.Trim()}")
			.ToList();
		Assert.True(unwrapped.Count == 0, "These send a longitude without wrapping it:\n" + string.Join("\n", unwrapped));
	}

	/// <summary>map.js replaces a private MapLibre method so every label glyph is drawn locally; this is the recheck for an update.</summary>
	[Fact]
	public void TheMapLibreGlyphOverride_StillMatchesTheBundledMapLibre()
	{
		string web = Path.Combine(TestPaths.Root, "src", "Sde.App", "Maps", "Web");
		string bundle = File.ReadAllText(Path.Combine(web, "maplibre-gl.js"));
		string map = File.ReadAllText(Path.Combine(web, "map.js"));
		Assert.True(map.Contains("_doesCharSupportLocalGlyph") && bundle.Contains("_doesCharSupportLocalGlyph") && bundle.Contains("var i=\"5.3.0\""),
			"map.js overrides MapLibre 5.3.0's private glyphManager._doesCharSupportLocalGlyph. The bundled maplibre-gl.js changed: "
			+ "check that method still exists and still means 'draw this character from the local font', and whether a public option now does it, then update this test.");
	}
}
