# Third-party notices

SDE for Mac includes the software and fonts below. Each is used under its own license; the license texts ship with the
packages (in the NuGet cache when you build from source) and at the links given. Packages used only to build or test
SDE (xunit, the test SDK and the like) are not shipped and are not listed.

SDE itself is MIT-licensed (see `LICENSE`). It is an unofficial port of FEMA's Substantial Damage Estimator and is not
produced or endorsed by FEMA.

## NuGet packages shipped in SDE.app

Versions are those resolved for the macOS app. Licenses are taken from each package's `.nuspec`.

### Application framework

| Package | Version | License | Project |
| --- | --- | --- | --- |
| Avalonia | 12.2.1 | MIT | https://avaloniaui.net/ |
| Avalonia.Desktop | 12.2.1 | MIT | https://avaloniaui.net/ |
| Avalonia.Native | 12.2.1 | MIT | https://avaloniaui.net/ |
| Avalonia.Skia | 12.2.1 | MIT | https://avaloniaui.net/ |
| Avalonia.HarfBuzz | 12.2.1 | MIT | https://avaloniaui.net/ |
| Avalonia.Themes.Fluent | 12.2.1 | MIT | https://avaloniaui.net/ |
| Avalonia.Controls.DataGrid | 12.1.2 | MIT | https://avaloniaui.net/ |
| Avalonia.Fonts.Inter | 12.2.1 | MIT (the Inter font inside it is SIL OFL 1.1, see below) | https://avaloniaui.net/ |
| Avalonia.Remote.Protocol | 12.2.1 | MIT | https://avaloniaui.net/ |
| Avalonia.FreeDesktop, Avalonia.FreeDesktop.AtSpi, Avalonia.X11, Avalonia.Win32 | 12.2.1 | MIT | https://avaloniaui.net/ |
| Avalonia.Angle.Windows.Natives (Windows only, pulled in by Avalonia.Win32; a build of Google's ANGLE) | 2.1.27548.20260419 | BSD-3-Clause (the package's `LICENSE` file) | https://avaloniaui.net/ |
| Avalonia.BuildServices | 12.0.0 | MIT | https://avaloniaui.net/ |
| MicroCom.Runtime | 0.11.7 | MIT | https://github.com/kekekeks/MicroCom |
| Tmds.DBus.Protocol | 0.94.1 | MIT | https://github.com/tmds/Tmds.DBus |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | https://github.com/CommunityToolkit/dotnet |

AvaloniaUI.DiagnosticsSupport (developer tools) is referenced for Debug builds only and is not part of a release build.

### Graphics and text

| Package | Version | License | Project |
| --- | --- | --- | --- |
| SkiaSharp | 3.119.4 | MIT | https://github.com/mono/SkiaSharp |
| SkiaSharp.NativeAssets.macOS (also .Linux, .Win32, .WebAssembly) | 3.119.4 | MIT | https://github.com/mono/SkiaSharp |
| HarfBuzzSharp | 8.3.1.3 | MIT | https://github.com/mono/SkiaSharp |
| HarfBuzzSharp.NativeAssets.macOS (also .Linux, .Win32, .WebAssembly) | 8.3.1.3 | MIT | https://github.com/mono/SkiaSharp |
| SixLabors.Fonts | 1.0.0 | Apache-2.0 | https://github.com/SixLabors/Fonts |
| SkiaSharp.HarfBuzz (pulled in by the map engine) | 3.119.2 | MIT | https://github.com/mono/SkiaSharp |
| Topten.RichTextKit (pulled in by the map engine) | 0.4.167 | Apache-2.0 | https://github.com/toptensoftware/richtextkit |

The SkiaSharp native library is a build of Google's Skia (BSD-3-Clause) and carries its own bundled components
(FreeType, libpng, zlib, expat and others) under their respective permissive licenses; the HarfBuzzSharp native library
is a build of HarfBuzz (MIT-style "Old MIT"). See https://github.com/mono/SkiaSharp/blob/main/external/skia/LICENSE
and https://github.com/harfbuzz/harfbuzz/blob/main/COPYING.

### Database

| Package | Version | License | Project |
| --- | --- | --- | --- |
| Microsoft.Data.Sqlite, Microsoft.Data.Sqlite.Core | 10.0.15 | MIT | https://learn.microsoft.com/dotnet/standard/data/sqlite/ |
| SQLitePCLRaw.bundle_e_sqlite3, .core, .lib.e_sqlite3, .provider.e_sqlite3 | 2.1.13 | Apache-2.0 | https://github.com/ericsink/SQLitePCL.raw |
| Dapper | 2.1.100 | Apache-2.0 | https://github.com/DapperLib/Dapper |

`libe_sqlite3` (in SQLitePCLRaw.lib.e_sqlite3) is a build of SQLite, which is in the public domain
(https://sqlite.org/copyright.html).

### Spreadsheets, documents and reports

| Package | Version | License | Project |
| --- | --- | --- | --- |
| ClosedXML | 0.105.1 | MIT | https://github.com/ClosedXML/ClosedXML |
| ClosedXML.Parser | 2.0.0 | MIT | https://github.com/ClosedXML/ClosedXML.Parser |
| ExcelNumberFormat | 1.1.0 | MIT | https://github.com/andersnm/ExcelNumberFormat |
| ExcelDataReader | 3.9.0 | MIT | https://github.com/ExcelDataReader/ExcelDataReader |
| DocumentFormat.OpenXml, DocumentFormat.OpenXml.Framework | 3.5.1 | MIT | https://github.com/dotnet/Open-XML-SDK |
| PDFsharp, PDFsharp-MigraDoc | 6.2.4 | MIT | https://docs.pdfsharp.net/ |
| RBush.Signed | 4.0.0 | MIT | https://github.com/viceroypenguin/RBush |
| Newtonsoft.Json | 13.0.4 | MIT | https://www.newtonsoft.com/json |
| QRCoder (the phone form's pairing QR code and the field worksheets' codes) | 1.9.0 | MIT | https://github.com/Shane32/QRCoder |

PDFsharp and MigraDoc are kept on 6.2.x: version 6.5 and later are licensed under the AGPL-3.0 or a commercial
license, not MIT.

### Photos

| Package | Version | License | Project |
| --- | --- | --- | --- |
| MetadataExtractor (reads the date and GPS position in photos) | 2.9.3 | Apache-2.0 | https://github.com/drewnoakes/metadata-extractor-dotnet |
| XmpCore (pulled in by MetadataExtractor) | 6.1.10.1 | BSD-3-Clause | https://github.com/drewnoakes/xmp-core-dotnet |

XmpCore's `.nuspec` has no license expression, only a link to Adobe's license for the XMP library it is ported from
(https://www.adobe.com/devnet/xmp/library/eula-xmp-library-java.html). Its README says the same BSD license applies; Adobe
publishes its XMP Toolkit SDK under BSD-3-Clause (https://github.com/adobe/XMP-Toolkit-SDK).

### AI assistant server (`SDE mcp`)

| Package | Version | License | Project |
| --- | --- | --- | --- |
| ModelContextProtocol, ModelContextProtocol.Core | 2.4.1 | Apache-2.0 | https://github.com/modelcontextprotocol/csharp-sdk |
| Microsoft.Extensions.AI.Abstractions (pulled in by ModelContextProtocol.Core) | 10.11.0 | MIT | https://github.com/dotnet/extensions |
| Microsoft.Extensions.Hosting and the Microsoft.Extensions libraries it uses (configuration, dependency injection, logging, options) | 10.0.13 | MIT | https://github.com/dotnet/runtime |

The MCP C# SDK ships no NOTICE file (none in the 2.4.1 packages). Its `LICENSE`
says some older contributions remain under the MIT license, and its `THIRD-PARTY-NOTICES.txt` lists the MIT-licensed
code it includes; both are in the repository linked above. In SDE.app the Microsoft.Extensions libraries are the copies
in the ASP.NET Core shared framework (below), whose version they match.

### Map engine (the Map page)

| Package | Version | License | Project |
| --- | --- | --- | --- |
| Mapsui | 5.2.0 | MIT | https://github.com/Mapsui/Mapsui |
| Mapsui.Avalonia12 | 5.1.0 | MIT | https://github.com/Mapsui/Mapsui |
| Mapsui.Nts | 5.2.0 | MIT | https://github.com/Mapsui/Mapsui |
| Mapsui.Rendering.Skia | 5.1.0 | MIT | https://github.com/Mapsui/Mapsui |
| Mapsui.Tiling | 5.1.0 | MIT | https://github.com/Mapsui/Mapsui |
| BruTile (map tiles for Mapsui) | 6.0.0 | Apache-2.0 | https://github.com/BruTile/BruTile |

Mapsui depends on Svg.Skia (and through it Svg.Custom, Svg.Model, ShimSkiaSharp and ExCSS) for SVG map symbols. SDE
never draws SVG symbols and leaves those packages out of SDE.app (Svg.Custom is MS-PL), so they are not shipped and not
listed here. BruTile's `.nuspec` names its license file rather than an expression; the file is the Apache License 2.0.

### Maps and GIS (Sde.Gis)

| Package | Version | License | Project |
| --- | --- | --- | --- |
| NetTopologySuite (geometry and spatial operations) | 2.6.0 | BSD-3-Clause | https://github.com/NetTopologySuite/NetTopologySuite |
| NetTopologySuite.Features (pulled in by the two readers below) | 2.2.0 | BSD-3-Clause | https://github.com/NetTopologySuite/NetTopologySuite.Features |
| NetTopologySuite.IO.Esri.Shapefile (reads and writes Shapefiles) | 1.2.0 | BSD-3-Clause | https://github.com/NetTopologySuite/NetTopologySuite.IO.Esri |
| NetTopologySuite.IO.GeoJSON4STJ (reads and writes GeoJSON) | 4.0.0 | BSD-3-Clause | https://github.com/NetTopologySuite/NetTopologySuite.IO.GeoJSON |
| BitMiracle.LibTiff.NET (reads GeoTIFF grids) | 2.4.660 | BSD-3-Clause ("New BSD") | https://bitmiracle.com/libtiff/ |

NetTopologySuite.IO.Esri.Shapefile is used rather than NetTopologySuite.IO.ShapeFile, which is LGPL. BitMiracle.LibTiff.NET's
`.nuspec` has no license expression, only a link to its license (https://bitmiracle.github.io/libtiff.net/help/articles/license.html),
which is the three-clause BSD license; LibTiff.NET is based in part on LibTIFF (Copyright (c) 1988-1997 Sam Leffler, Copyright
(c) 1991-1997 Silicon Graphics, Inc.) and on the Independent JPEG Group's software, under their own permissive licenses.

SDE converts coordinates with its own code (EPSG Guidance Note 7-2's formulas), not a projection library. The parameters of
the State Plane, UTM and Albers coordinate systems it knows by EPSG code (`src/Sde.Gis/Projections/EpsgUs.csv`) are taken
from the EPSG Geodetic Parameter Dataset, version v12.029 (2025-10-02), as copied into PROJ's proj.db. The EPSG Dataset is
owned by the International Association of Oil and Gas Producers (IOGP) and is used, copied and distributed here under the
EPSG Dataset Terms of Use (https://epsg.org/terms-of-use.html), which apply to anyone you pass it on to. Its data is
provided "as is", without warranty of any kind, and neither IOGP nor its members accept liability for any use of it. The
only changes made are those the terms permit: angles are written in decimal degrees and false eastings and northings in
metres. SDE is free; nothing is charged for the dataset.

### Microsoft libraries pulled in by the packages above

| Package | Version | License | Project |
| --- | --- | --- | --- |
| Microsoft.Extensions.DependencyInjection.Abstractions | 10.0.13 | MIT | https://github.com/dotnet/runtime |
| Microsoft.Extensions.Logging.Abstractions | 10.0.13 | MIT | https://github.com/dotnet/runtime |
| Microsoft.IO.RecyclableMemoryStream | 3.0.1 | MIT | https://github.com/microsoft/Microsoft.IO.RecyclableMemoryStream |
| Microsoft.Win32.SystemEvents | 6.0.0 | MIT | https://github.com/dotnet/runtime |
| System.Drawing.Common | 6.0.0 | MIT | https://github.com/dotnet/runtime |
| System.IO.Packaging | 10.0.2 | MIT | https://github.com/dotnet/runtime |
| System.Security.Cryptography.Pkcs | 8.0.2 | MIT | https://github.com/dotnet/runtime |

SDE is published self-contained, so the .NET runtime (MIT, https://github.com/dotnet/runtime) travels inside the app,
together with the ASP.NET Core shared framework (MIT, https://github.com/dotnet/aspnetcore), whose Kestrel web server
runs the phone form.

## Web libraries

| Library | Version | License | Project |
| --- | --- | --- | --- |
| Leaflet, inlined into the web maps SDE writes (Share a web map) | 1.9.4 | BSD-2-Clause; Copyright (c) 2010-2023 Volodymyr Agafonkin, Copyright (c) 2010-2011 CloudMade | https://leafletjs.com/ |

Each web map folder also contains Leaflet's license as `LICENSE-Leaflet.txt`.

## Fonts

| Font | License | Source |
| --- | --- | --- |
| Public Sans (Regular, Italic, SemiBold, Bold, Bold Italic), embedded in the PDF reports | SIL Open Font License 1.1; Copyright 2015 The Public Sans Project Authors | https://github.com/uswds/public-sans |
| Inter, the app's interface font (inside Avalonia.Fonts.Inter) | SIL Open Font License 1.1; Copyright The Inter Project Authors | https://github.com/rsms/inter |

Public Sans is a modified version of Libre Franklin (also OFL 1.1) by the U.S. General Services Administration. The
full license text is in `src/Sde.Reports/Fonts/OFL.txt` and `src/Sde.Reports/Fonts/LICENSE-PublicSans.md`, and is
reproduced at https://openfontlicense.org/open-font-license-official-text/. The fonts are used unmodified and are not
sold on their own.

## Icons

| Icons | License | Source |
| --- | --- | --- |
| Phosphor Icons, "regular" weight (about 90 icons, from @phosphor-icons/core 2.1.1) | MIT; Copyright (c) 2023 Phosphor Icons | https://github.com/phosphor-icons/core |

The icons' path data is copied, unmodified, into `src/Sde.App/Styles/Icons.axaml`. The MIT license's text:

> Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
> documentation files (the "Software"), to deal in the Software without restriction, including without limitation the
> rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit
> persons to whom the Software is furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
> Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE
> WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
> COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
> OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## Embedded web map

| Library | Version | License | Source |
| --- | --- | --- | --- |
| MapLibre GL JS (`maplibre-gl.js`, `maplibre-gl.css`) | 5.3.0 | BSD-3-Clause | https://github.com/maplibre/maplibre-gl-js |

Bundled in `src/Sde.App/Maps/Web/` alongside its full license text (`LICENSE-maplibre-gl.txt`) and served locally to macOS's `WKWebView` over loopback when the Interactive Map view is active.

## mdbtools (separate programs)

| Program | License | Source |
| --- | --- | --- |
| `mdb-export`, `mdb-tables` (mdbtools 1.0.1) | GPL-2.0-or-later (the `libmdb` library is LGPL-2.0-or-later) | https://github.com/mdbtools/mdbtools/releases/tag/v1.0.1 |

SDE reads FEMA's Microsoft Access (`.mdb`) database by running these two command-line programs. They are shipped as
separate executables in `SDE.app/Contents/MacOS/mdbtools/`, next to a copy of mdbtools' `COPYING` file. SDE does not link
against them, and SDE's own code is not a derivative of them; the two are connected only by SDE starting the programs
and reading their text output. The GPL applies to those programs, not to the rest of SDE.

The complete corresponding source for the shipped programs is the mdbtools 1.0.1 source at the link above (the
`mdbtools-1.0.1.tar.gz` archive on that release page), together with the build script in this repository
(`tools/packaging/build_mdbtools.sh`) that was used to produce them. You may copy, modify and redistribute them under the
terms of the GPL: https://www.gnu.org/licenses/old-licenses/gpl-2.0.html.

The build uses mdbtools' own replacement for GLib (`--disable-glib`, part of the same source) and links `libmdb`
statically, so no other third-party library is linked into the two programs. They use only macOS's own `libiconv`
and `libSystem`.

## Quick start video (not part of SDE.app)

The quick start video in the README uses music and recorded sounds that their authors released under CC0 1.0, so they are in the
public domain and need no attribution. They are credited here all the same.

| Item | Author | License | Source |
| --- | --- | --- | --- |
| Music: "Chill lofi inspired" | omfgdude | CC0 1.0 | https://opengameart.org/content/chill-lofi-inspired |
| Mouse Click (Small) | G.M_Isaac | CC0 1.0 | https://freesound.org/people/G.M_Isaac/sounds/860090/ |
| Fast whoosh, bamboo swoosh through air, version 1 | zapsplat.com | CC0 1.0 | https://freesound.org/people/zapsplat.com/sounds/719636/ |
| Pop 9 | D.S.G. | CC0 1.0 | https://freesound.org/people/D.S.G./sounds/328119/ |
| soft-hit.wav | Krokulator | CC0 1.0 | https://freesound.org/people/Krokulator/sounds/653910/ |
| Lock.wav | Plutoniumisotop | CC0 1.0 | https://freesound.org/people/Plutoniumisotop/sounds/371190/ |
| G4 soft - kalimba | hollandm | CC0 1.0 | https://freesound.org/people/hollandm/sounds/691805/ |

Its text is set in Public Sans (see Fonts above), and its screenshots are the ones in `docs/screenshots/`.
