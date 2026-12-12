using Avalonia.Media;

namespace Sde.App.Maps;

/// <summary>
/// The map colours that are not theme tokens: stand-ins for a token that is missing, and colours written into a file,
/// web page or printed map, which must look the same in light and dark. StyleGuardTests allows colour literals here
/// and in the other files it lists, so every other C# file takes its colours from Styles/Tokens.axaml.
/// </summary>
public static class MapColors
{
	/// <summary>Used when a brush resource is missing or isn't a solid colour.</summary>
	public static readonly Color Missing = Colors.Gray;

	/// <summary>Used when a heat-map stop token is missing.</summary>
	public static readonly Color MissingHeat = Colors.SteelBlue;

	/// <summary>Used when the Accent token is missing.</summary>
	public static readonly Color MissingAccent = Colors.DodgerBlue;

	/// <summary>Light and dark text stand-ins when an ink token is missing.</summary>
	public static readonly Color MissingLightInk = Colors.White;

	public static readonly Color MissingDarkInk = Colors.Black;

	/// <summary>A markup stroke whose saved colour can't be read.</summary>
	public static readonly Color MissingMarkup = Colors.Red;

	/// <summary>The halo under a markup stroke, so it shows on any photo.</summary>
	public static readonly Color MarkupHalo = Colors.White;

	/// <summary>The structure dot on a printed worksheet map (baked into the picture, so it never follows the theme).</summary>
	public static readonly Color WorksheetDot = Color.Parse("#C62828");

	/// <summary>A layer's legend colours when its style gives none.</summary>
	public const string LegendFill = "#808080";

	public const string LegendStroke = "#404040";

	/// <summary>The web map's feature colours when a style gives none (written into the web page).</summary>
	public const string WebFill = "#2F6FB3";

	public const string WebStroke = "#1B3F66";

	/// <summary>A new inspection zone layer's fill and outline (saved with the layer's style).</summary>
	public const string ZoneFill = "#D9770633";

	public const string ZoneStroke = "#B45309";

	/// <summary>The colour with its opacity set (0 to 255), keeping its red, green and blue.</summary>
	public static Color WithAlpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);
}
