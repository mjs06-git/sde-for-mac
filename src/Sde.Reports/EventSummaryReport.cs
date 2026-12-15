using System.Globalization;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Depth;
using Sde.Core.Events;
using Sde.Core.Quality;
using Sde.Reports.Internal;
using SkiaSharp;
using Column = Sde.Reports.Internal.Column;

namespace Sde.Reports;

/// <summary>What to print on the event summary page besides the numbers.</summary>
public sealed class EventSummaryOptions
{
	/// <summary>Page title; "Event Summary" when blank.</summary>
	public string Title { get; init; }

	/// <summary>Shown under the title and in the footer.</summary>
	public string CommunityName { get; init; }

	/// <summary>A picture of the area (for example a screenshot of the map) to print instead of the dot plot.</summary>
	public string MapImagePath { get; init; }

	/// <summary>Date printed in the footer; default DateTime.Now.</summary>
	public DateTime? GeneratedOn { get; init; }

	/// <summary>How many streets the table lists.</summary>
	public int TopStreets { get; init; } = 8;

	/// <summary>When set, the report ends with a Methods section listing these limits and the fixed values behind them.</summary>
	public MethodsSettings Methods { get; init; }
}

/// <summary>
/// A one-page overview of a disaster event for officials: headline numbers, how many structures fall in each
/// result class, the most affected streets, and a plot of where the structures are. Same fonts and styling as the
/// other reports.
/// </summary>
public static class EventSummaryReport
{
	/// <summary>Writes the page to a PDF file (overwriting it). The file is only replaced once rendering succeeded.</summary>
	public static void RenderToFile(EventSummary summary, EventSummaryOptions options, string path)
	{
		ArgumentNullException.ThrowIfNull(summary);
		ArgumentException.ThrowIfNullOrEmpty(path);
		options ??= new EventSummaryOptions();
		string dir = Path.GetDirectoryName(Path.GetFullPath(path));
		if (!string.IsNullOrEmpty(dir))
		{
			Directory.CreateDirectory(dir);
		}
		Document doc = Build(summary, options);
		using MemoryStream buffer = new MemoryStream();
		Kit.WritePdf(doc, buffer);
		File.WriteAllBytes(path, buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
	}

	private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

	private static Document Build(EventSummary s, EventSummaryOptions o)
	{
		string title = string.IsNullOrWhiteSpace(o.Title) ? "Event Summary" : o.Title.Trim();
		DateTime printed = o.GeneratedOn ?? DateTime.Now;
		Document doc = Theme.NewDocument(title, $"{s.TotalStructures} structure(s)");
		Section sec = Kit.NewSection(doc, landscape: false, "Event Summary", printed, string.IsNullOrWhiteSpace(o.CommunityName) ? null : o.CommunityName.Trim(), restartPageNumbers: false);

		Paragraph heading = sec.AddParagraph(title);
		heading.Format.Font.Size = 18;
		heading.Format.Font.Bold = true;
		heading.Format.Font.Color = Theme.Accent;
		List<string> sub = new();
		if (!string.IsNullOrWhiteSpace(o.CommunityName))
		{
			sub.Add(o.CommunityName.Trim());
		}
		if (!string.IsNullOrWhiteSpace(s.EventName) && s.EventName != title)
		{
			sub.Add(s.EventName.Trim());
		}
		if (!string.IsNullOrWhiteSpace(s.Event?.DisasterNumber))
		{
			sub.Add(s.Event.DisasterNumber.Trim());
		}
		if (!string.IsNullOrWhiteSpace(s.Event?.Kind))
		{
			sub.Add(s.Event.Kind.Trim());
		}
		if (s.Event?.DateRange is string eventDates)
		{
			sub.Add("Event " + eventDates);
		}
		string damage = Range("Damage occurred", s.DamageStart, s.DamageEnd);
		if (damage != null)
		{
			sub.Add(damage);
		}
		string inspected = Range("Inspected", s.InspectionStart, s.InspectionEnd);
		if (inspected != null)
		{
			sub.Add(inspected);
		}
		if (sub.Count > 0)
		{
			Paragraph p = sec.AddParagraph(string.Join("   |   ", sub));
			p.Style = Theme.NoteStyle;
			p.Format.Font.Size = 8.5;
			p.Format.SpaceBefore = 2;
		}
		Kit.Gap(sec, 10);

		Headline(sec, s);
		Kit.Gap(sec, 10);

		List<string[]> classRows = new();
		foreach (DeterminationClass c in new[] { DeterminationClass.Substantial, DeterminationClass.Close, DeterminationClass.NotSubstantial, DeterminationClass.Undetermined, DeterminationClass.Incomplete })
		{
			classRows.Add(new[] { Determinations.Label(c), Rule(c, s), s.Count(c).ToString("N0", Us), Share(s.Count(c), s.AssessmentCount) });
		}
		Kit.Data(sec, "Results", new[]
		{
			new Column("Result", 1.8), new Column("Rule", 2.7), new Column("Assessments", 1.4, ParagraphAlignment.Right), new Column("Share", 1.4, ParagraphAlignment.Right),
		}, classRows, new[] { new[] { "Total", "", s.AssessmentCount.ToString("N0", Us), s.AssessmentCount == 0 ? "" : "100%" } });
		Kit.Gap(sec, 10);

		List<string[]> streetRows = s.ByStreet.Take(Math.Max(1, o.TopStreets)).Select(g => new[]
		{
			g.Label, g.Count.ToString("N0", Us), g.Substantial.ToString("N0", Us), g.Close.ToString("N0", Us), Money(g.RepairCost),
		}).ToList();
		Kit.Data(sec, "Most affected streets", new[]
		{
			new Column("Street", 2.6), new Column("Assessments", 1.2, ParagraphAlignment.Right), new Column("Substantial", 1.1, ParagraphAlignment.Right),
			new Column("Close", 0.9, ParagraphAlignment.Right), new Column("Repair cost", 1.5, ParagraphAlignment.Right),
		}, streetRows);
		if (s.ByStreet.Count > streetRows.Count)
		{
			Kit.Note(sec, $"{s.ByStreet.Count - streetRows.Count} more street(s) not shown.");
		}
		Kit.Gap(sec, 10);

		Picture(sec, s, o);
		Kit.Note(sec, "Building value and repair cost add up only the assessments that have an amount. Results use the percentages in the table above.", 6);
		if (o.Methods != null)
		{
			MethodsSection(sec, o.Methods);
		}
		return doc;
	}

	/// <summary>The Methods appendix: the limits in use (changed ones marked), then the values no setting changes. Also the Detail report's.</summary>
	internal static void MethodsSection(Section sec, MethodsSettings m)
	{
		QaOptions q = m.Qa ?? new QaOptions();
		QaOptions dq = new QaOptions();
		HighWaterMarkOptions h = m.Marks ?? new HighWaterMarkOptions();
		HighWaterMarkOptions dh = new HighWaterMarkOptions();
		static string V(double v) => v.ToString("0.##", Us);
		static string D(decimal v) => v.ToString("0.##", Us);
		static string Mark<T>(string text, T value, T standard) where T : IEquatable<T> => value.Equals(standard) ? text : text + " (changed)";
		Column[] columns = { new Column("Setting", 5.0), new Column("Value", 2.3, ParagraphAlignment.Right) };

		sec.AddPageBreak();
		Paragraph heading = sec.AddParagraph("Methods");
		heading.Format.Font.Size = 14;
		heading.Format.Font.Bold = true;
		heading.Format.Font.Color = Theme.Accent;
		Kit.Note(sec, "The limits below are this database's own settings, not FEMA's. Values that differ from the app's defaults are marked (changed).", 3);
		Kit.Gap(sec, 8);

		Kit.Data(sec, "Result classes used in this summary", columns, new[]
		{
			new[] { "Substantially damaged at or above (percent damaged)", Mark(Pct(m.SubstantialPercent), m.SubstantialPercent, Determinations.DefaultSubstantialPercent) },
			new[] { "Shown as Close from (percent damaged)", Mark(Pct(m.ClosePercent), m.ClosePercent, Determinations.DefaultClosePercent) },
		});
		Kit.Gap(sec, 8);
		Kit.Data(sec, "Quality checks", columns, new[]
		{
			new[] { "Same building if closer than (meters)", Mark(V(q.DuplicateDistanceMeters), q.DuplicateDistanceMeters, dq.DuplicateDistanceMeters) },
			new[] { "Assessments needed for the value per square foot check", Mark(q.MinimumForValueCheck.ToString(Us), q.MinimumForValueCheck, dq.MinimumForValueCheck) },
			new[] { "Value per square foot outlier limit (deviations from the median)", Mark(V(q.MadLimit), q.MadLimit, dq.MadLimit) },
			new[] { "Neighbor radius for flood elevations (meters)", Mark(V(q.NeighbourRadiusMeters), q.NeighbourRadiusMeters, dq.NeighbourRadiusMeters) },
			new[] { "Neighbors needed for the flood elevation check", Mark(q.MinimumNeighbours.ToString(Us), q.MinimumNeighbours, dq.MinimumNeighbours) },
			new[] { "Flood elevation versus neighbors (feet)", Mark(D(q.NeighbourToleranceFt), q.NeighbourToleranceFt, dq.NeighbourToleranceFt) },
			new[] { "Flood elevation versus high-water marks (feet)", Mark(D(q.HighWaterMarkToleranceFt), q.HighWaterMarkToleranceFt, dq.HighWaterMarkToleranceFt) },
			new[] { "Flood lookup is stale if the structure moved (meters)", Mark(V(q.FloodLookupMoveMeters), q.FloodLookupMoveMeters, dq.FloodLookupMoveMeters) },
			new[] { "Close to the threshold: within this many points of it", Mark(D(q.NearThresholdMargin), q.NearThresholdMargin, dq.NearThresholdMargin) },
			new[] { "Cost data out of date after (years before the damage)", Mark(q.CostDataMaxAgeYears.ToString(Us), q.CostDataMaxAgeYears, dq.CostDataMaxAgeYears) },
			new[] { "Photo taken too far from its structure (meters)", Mark(V(q.PhotoDistanceMeters), q.PhotoDistanceMeters, dq.PhotoDistanceMeters) },
		});
		Kit.Gap(sec, 8);
		Kit.Data(sec, "Estimates from high-water marks", columns, new[]
		{
			new[] { "Nearest marks used", Mark(h.NearestCount.ToString(Us), h.NearestCount, dh.NearestCount) },
			new[] { "Farthest mark used (meters)", Mark(V(h.RadiusMeters), h.RadiusMeters, dh.RadiusMeters) },
			new[] { "Distance weighting power", Mark(V(h.Power), h.Power, dh.Power) },
			new[] { "Worst mark rating used (1 best, 6 unknown)", Mark(h.WorstQuality.ToString(Us), h.WorstQuality, dh.WorstQuality) },
		});
		Kit.Gap(sec, 8);
		Kit.Data(sec, "Fixed values (no setting changes these)", columns, new[]
		{
			new[] { "Mark weight by USGS quality rating 1, 2, 3, 4, 5", "1.0, 0.8, 0.6, 0.4, 0.2" },
			new[] { "Mark weight when unrated", "0.5" },
			new[] { "Within this distance a mark counts as at the structure (meters)", V(HighWaterMarks.MinimumDistanceMeters) },
		});
		Kit.Note(sec, "Estimate confidence is high with at least 3 marks, the nearest within 200 m and all within 1 ft of each other. It is low with 1 mark, the nearest beyond 500 m, a spread over 2 ft, or no datum. Otherwise it is medium. Marks in different datums are never mixed.", 6);
		Kit.Note(sec, "The percent damaged and FEMA's 50% message come from FEMA's own calculation, unchanged.", 4);
	}

	private static string Rule(DeterminationClass c, EventSummary s) => c switch
	{
		DeterminationClass.Substantial => $"{Pct(s.SubstantialPercent)} or more damaged",
		DeterminationClass.Close => $"{Pct(s.ClosePercent)} up to {Pct(s.SubstantialPercent)}",
		DeterminationClass.NotSubstantial => $"Under {Pct(s.ClosePercent)}",
		DeterminationClass.Undetermined => "Damage could not be determined",
		_ => "Data entry incomplete",
	};

	private static string Pct(decimal v) => v.ToString("0.##", Us) + "%";

	private static string Share(int part, int whole) => whole == 0 ? "" : (100.0 * part / whole).ToString("0.0", Us) + "%";

	private static string Money(decimal v) => v.ToString("C0", Us);

	private static string Range(string label, DateTime? from, DateTime? to)
	{
		if (from == null)
		{
			return null;
		}
		string a = from.Value.ToString("MMM d, yyyy", Us);
		string b = to.Value.ToString("MMM d, yyyy", Us);
		return a == b ? $"{label} {a}" : $"{label} {a} to {b}";
	}

	/// <summary>Four big numbers across the page.</summary>
	private static void Headline(Section sec, EventSummary s)
	{
		double w = Kit.PortraitWidth / 4;
		Table t = Kit.NewTable(sec, new[] { w, w, w, w });
		Row numbers = t.AddRow();
		Row labels = t.AddRow();
		Row notes = t.AddRow();
		(string Value, string Label, string Note)[] tiles =
		{
			(s.TotalStructures.ToString("N0", Us), "Structures", $"{s.AssessedStructures:N0} assessed, {s.NotYetAssessed:N0} not yet"),
			(s.Count(DeterminationClass.Substantial).ToString("N0", Us), "Substantially damaged", Share(s.Count(DeterminationClass.Substantial), s.AssessmentCount) + " of assessments"),
			(Money(s.TotalBuildingValue), "Building value", "of assessed structures"),
			(Money(s.TotalRepairCost), "Repair cost", "of assessed structures"),
		};
		for (int i = 0; i < 4; i++)
		{
			Paragraph n = numbers.Cells[i].AddParagraph(tiles[i].Value);
			n.Format.Font.Size = 17;
			n.Format.Font.Bold = true;
			n.Format.Font.Color = i == 1 ? Theme.SubstantialInk : Theme.Accent;
			Paragraph l = labels.Cells[i].AddParagraph(tiles[i].Label);
			l.Style = Theme.LabelStyle;
			l.Format.Font.Bold = true;
			Paragraph d = notes.Cells[i].AddParagraph(tiles[i].Note);
			d.Style = Theme.NoteStyle;
			foreach (Row r in new[] { numbers, labels, notes })
			{
				r.Cells[i].Shading.Color = Theme.Faint;
			}
		}
		t.Rows.LeftIndent = 0;
	}

	private static void Picture(Section sec, EventSummary s, EventSummaryOptions o)
	{
		const double maxWidth = Kit.PortraitWidth;
		const double maxHeight = 3.3;
		byte[] png = null;
		int imgWidth = 0;
		int imgHeight = 0;
		string mapPath = null;
		if (!string.IsNullOrWhiteSpace(o.MapImagePath) && File.Exists(o.MapImagePath))
		{
			mapPath = o.MapImagePath;
			(byte[] Png, int Width, int Height)? loaded = PngBytes(mapPath);
			if (loaded is (byte[] loadedPng, int w, int h))
			{
				png = loadedPng;
				imgWidth = w;
				imgHeight = h;
			}
		}
		else
		{
			imgWidth = 1500;
			imgHeight = 750;
			png = DotPlot(s.Points, imgWidth, imgHeight);
		}
		if (png == null)
		{
			return;
		}
		double scale = Math.Min(maxWidth / imgWidth, maxHeight / imgHeight);
		Paragraph title = sec.AddParagraph(mapPath == null ? "Where the structures are" : "Map");
		title.Style = Theme.TitleStyle;
		Paragraph p = sec.AddParagraph();
		p.Format.SpaceBefore = 3;
		MigraDoc.DocumentObjectModel.Shapes.Image img = p.AddImage("base64:" + Convert.ToBase64String(png));
		img.LockAspectRatio = true;
		img.Width = Unit.FromInch(imgWidth * scale);
		if (mapPath == null)
		{
			Kit.Note(sec, "Each dot is one assessed structure, placed by latitude and longitude. There is no basemap.", 3);
		}
	}

	/// <summary>Re-encodes a complete image as a 32-bit PNG for PDFsharp, or returns null when it cannot be read.</summary>
	private static (byte[] Png, int Width, int Height)? PngBytes(string path)
	{
		using SKCodec codec = SKCodec.Create(path);
		if (codec == null || codec.Info.Width <= 0 || codec.Info.Height <= 0)
		{
			return null;
		}
		SKImageInfo info = codec.Info.WithColorType(SKColorType.Rgba8888);
		using SKBitmap bmp = new SKBitmap();
		// Decode into RGBA for PDFsharp. Check the codec's result because SKBitmap.Decode can return partial pixels.
		if (!bmp.TryAllocPixels(info) || codec.GetPixels(info, bmp.GetPixels()) != SKCodecResult.Success)
		{
			return null;
		}
		using SKData data = bmp.Encode(SKEncodedImageFormat.Png, 100);
		return data == null ? null : (data.ToArray(), bmp.Width, bmp.Height);
	}

	/// <summary>The fill used for a result class in the dot plot: the app's result dots (light theme).</summary>
	public static SKColor DotColor(DeterminationClass c) => c switch
	{
		DeterminationClass.Substantial => new SKColor(0xC8, 0x10, 0x2E),
		DeterminationClass.Close => new SKColor(0xDE, 0x8A, 0x1B),
		DeterminationClass.NotSubstantial => new SKColor(0x2E, 0x9E, 0x57),
		_ => new SKColor(0x9A, 0x95, 0x8B),
	};

	/// <summary>
	/// A PNG dot plot of the structure locations coloured by result class, or null when there are none. East is right
	/// and north is up; longitude is scaled by the cosine of the latitude so distances look right. No basemap.
	/// </summary>
	public static byte[] DotPlot(IReadOnlyList<EventPoint> points, int width, int height)
	{
		if (points == null || points.Count == 0)
		{
			return null;
		}
		double sumLat = 0;
		double minLon = double.PositiveInfinity;
		double maxLon = double.NegativeInfinity;
		double minY = double.PositiveInfinity;
		double maxY = double.NegativeInfinity;
		int countSubstantial = 0;
		int countClose = 0;
		int countNotSubstantial = 0;
		int countOther = 0;
		for (int i = 0; i < points.Count; i++)
		{
			EventPoint p = points[i];
			double lat = (double)p.Latitude;
			double lon = (double)p.Longitude;
			sumLat += lat;
			if (lon < minLon)
			{
				minLon = lon;
			}
			if (lon > maxLon)
			{
				maxLon = lon;
			}
			if (lat < minY)
			{
				minY = lat;
			}
			if (lat > maxY)
			{
				maxY = lat;
			}
			switch (p.Class)
			{
				case DeterminationClass.Substantial:
					countSubstantial++;
					break;
				case DeterminationClass.Close:
					countClose++;
					break;
				case DeterminationClass.NotSubstantial:
					countNotSubstantial++;
					break;
				default:
					countOther++;
					break;
			}
		}
		double meanLat = sumLat / points.Count;
		double kx = Math.Cos(meanLat * Math.PI / 180.0);
		double minX = minLon * kx;
		double maxX = maxLon * kx;
		double spanX = Math.Max(maxX - minX, 1e-5);
		double spanY = Math.Max(maxY - minY, 1e-5);

		const float margin = 24f;
		const float legendHeight = 44f;
		float areaW = width - 2 * margin;
		float areaH = height - 2 * margin - legendHeight;
		double scale = Math.Min(areaW / spanX, areaH / spanY);
		float offX = margin + (float)((areaW - spanX * scale) / 2);
		float offY = margin + (float)((areaH - spanY * scale) / 2);

		using SKBitmap bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
		using SKCanvas canvas = new SKCanvas(bitmap);
		canvas.Clear(StaffGauge.Sk(Theme.Faint));
		using SKPaint frame = new SKPaint { Style = SKPaintStyle.Stroke, Color = StaffGauge.Sk(Theme.Rule), StrokeWidth = 2, IsAntialias = true };
		canvas.DrawRect(1, 1, width - 2, height - 2, frame);

		float radius = points.Count > 2000 ? 5f : points.Count > 300 ? 7f : 10f;
		using SKPaint fill = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true };
		using SKPaint edge = new SKPaint { Style = SKPaintStyle.Stroke, Color = SKColors.White, StrokeWidth = 1.5f, IsAntialias = true };
		// Least important first so substantial structures are never hidden under other dots.
		for (int rank = 0; rank <= 4; rank++)
		{
			for (int i = 0; i < points.Count; i++)
			{
				EventPoint p = points[i];
				if (Rank(p.Class) != rank)
				{
					continue;
				}
				float x = offX + (float)(((double)p.Longitude * kx - minX) * scale);
				float y = offY + (float)((maxY - (double)p.Latitude) * scale);
				fill.Color = DotColor(p.Class);
				canvas.DrawCircle(x, y, radius, fill);
				canvas.DrawCircle(x, y, radius, edge);
			}
		}

		// Legend along the bottom. Do not dispose SKTypeface.Default (it is a process-wide singleton).
		using SKFont font = new SKFont(SKTypeface.Default, 22f);
		using SKPaint text = new SKPaint { Color = StaffGauge.Sk(Theme.Ink), IsAntialias = true };
		float lx = margin;
		float ly = height - margin - 6f;
		(DeterminationClass Class, int Count)[] legend =
		{
			(DeterminationClass.Substantial, countSubstantial),
			(DeterminationClass.Close, countClose),
			(DeterminationClass.NotSubstantial, countNotSubstantial),
			(DeterminationClass.Undetermined, countOther),
		};
		for (int i = 0; i < legend.Length; i++)
		{
			DeterminationClass c = legend[i].Class;
			int n = legend[i].Count;
			string label = (c == DeterminationClass.Undetermined ? "Incomplete or undetermined" : Determinations.Label(c)) + " (" + n.ToString("N0", Us) + ")";
			fill.Color = DotColor(c);
			canvas.DrawCircle(lx + 9, ly - 8, 9, fill);
			canvas.DrawText(label, lx + 26, ly, font, text);
			lx += 26 + font.MeasureText(label) + 36;
		}

		using SKData data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
		return data.ToArray();
	}

	private static int Rank(DeterminationClass c) => c switch
	{
		DeterminationClass.Incomplete => 0,
		DeterminationClass.Undetermined => 1,
		DeterminationClass.NotSubstantial => 2,
		DeterminationClass.Close => 3,
		_ => 4,
	};
}
