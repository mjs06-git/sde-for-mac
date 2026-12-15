# Step 4 test report: does the Mac SDE work?

On 2026-12-15 (v4.0.3), 3,067 automated tests passed on macOS (Apple Silicon, .NET 10.0.402) with the answer key
installed, and every answer-key test ran and passed. One was skipped (GDAL's GeoPackage validator) and none failed.
"v4.0.3" below has the details.

On 2026-12-14 (v4.0.2), 3,059 automated tests passed on macOS (Apple Silicon, .NET 10.0.402) with the answer key
installed, and every answer-key test ran and passed. One was skipped (GDAL's GeoPackage validator) and none failed.
"v4.0.2" below has the details.

On 2026-12-14 (v4.0.1), 3,042 automated tests passed on macOS (Apple Silicon, .NET 10.0.402) with the answer key
installed, and every answer-key test ran and passed. One was skipped (GDAL's GeoPackage validator) and one list test
failed intermittently because of how it picked its row, not because of the app; it was fixed before the release.
"v4.0.1" below has the details and the speed benchmarks beside the 4.0 baselines.

On 2026-12-01 (v3.5 plus PRs 49-70), 1,857 automated tests passed on macOS (Apple Silicon, .NET 10.0.402) with the
answer key installed: Core 451, App (UI) 505, Interop 336, Gis 211, Field 162, Reports 109 and Mcp 83. One was
skipped: the GeoPackage check needs GDAL's validator. Every answer-key test ran and passed. Releases now also run
`tools/packaging/smoke_app.sh` on the built apps: the signature verifies, the bundled `sde` calculates RanchFlood at
75.0 %, the bundled mdbtools read FEMA's empty database, and the app starts on a scratch database and stays up for
20 seconds with no unhandled exception.

On 2026-11-11 (v3.5), 1,744 automated tests passed on Linux (a cloud container, .NET 10.0.404). 36 were skipped: 34
compare against FEMA's SDE 3.0 and need its installer, one GeoPackage check needs QGIS, and one photo test needs
macOS (HEIC conversion). Three failed for reasons that
belong to the container, not the code (see "v3.5" below). The answer-key tests last passed on macOS with v3.0 and
nothing in v3.5 changes the calculation, the seed data or the exchange formats, but they should be run on a Mac with
the answer key before 3.5 is tagged.

On 2026-10-28 (v3.0), 1,232 automated tests passed with none skipped on macOS with the answer key installed:
Core 339, Interop 234, App (UI) 283, Gis 187, Reports 86, Mcp 57 and Field 46. The "v3.0: the redesign" section
describes the changes. Earlier results and observations are retained below as a historical record.

On 2026-10-20 (v2.0), `dotnet test Sde.sln` took about two minutes on Linux (Ubuntu 24.04): 577 tests passed and 34
were skipped. The skipped tests compare against FEMA's SDE 3.0 and require its installer (`tools/answer-key/setup.sh`).
They had last passed on macOS with v1.5, so the v2.0 record called for a full Mac run with the answer key before
release; the v3.0 run above subsequently included it. v1.0 had 175 tests and v1.5 had 237; the sections below describe
what v1.5 and v2.0 added.
FEMA's own software running on Windows has not been checked, because none was available; `docs/windows-crosscheck/`
is ready for whoever has it.

## What was checked, against what

| Question | Checked against | Result |
|---|---|---|
| Is the damage math FEMA's? | FEMA's decompiled engine, compiled unchanged, on 31,500 residential and 10,368 non-residential configurations, plus edge cases | Identical: every output, to the last decimal |
| Does it match what FEMA's program displayed? | Screenshots of SDE 3.0 in FEMA's manual (P-784, Aug 2017) | Matches all three worked examples (below) |
| Do the manual's stated rules hold? | Manual §3.11, §3.11.2, §8.4 | Yes, with one clarification (below) |
| Can it read a real FEMA database? | FEMA's empty `SDEDatabase.mdb`, filled with Jackcess | Reads back field for field, then imports with results and photos |
| Are files exchanged with FEMA's SDE in its format? | FEMA's export models (key order, types), byte format | Yes (Step 2 tests); actual import into Windows SDE still to do |
| Do the reports print? | Text extracted from every report PDF, with and without photos | Yes; photos now print upright and print-sized |
| Do spreadsheets, maps and the other import/export tools work? | The original screens' behavior; FEMA's Excel headers | Yes, with the original's bugs fixed (see PORTING-NOTES) |
| Does the app work as a user would use it? | The real window rendered off-screen, every page and step; the packaged `SDE.app` driven through macOS accessibility | Yes |
| Is it usable with VoiceOver? | Every visible input checked for an accessible name | Yes, after fixing (below) |
| Is it fast enough for a community-wide event? | 1,000, 10,000 and 50,000 assessments; benchmarks of the calculation, quality checks and database | Yes (below, and "v4.0" for the baselines) |

## FEMA's manual as answer key (`tests/Sde.Tests/Calculation/ManualExamplesTests.cs`)

The manual has no numbered worked examples, but its screenshots of SDE 3.0 show real inputs and outputs:

| Example | FEMA's screen | Mac |
|---|---|---|
| Fig. 3-37, residential Element Percentages tab: 12 element shares; replacement cost $324,000; damage of 100 / 5 / 10 / 20 % | 24 element costs and damage values; Computed Damages **$26,179.20** | Every value to the cent |
| Figs. 3-34 and 3-38, Cost and Output Summary tabs: $135.00 × 2,000 sq ft × 1.00; adjusted tax value $137,268 | Cost $270,000.00; Computed Damages $580.50; **0.4 %, Not Substantially Damaged**; Repair/Reconstruction 0.2 % | Identical |
| Fig. 3-43, non-residential Element Percentages tab: 1-story Mini-Warehouse | Shares 13 / 29 / 8 / 11 / 6 / 23 / 10 % | Identical, from the shipped tables |

The two residential screenshots predate the tables shipped in SDE 3.0.0 (April 2018):
- Fig. 3-37's twelve shares are not a row of the shipped `Residential.json`.
- Fig. 3-34 shows "4 - Average Condition" at 0.0 %, but the shipped table gives 24.2 % for every residence. FEMA's own
  `LookupService.GetDepreciationValues` reads the same row.

FEMA's screen only fills the percentage when the rating is changed and otherwise shows the stored value, so the
screenshots show older stored data, not a different calculation. Those two examples are therefore replayed with the
values the screenshots display.

**Rules the manual states, as tested:**
- **"Data Entry Incomplete … most likely the square footage, base cost, or the depreciation rate."**
  - FEMA's Cost tab sends a blank as 0, so missing square footage or base cost gives Data Entry Incomplete, as stated.
    This holds unless cost adjustments alone give the building a value; that is FEMA's behavior, and the port keeps it.
  - A blank depreciation counts as 0 %. It still gives a percentage, on the undepreciated value, and the validator
    reports it as required data.
- **Damage Undetermined:** 0 % in reports and exports, and fewer required fields.
- **Tax factor 1.43 raises the value by 43 %:** yes.
- **50 % or more is Substantially Damaged:** exactly 50.0 % is. A value of 49.999 % displays as 50.0 % but is not,
  because the determination uses the unrounded ratio, as in FEMA's engine.
- **Field Workbook §8.4, appraisal plus contractor estimate** (base cost $1, depreciation "Other" = 1): a valid
  assessment with no required data missing.

## A populated FEMA database (`tests/Sde.Tests/Data/MdbImportTests.cs`)

FEMA ships `SDEDatabase.mdb` empty. `tools/mdb-fixture` writes 4 structures into a copy of it with Jackcess, the
standard Java library for Access files (Apache-2.0, checksums verified, test tooling only):
- photos, a shape, and custom fields;
- a re-inspection, a non-residential building, a damage-undetermined case, and a structure with no assessment;
- text with quotes, commas, line breaks and accents.

Reading it back through mdbtools gives the source data exactly, across every column type, including mdbtools' odd GUID
format. Importing it recalculates to the same results and copies the photos.

Two things this turned up:
1. **Column defaults.** FEMA's schema gives several columns a default of 0. Jet keeps an explicit NULL, but Jackcess
   substituted the default. Fixed in the fixture writer; the reader was right.
2. **mdbtools reads an empty string as NULL**, in Text and Memo columns alike (mdb-export and mdb-json). An `.mdb` import
   cannot tell `""` from NULL. FEMA's code treats the two the same and Export.json allows null, so this has no
   practical effect; it is documented in the test.

## The app

**Off-screen UI tests (`tests/Sde.App.Tests`, 26 tests).** They render the real window and drive it through the
app's commands:
- every page and every assessment step, in light and dark mode, with no binding errors;
- editing, autosave, switching building type, photos (including iPhone HEIC → JPEG), shapes;
- every report;
- Excel, map, coordinates, Enterprise Import, SDE 2.x import, and settings files.

**Accessibility.** Driving the packaged `SDE.app` through macOS accessibility found that inputs had **no accessible
names**:
- the sidebar read "Avalonia.Controls.StackPanel";
- the fields were unlabeled, so VoiceOver could not say what a box was for.

Fixed for every field, row and button, including the text box inside number and date fields, which is the element
macOS exposes. `AccessibilityTests` now fails if any visible input lacks a name; a mutation check confirmed it catches
the gap.

**Packaged app run-through** (`out/osx-arm64/SDE.app` on a scratch database, controlled in the background):
- launched and opened a new non-residential structure;
- typed the address and year;
- moved by Tab and chose drop-down values by keyboard;
- watched the title, step status and "Needs attention" list update live;
- the values were in the database through autosave.

The **Intel build** (`out/osx-x64/SDE.app`) was launched under Rosetta ("X86-64 (translated)") on a copy of the sample
database and showed the three structures with their results. An Intel Mac itself has not been tried.

The run stopped early, once macOS reported SDE as the frontmost app, to avoid fighting the user's input. Report
saving through the macOS save panel and the **File/View menus** were therefore not exercised. The menus only appear
once the window is activated, which a background run never does: **check them by hand.**

**Scale** (1,000 assessments, M-series Mac):

| Operation | Time |
|---|---|
| Structures list load / search / open an assessment | 42 ms / 9 ms / 102 ms |
| One edit, including recalculation | 1 ms |
| Export to SDE folder (10.7 MB Export.json) / import into a new database | 0.2 s / 0.9 s |
| Excel export | 0.9 s |
| Summary report, 200 pages without photos (810 KB) | 1.0 s |
| Percent-damaged list, 1,000 rows | 0.25 s |

## v1.5: Accela import and the submission folder

These checks use synthetic exports, not a real Accela export. The Accela importer was generalized in v2.0 into Source Import with import profiles (see `docs/PORTING-NOTES.md`). The fixtures are in `tests/fixtures/accela/`: one with a row
per inspection, and the same inspections as a checklist with a row per item, including RanchFlood and a checklist
item answered twice.

| Question | Checked against | Result |
|---|---|---|
| Does an inspection entered through Accela calculate like one typed in? | RanchFlood (`tests/cases/ranch-flood.json`) built by hand vs. the same building as an Accela row (`SourceImportTests`) | Same structure fields, element costs, ACV, damages, 75.0 %, Substantially Damaged. RanchFlood's garage and shed aren't in Accela, so both sides leave them out |
| Do Accela's own value and repair figures work? | Market value $200,000 and contractor's estimate $110,000 with bases 391/394 | Exactly 55.0 %, Substantially Damaged |
| Can the import set a value FEMA's engine rejects? | Every residence × foundation, every superstructure, roof, exterior, HVAC, condition, cause and reason, and every non-residential stories × use × condition FEMA allows | All calculate; none is a problem row |
| Is a re-import safe? | Import, edit in SDE, change one cell and blank another in Accela, import again | Only the changed field updates; the SDE edit stays; the blank clears nothing; the same file twice writes nothing (LastUpdate unchanged) |
| Do checklist exports give the same assessments? | The checklist fixture vs. the wide one | Same statuses and results; the later of two answers is used, with a warning |
| Do 1.0 and 1.5 share a database? | The released 1.0 `sde` tool (built from tag `v1.0`) on a 1.5 database with links, and 1.5 opening a 1.0 database | 1.0 opens, lists and exports; 1.5 adds the table and nothing else changes; deleting a linked assessment the way 1.0 does works |
| Is the FEMA package unchanged by links? | Export.json bytes with and without a link | Identical |
| Is the submission folder complete and usable? | `SubmissionFolderTests`; `SDE_1` imported into a fresh database | Reports named by record, both lists, `SDE_1` (same results after import), `results.csv` agreeing with the reports; incomplete left out; canceling leaves nothing |
| Does the app do it all? | `SourceImportUiTests`, `SubmissionUiTests`, `AccessibilityTests` | Map → match → preview → import → review → submission folder, with every new input named |

**End to end outside the tests** (a script against the projects): import the wide fixture into a new database (3 new
structures at 75.0 / 59.3 / 41.6 %, 1 row without a record ID refused), import again (all unchanged), write a
submission folder, and import its `SDE_1` with the **1.0** `sde` tool into another new database: the same three
results.

**Packaged 1.5.0 apps**, launched in the background on a copy of that database: the arm64 build and the Intel build
under Rosetta both open and list the three Accela structures with their record IDs and the source filter.

## v2.0: importing inspections or parcels from any source

v1.5's Accela import became one vendor-neutral importer (`docs/IMPORTING.md`). The checks use synthetic files in
`tests/fixtures/import/` (a spreadsheet of inspections, an assessor roll and an Accela-style report, all in a made-up
"Exampleville") and the v1.5 fixtures.

| Question | Checked against | Result |
|---|---|---|
| Do v1.5 profiles still work? | A v1.5-shaped profile JSON (`SourceMatchingTests`); v1.5's "Accela Profiles" folder (`SourceImportUiTests`) | Loads with no warnings as Inspections from "Accela", matching by record ID; the folder is copied once to "Import Profiles" and left in place |
| Do the examples fit their files? | "Generic inspections", "County parcels", "Accela (example)" on their fixtures | No mapping problems (the generic one asks about the building value first), every row importable |
| Can a parcel list create and update structures? | The assessor roll imported, re-imported unchanged, then with one cell changed (`SourceImportModesTests`) | 4 structures linked in StructureLink; the same file writes nothing; only the changed field updates and an edit made in SDE stays |
| Are new records matched without guessing? | Parcel numbers written differently, two structures with one parcel, an address shared by two parcels, leading zeros, units, suffix spellings | One match links or attaches; several are shown as Ambiguous with the structures listed and nothing imported |
| Is the building value the building only (Flag 4)? | A value column used with Adj. Tax Assessed Value | Refused with a plain-English mapping problem until confirmed; the page asks, and the answer is kept in the profile |
| Are Final assessments left alone? | An update to a Final assessment, in the preview and made Final between preview and import | "Final, won't change" in the preview; skipped by the store and reported in the result |
| Is each import one history batch? | Edit history after importing inspections and structures | One batch, an "Imported from <file>" event per assessment or structure, field changes on updates |
| Does the app do it all? | `SourceImportUiTests`, `AccessibilityTests` | Parcels as structures, then inspections by address with the building-value question and an ambiguous row; every input named in both modes |

## v2.0: the rest

| Area | Tests | What they establish |
|---|---|---|
| Compatibility | `CompatibilityTests`, `ExternalLinkTests`, `HistoryTests.MacTables_NeverReachTheExport`, `FieldDataTests` | With every Mac-only table filled in, Export.json is byte-identical; v1.5's hard delete still works in a 2.0 database (the Mac-only rows cascade); reopening a 2.0 database changes nothing; photo reordering keeps the export's shape |
| Edit history and locks | `HistoryTests` | Who changed what, merged edits within 10 minutes, batches never merged; Final refuses changes but allows unchanged saves; reopening needs a reason; edits by an older version are detected; imports are one batch and skip Final |
| Recently deleted and backups | `TrashAndBackupTests`, `DataSafetyUiTests` | Soft delete with FEMA's Active flag hides rows everywhere; restore brings back what was deleted together; purge after 30 days with a test clock removes rows and photo files; imports replace trashed rows with the same IDs; backups keep 14, restore backs up first |
| Changing many at once | `BulkTests`, `ListPowerUiTests` | Bulk edit follows the editor's rules, skips Final, reverts except values changed since; search and replace changes only the match (FEMA lowercased the rest); copy-from never copies location, owner or damage |
| The list | `ListPowerUiTests`, `KeyboardTests` | Sorting is the report order; filters and saved views are remembered per database; the keyboard shortcuts work through the window's key bindings |
| Field data | `FieldDataTests`, `FieldDataUiTests`, `OnlineClientTests`, `PhotoTests`, `XlsAndDbfTests` | Photo order is report order; EXIF date and GPS offered, never applied silently; online look-ups use fixtures (no network in tests); depth suggestions block Final until accepted; .xls and .dbf read like .xlsx |
| Outputs | `MapDashboardUiTests`, `GisExportTests` (with `ogrinfo`), `EventSummaryReportTests`, `LetterTests`, `SiDeterminationReportTests`, `ImprovementCalculatorTests`, `CumulativeDamageTests`, `OutputsUiTests` | GeoPackage opens in GDAL; letters merge placeholders split across runs; SI and cumulative arithmetic at the thresholds; appeal what-ifs equal the engine; FEMA's percent and determination never change |
| Phone form | `Sde.Field.Tests` (real Kestrel on loopback) | Pairing by one-time token and PIN with lockout, cookie and CSRF header required, wrong Host refused, only private addresses served, uploads capped and type-checked, changes saved through the editor with Via Phone, and 20 phones saving fields and 1 MB photos at once with nothing lost or mixed up (`LoadTests`) |
| Help | `HelpUiTests` | Every field has help with a manual page; the excerpt PDF is written; the sample database is marked and warns before exporting |
| Accessibility | `AccessibilityTests` and a check in each new UI test | Every input on every new page and sheet has an accessible name |

## v3.0: the redesign
3.0 changes the look, the copy and where things are, not the calculation or the files, so the engine, import and
report tests ran unchanged and all pass. The UI tests were updated for the new layout and add:
- **The source list and toolbar**: smart groups filter the list and the title follows them; events in the sidebar
  scope the list; the sidebar hides and shows; ⌘1 to ⌘8 reach every page and Settings has none.
- **Contrast**: both themes and eight Mac accent colors (blue, purple, pink, red, orange, yellow, green, graphite)
  give text at 4.5:1 or better on the accent, in the sidebar and on selected rows.
- **The anti-slop guard** (`StyleGuardTests`): no pill or KPI classes, no all-caps labels, empty states of 60
  characters or fewer and no text over 200 characters in the views, on top of the existing bans on color and font
  literals.
- **Every screen in light and dark** with no binding errors; the result dots, threshold bar and legend recolor with
  the theme.

The packaged app (arm64, and x64 under Rosetta) was opened on a new database and checked by eye.

## v3.5: the new look and fifteen additions
3.5 changes the look and adds features; it does not change the calculation, FEMA's tables or the exchange formats.
The engine, import and report tests ran unchanged and pass.

| Project | Passed | Skipped | Failed |
|---|---|---|---|
| Sde.Tests (calculation, data, command line) | 395 | 34 (answer key) | 1 |
| Sde.App.Tests (the app, rendered off-screen) | 464 | 1 (needs macOS) | 2 |
| Sde.Interop.Tests | 332 | 0 | 0 |
| Sde.Gis.Tests | 209 | 1 (needs QGIS) | 0 |
| Sde.Field.Tests (phone form) | 158 | 0 | 0 |
| Sde.Reports.Tests | 104 | 0 | 0 |
| Sde.Mcp.Tests (AI assistant server) | 82 | 0 | 0 |

The three failures are not caused by 3.5 and also fail on the 3.0 code in the same container:
- `ReviewFixTests.Import_APhotoThatCantBeCopied_IsAWarning_NotAFailure` makes a photo unreadable, which has no effect
  when the tests run as root, as they do in the container.
- `MapToolsTests.FiftyThousandPolygons_PanQuickly` and `MapEditTests.FiftyThousandPolygons_EditQuickly` time 50,000
  polygons against a limit set for a Mac; the shared container is slower.

What the 3.5 tests add:
- **The look**: every text color at 4.5:1 or better in light and dark, and again with Increase Contrast (7:1 for
  primary text); the phone form and the reports use the same brand colors as the app (`BrandAgreementTests`); no
  text clipped by its control at either density (`FitTests`, also run with `SDE_TEST_COMPACT=1`); every sheet has
  exactly one footer (`SheetTests`); every animation sits behind Reduce Motion (`MotionTests`).
- **The keyboard and VoiceOver**: every tab stop on every page and the new sheets has a name; Tab follows reading
  order and never gets stuck; Tab stays inside a sheet or the palette and Esc closes them.
- **Each addition**: tags, merging duplicates (every related row follows the kept structure, and undo restores both
  structures exactly), the case file and its PDF, the agenda and its calendar file, Export This List (rows, columns
  and real numbers), pinned and recent structures, the remembered layout, the map's clusters, heat map and water
  surface (including prints), What's New, Check for Updates (against faked GitHub answers, and nothing calls it at
  start-up), drops on the window, the date field, several buildings from one imported record, the phone form's new
  steps (with security tests for each new endpoint), stored flood lookups and high-water marks, and the new
  assistant tools and `sde` commands.

**Opening a 3.5 database in 3.0.** A database made by 3.5, with rows in every new table (tags, a flood lookup, a set
of high-water marks) and a pinned structure, was opened with the 3.0 `sde` tool built from the 3.0 release commit.
`info`, `list` and `show` worked, and the file was byte-for-byte the same afterwards: 3.0 leaves a newer database's
tables alone.

**Online services** were checked live on 2026-11-11 (`docs/ONLINE-SERVICES.md`). Two differences were found and fixed:
USGS now sends event types and statuses as numbers, and FEMA's flood layer sometimes sends `<Null>` for a blank
subtype.

**Screenshots** in `docs/screenshots` were rendered off-screen on Linux with the bundled typeface. They match the app
closely, but a refresh on a Mac is the final reference.

## v4.0: speed baselines before the speed work
v4.0 set out to speed up recalculation, the quality checks and list refreshes. These numbers were taken on 2026-12-10,
before any of that work, so each change could be measured against them ("v4.0.1" below has them again). `tests/Sde.Benchmarks` (BenchmarkDotNet 0.15.8)
runs them from the repository root:

```bash
dotnet run -c Release --project tests/Sde.Benchmarks -- --filter '*'
```

The full run takes about 5 minutes; `--job Dry` runs each benchmark once, in about a minute, to check they still work.
The databases come from `Community.Populate` (`tests/Sde.TestSupport`): copies of the sample ranch, each with its own
seeded IDs, street number, parcel number, flood elevation and place on a grid about 30 m apart, the same on every run.

Measured on an Apple M3 Max (14 cores, 36 GB), macOS 27.2.1, .NET 10.0.13, BenchmarkDotNet's default job. Other test
runs were using the Mac at the same time (load average 8 to 10), but every result's error margin is under 2 % of its
mean. Compare future runs on the same Mac, and treat a difference of a few percent as noise.

| Benchmark | What it measures | Mean | Allocated |
|---|---|---|---|
| `CalculationBenchmarks.RecalculateOne` | `AssessmentCalculator.Recalculate`, one assessment (every edit) | 7.07 µs | 18 KB |
| `CalculationBenchmarks.Recalculate1000` | The same for 1,000 assessments in a row | 9.94 ms | 17.6 MB |
| `QualityBenchmarks.CheckWithStatus` (1,000) | Every quality check, 1,000 assessments | 26.8 ms | 43.1 MB |
| `QualityBenchmarks.CheckWithStatus` (10,000) | Every quality check, 10,000 assessments | 493 ms | 523 MB |
| `StoreBenchmarks.ListStructures` | The Structures list, 10,000-structure database | 53.3 ms | 14.1 MB |
| `StoreBenchmarks.LoadAllAssessments` | Every assessment in full, 10,000-structure database | 1,096 ms | 250 MB |
| `DepthBenchmarks.EstimateOne` | `HighWaterMarks.Estimate` for one structure from 500 marks | 23.4 µs | 33 KB |
| `DepthBenchmarks.Estimate10000WithIndex` | A mark index over 500 marks, then 10,000 estimates | 162 ms | 285 MB |
| `RouteBenchmarks.Plan` (500) | `RouteOrder.Plan`, 500 scattered stops | 3.04 ms | 1.9 MB |
| `RouteBenchmarks.Plan` (2,000) | `RouteOrder.Plan`, 2,000 scattered stops | 63.3 ms | 30.6 MB |

Ten times the assessments makes the quality checks 18 times slower, and loading 10,000 assessments in full takes over
a second.

### Scale tests
`tests/Sde.App.Tests/ScaleTests.cs` drives the real window off-screen, on the same Mac:

| Structures | Whole test | List load | Search | Open an assessment |
|---|---|---|---|---|
| 1,000 | 1 s | 212 ms | 10 ms | 250 ms |
| 10,000 | 12 s | 830 ms | 40 ms | 571 ms |
| 50,000 | 56 s | 1,251 ms | 52 ms | 476 ms |

Most of each test's time goes to filling the database. The 50,000 test is marked `Category=Slow` and CI runs
`--filter "Category!=Slow"`, so it runs only locally.

### New tests
- `FieldRulesTests`: the resets that follow a change of structure type, stories, cause of damage and condition rating,
  a depreciation entered by hand surviving, and `FieldRules.Apply` setting values in order and reporting unknown keys.
- `DefaultValuesTests`: each "Enter Default Data" value parsed onto a new structure and assessment; text that isn't a
  value is skipped, and the geographic adjustment keeps its decimals.
- `JetScalingTests`: half-to-even rounding at every midpoint used (scales 0, 1, 2, 4 and 6, negatives, 49.95 % to
  50.0 %), padding to the scale, numbers stored as text, and `TryParse` on dollars, thousands and junk.
- `AssessmentDiffTests`: what counts as a change (scale, blank text and calculated results don't), and the key and text
  of field, element, adjustment and photo changes.
- `TwoWritersTests`: two `SdeStore`s on one database file saving at once, 50 rounds each. Every save gets its own
  version and sequence number, a save over a stale version is refused (0 to 10 times per writer in eight runs), the last successful
  save is the one stored, and each change watcher reports the other writer's saves and not its own.

### Coverage floor
Merged line coverage, counting a line as covered when any test project covers it, was 91.72 %
(24,408 of 26,612 lines) before these tests. CI now fails below 91 % (`tools/coverage_floor.py`). Sde.App.Tests writes
no coverage report, so the app project's own code is not in the figure.

## v4.0.1: the audit fixes
4.0.1 fixes problems found in an audit of 4.0.0 (PRs 126 to 134). It changes neither the calculation nor the database,
but two fixes touch how results are classified against a database's own thresholds, so the answer-key tests ran again.
They need FEMA's installer unpacked by `tools/answer-key/setup.sh`; its `extracted/`, `decomp/` and
`reference/OriginalCalc/` folders were copied into the checkout's ignored folders for this run, and all 34 ran and
passed. The run was of PRs 126 to 132 together; PR 133 came after it.

| Project | Passed | Skipped | Failed |
|---|---|---|---|
| Sde.Tests (calculation, data, command line, answer key) | 1,225 | 0 | 0 |
| Sde.App.Tests (the app, rendered off-screen) | 749 | 0 | 1 |
| Sde.Interop.Tests | 435 | 0 | 0 |
| Sde.Gis.Tests | 222 | 1 (needs GDAL) | 0 |
| Sde.Field.Tests (phone form) | 195 | 0 | 0 |
| Sde.Reports.Tests | 128 | 0 | 0 |
| Sde.Mcp.Tests (AI assistant server) | 88 | 0 | 0 |

The run included the `Category=Slow` tests (the 50,000-structure scale test), and the timed tests passed on their first
run. The one failure, `ListPowerUiTests.CheckedTotals_FollowAnEditToTheCheckedRows_AndASwapToOthersOfTheSameCount`,
also failed in a second full run and once in three runs of its class alone. Each time, the assessment it checked
already showed "Actual cash value $0 · Damages $0", so doubling its base cost left the text the same and
`Assert.NotEqual` failed. The test now picks assessments that have a value and damage, each a different value, and
passed five runs in a row; the totals themselves follow the edit.

### Speed against the 4.0 baselines
`tests/Sde.Benchmarks` ran again on 2026-12-14 on the same Mac (Apple M3 Max, 14 cores, 36 GB, macOS 27.2.1,
.NET 10.0.13). No other test runs were using it; the load average was 4 to 5 from the desktop apps that were open.
Every result's error margin is 2 % of its mean or less.

| Benchmark | 2026-12-10 | 4.0.1 | Allocated (4.0.1) |
|---|---|---|---|
| `CalculationBenchmarks.RecalculateOne` | 7.07 µs | 6.82 µs | 18 KB |
| `CalculationBenchmarks.Recalculate1000` | 9.94 ms | 9.04 ms | 17.6 MB |
| `QualityBenchmarks.CheckWithStatus` (1,000) | 26.8 ms | 27.4 ms | 43.8 MB |
| `QualityBenchmarks.CheckWithStatus` (10,000) | 493 ms | 484 ms | 529 MB |
| `StoreBenchmarks.ListStructures` | 53.3 ms | 50.5 ms | 14.1 MB |
| `StoreBenchmarks.LoadAllAssessments` | 1,096 ms | 1,075 ms | 250 MB |
| `DepthBenchmarks.EstimateOne` | 23.4 µs | 21.9 µs | 33 KB |
| `DepthBenchmarks.Estimate10000WithIndex` | 162 ms | 160 ms | 285 MB |
| `RouteBenchmarks.Plan` (500) | 3.04 ms | 16.5 ms | 1.9 MB |
| `RouteBenchmarks.Plan` (2,000) | 63.3 ms | 1,362 ms | 30.6 MB |

All but route planning are within 10 % of the baseline. Route planning is slower because 4.0 added an Or-opt pass
(PR 88, merged after the baselines were taken), which made a 500-stop route 2.1 % shorter. Up to 2,000 stops it runs
to the end, so 2,000 scattered stops take 1.4 s. Above 2,000 the app's 2-second limit now holds: 40,000 stops took
18.6 s before 4.0.1 and finish within it now (`RouteOrderTests.TheInteractiveBudget_HoldsAboveTheMatrixLimit`).

### Coverage floor
Merged line coverage on CI's Linux run, after PRs 126 to 132, is 91.49 % (27,691 of 30,268 lines), up from 91.41 % at
the audit. A full macOS run gives 91.51 %. CI now fails below 91.4 %.

## v4.0.2: fixes after the audit
4.0.2 fixes problems left over from the 4.0.1 audit and found in checks of the running app (PRs 135 to 137). It
changes neither the calculation nor the database. The answer-key tests ran again all the same: FEMA's installer
unpacked by `tools/answer-key/setup.sh` gave the `extracted/`, `decomp/` and `reference/OriginalCalc/` folders, which
were copied into the checkout's ignored folders for this run and deleted afterwards, and all 34 ran and passed. The run
was of `main` after PRs 135 to 137 with the version set to 4.0.2, and it included the `Category=Slow` tests.

| Project | Passed | Skipped | Failed |
|---|---|---|---|
| Sde.Tests (calculation, data, command line, answer key) | 1,226 | 0 | 0 |
| Sde.App.Tests (the app, rendered off-screen) | 761 | 0 | 0 |
| Sde.Interop.Tests | 438 | 0 | 0 |
| Sde.Gis.Tests | 222 | 1 (needs GDAL) | 0 |
| Sde.Field.Tests (phone form) | 195 | 0 | 0 |
| Sde.Reports.Tests | 129 | 0 | 0 |
| Sde.Mcp.Tests (AI assistant server) | 88 | 0 | 0 |

`DetailLayoutTests.TheDefaultLayout_PrintsWhatPrintedBefore` failed once on CI's Ubuntu run for PR 137 and passed when
it ran again. It passed in this run, so it is noted here as possibly flaky rather than fixed.

The benchmarks did not run again: none of PRs 135 to 137 touches the calculation, the quality checks, the store's
loading, depth estimates or route planning.

Three checks in the running app, left to tests in 4.0.1, were made on a packaged build against a scratch database.
Enter on a Quick Look thumbnail after a Command-click picks that photo. One Delete press on a selected map corner
removes that corner and keeps the area. Dragging a photo by its handle quit the app (AppKit refused a drag with two
drag images for one pasteboard item, which had been the case since 4.0.0); PR 136 fixed it, and the drag now hands out
a temporary copy while the stored photo stays in place. Holding Delete on a corner and the drop end of the handle drag
(into Finder, and to a new place among the photos) could not be driven by the test tools and are left to a check by
hand.

## v4.0.3: fixes after 4.0.2
4.0.3 fixes problems found after 4.0.2 (PRs 139 and 140). It changes neither the calculation nor the database. The
answer-key tests ran again all the same: FEMA's `extracted/`, `decomp/` and `reference/OriginalCalc/` folders were
copied into the checkout's ignored folders for this run and deleted afterwards, and all 34 ran and passed. The run was
of `main` after PRs 139 and 140 with the version set to 4.0.3, and it included the `Category=Slow` tests.

| Project | Passed | Skipped | Failed |
|---|---|---|---|
| Sde.Tests (calculation, data, command line, answer key) | 1,230 | 0 | 0 |
| Sde.App.Tests (the app, rendered off-screen) | 762 | 0 | 0 |
| Sde.Interop.Tests | 438 | 0 | 0 |
| Sde.Gis.Tests | 222 | 1 (needs GDAL) | 0 |
| Sde.Field.Tests (phone form) | 195 | 0 | 0 |
| Sde.Reports.Tests | 131 | 0 | 0 |
| Sde.Mcp.Tests (AI assistant server) | 89 | 0 | 0 |

`DetailLayoutTests.TheDefaultLayout_PrintsWhatPrintedBefore`, noted under v4.0.2 as possibly flaky, had found a bug in
the reports: PDFsharp measures text wrong when two documents render at once, which moves words and line breaks. With 12
threads rendering the same report, 232 of 240 PDFs had different text from one made alone. PR 140 writes one PDF at a
time, and the same check gave 0 of 720.

The benchmarks did not run again: neither PR touches the calculation, the quality checks, the store's loading, depth
estimates or route planning. The changes were not tried by hand in the app. Holding Delete on a map corner and the drop
end of the photo handle drag are still left to a check by hand.

## Not covered
- **3.5 on a Mac, by hand.** The native menus, Increase Contrast and Reduce Motion read from System Settings, and the
  Mac's accent color option. The answer-key tests and the packaged app's start-up are covered above.
- **Real exports.** The column guesses, header names and the example profiles need real (anonymized) files; see `docs/IMPORTING.md`.
- **File → Import Inspections or Parcels…** in the menu bar (like the other menus, check by hand).
- **FEMA's SDE on Windows**: importing our files, entering the same cases, and exporting back. Use
  `docs/windows-crosscheck/README.md`, which takes about an hour.
- **The File/View menus and the macOS save panel**, by hand.
- **Importing `.mdb` files on a Mac that has never had Homebrew**, as a clean-machine run. The packaged app carries its own mdbtools
  (`tools/packaging/build_mdbtools.sh`). On the build Mac, both architectures' copies give byte-identical output to
  Homebrew's mdbtools on every table of the test database and of FEMA's shipped database, and SDE's `.mdb` import ran
  through them with Homebrew left out of the search.
- **Live online services** in the tests: they use hand-written fixtures, not live responses. The services were checked
  live once, on 2026-11-11; see `docs/ONLINE-SERVICES.md`.
- **The phone form on a real phone**, the map with live tiles, drag-and-drop with a real mouse, and real camera photos
  (EXIF). See the "check on a Mac" lists in `docs/PHONE-FORM.md` and `docs/ONLINE-SERVICES.md`.
