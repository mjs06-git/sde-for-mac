#!/usr/bin/env python3
"""Writes src/Sde.App/Styles/Contrast.High.axaml (Increase Contrast) from src/Sde.App/Styles/Tokens.axaml.

    python3 tools/make_high_contrast.py          rewrite the file
    python3 tools/make_high_contrast.py --check  print a diff and exit 1 if the file is stale

Each color below is moved from its token value toward a target color (the theme's primary text, or white on the navy
frame) in a straight line in sRGB, by the smallest step that reaches the contrast goal against its background. Every
SolidColorBrush in the tokens made from one of these colors is repeated in the output, found by scanning the tokens,
so a new brush is never missed. Standard library only.
"""
import difflib
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
TOKENS = ROOT / "src/Sde.App/Styles/Tokens.axaml"
OUTPUT = ROOT / "src/Sde.App/Styles/Contrast.High.axaml"

# key: (move toward, contrast goal, background it is drawn on), then why
SURFACE, FRAME, HERO = "BgSurfaceColor", "BgFrameColor", "BgHeroColor"
PRIMARY, ON_FRAME, ON_HERO = "TextPrimaryColor", "TextOnFrameColor", "TextOnHeroColor"
COLORS = {
	"TextSecondaryColor": (PRIMARY, 10.7, SURFACE),            # captions and labels stay well above 7:1
	"TextTertiaryColor": (PRIMARY, 9.0, SURFACE),              # hints and placeholders, still a step under secondary
	"BorderDefaultColor": (PRIMARY, 3.1, SURFACE),             # dividers and disabled outlines reach WCAG's 3:1
	"BorderStrongColor": (PRIMARY, 4.6, SURFACE),              # input and button outlines
	"BorderStrongHoverColor": (PRIMARY, 6.4, SURFACE),         # the same outline under the pointer, clearly stronger
	"BorderSubtleColor": (PRIMARY, 1.95, SURFACE),             # table grid lines stay quiet but visible
	"BorderCardColor": (PRIMARY, 3.4, SURFACE),                # a card's border replaces its shadow
	"BorderFrameColor": (ON_FRAME, 3.5, FRAME),                # the line between frame regions
	"TextOnFrameSecondaryColor": (ON_FRAME, 13.5, FRAME),      # secondary text on the navy frame
	"TextOnFrameTertiaryColor": (ON_FRAME, 11.0, FRAME),       # tertiary text on the navy frame
	"TextOnHeroSecondaryColor": (ON_HERO, 11.0, HERO),         # secondary text on the result card
}

# Dark mode's buttons have a bezel of their own (a literal color in the tokens), drawn here as strong as an input's outline
DARK_BEZELS = [(f"{kind}BorderBrush{state}", color)
               for kind in ("Button", "RepeatButton", "ToggleButton", "SplitButton")
               for state, color in (("", "BorderStrongColor"), ("PointerOver", "BorderStrongHoverColor"), ("Pressed", "BorderStrongHoverColor"))]

HEADER = """<ResourceDictionary xmlns="https://github.com/avaloniaui"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
  <!--
    Increase Contrast (System Settings, Accessibility, Display, or Settings, Appearance): merged over Styles/Tokens.axaml
    by Services/HighContrast while it is on, and taken out again when it is turned off. Borders, dividers and input
    outlines are drawn stronger, secondary and tertiary text is darker (lighter in dark mode), the frame's and the result
    card's secondary text is brighter, cards trade their shadow for a clear border, and the keyboard focus ring is drawn
    solid. The accent colours are left alone (Services/SystemAccent owns them). Every brush in the tokens made from one of
    the colours below is repeated here with the stronger colour (ContrastTests checks none is missed), and every text
    pair keeps 7:1 for primary text and 4.5:1 for the rest with this applied.

    Written by tools/make_high_contrast.py from the tokens (ContrastTests fails if this file is stale): change the
    script's list, not this file.
  -->
  <!-- The focus ring round buttons and other controls (Styles/Buttons.axaml) is solid, and a focused text box's border is 2 px -->
  <x:Double x:Key="FocusRingOpacity">1</x:Double>
  <Thickness x:Key="TextControlBorderThemeThicknessFocused">2</Thickness>

  <ResourceDictionary.ThemeDictionaries>
"""
SHADOWS = """      <!-- Cards: a clear border instead of the shadow under them -->
      <BoxShadows x:Key="ShadowCard">0 0 0 0 #00000000</BoxShadows>
      <BoxShadows x:Key="ShadowHero">0 0 0 0 #00000000</BoxShadows>
"""
FOOTER = """  </ResourceDictionary.ThemeDictionaries>
</ResourceDictionary>
"""


def rgb(h):
	return [int(h[i:i + 2], 16) for i in (1, 3, 5)]


def luminance(c):
	f = lambda v: v / 255 / 12.92 if v / 255 <= 0.03928 else ((v / 255 + 0.055) / 1.055) ** 2.4
	r, g, b = map(f, c)
	return 0.2126 * r + 0.7152 * g + 0.0722 * b


def ratio(a, b):
	la, lb = sorted((luminance(a), luminance(b)), reverse=True)
	return (la + 0.05) / (lb + 0.05)


def strengthen(color, target, background, goal):
	"""The color moved toward the target in 0.1% steps until it reaches the goal (or is the target)."""
	for step in range(1001):
		moved = [round(a + (b - a) * step / 1000) for a, b in zip(color, target)]
		if ratio(moved, background) >= goal:
			break
	return "#%02X%02X%02X" % tuple(moved)


def theme_block(tokens, name):
	start = tokens.index(f'<ResourceDictionary x:Key="{name}"')
	return tokens[start:tokens.index("</ResourceDictionary>", start)]


def generate():
	tokens = TOKENS.read_text()
	out = [HEADER]
	for theme in ("Light", "Dark"):
		block = theme_block(tokens, theme)
		values = dict(re.findall(r'<Color x:Key="(\w+)">(#[0-9A-Fa-f]{6})</Color>', block))
		out.append(f'    <ResourceDictionary x:Key="{theme}">\n')
		for key, (toward, goal, background) in COLORS.items():
			new = strengthen(rgb(values[key]), rgb(values[toward]), rgb(values[background]), goal)
			out.append(f'      <Color x:Key="{key}">{new}</Color>\n')
		out.append(SHADOWS)
		for name, color in re.findall(r'<SolidColorBrush x:Key="(\w+)" Color="\{StaticResource (\w+)\}"', block):
			if color in COLORS:
				out.append(f'      <SolidColorBrush x:Key="{name}" Color="{{StaticResource {color}}}" />\n')
		if theme == "Dark":
			out.append("      <!-- Dark mode's buttons have a bezel of their own: drawn as strong as an input's outline -->\n")
			for name, color in DARK_BEZELS:
				out.append(f'      <SolidColorBrush x:Key="{name}" Color="{{StaticResource {color}}}" />\n')
		out.append("    </ResourceDictionary>\n")
	out.append(FOOTER)
	return "".join(out)


def main():
	text = generate()
	if "--check" in sys.argv:
		current = OUTPUT.read_text() if OUTPUT.exists() else ""
		if current == text:
			return 0
		sys.stdout.writelines(difflib.unified_diff(current.splitlines(True), text.splitlines(True), "Contrast.High.axaml", "generated"))
		print("\nContrast.High.axaml is stale: run python3 tools/make_high_contrast.py")
		return 1
	OUTPUT.write_text(text)
	return 0


if __name__ == "__main__":
	sys.exit(main())
