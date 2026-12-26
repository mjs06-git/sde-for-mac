# Changelog

What changed in each release of SDE for Mac. Each released version has a longer, illustrated "What's new" page; the
list under each version links to the pull requests. FEMA's calculation and exchange formats only change where a release
says so.

## Unreleased

- Add a folder of iPhone photos about six times faster. SDE converts several HEIC photos at a time
  ([#164](https://github.com/mjs06-git/sde-for-mac/pull/164)).
- Match imported records by address on a street whose name starts with a unit word, such as Space Center Blvd, Lot St
  or No Name Rd. These structures could not be matched before
  ([#168](https://github.com/mjs06-git/sde-for-mac/pull/168)).
- Read more files without an error: Shapefiles and .dbf files that name an unknown encoding, GeoPackages with one bad
  shape, case files with several additional adjustments and high-water marks with a blank ID. Archiving an event never
  deletes an earlier archive's map layers, and the agenda no longer lists an appeal set back to Pending as decided
  ([#177](https://github.com/mjs06-git/sde-for-mac/pull/177)).
- Limit memory use when reading single-band GeoTIFFs and keep the previous grid if an export fails
  ([#142](https://github.com/mjs06-git/sde-for-mac/pull/142)).
- Add a GeoPackage's tables as map layers all together or not at all when one of them is empty, and show every table
  that was saved when the add is stopped partway. Before, a saved table could stay hidden until the database was reopened
  ([#171](https://github.com/mjs06-git/sde-for-mac/pull/171)).
- Keep check marks on structures without an assessment, a layer's hidden categories and a zone's name when the list is
  read again, the style changes or a save fails. Search and Replace can put back values that were locked the first time,
  and a dropped CSV is offered as high-water marks only for the assessment on screen
  ([#178](https://github.com/mjs06-git/sde-for-mac/pull/178)).
- Open the Review page's Checks tab without freezing. A check with many findings shows the first 50, and **Show 100
  More** adds the next ones
  ([#160](https://github.com/mjs06-git/sde-for-mac/pull/160)).
- Record the structure fields an overwrite import changes in edit history, so undoing the import puts them back. The
  warning for a Final or checked-out assessment that was not replaced now says when its structure was updated
  ([#169](https://github.com/mjs06-git/sde-for-mac/pull/169)).
- Save each event archive in its own folder. Archives keep the selected event's assignments, and storage cleanup
  protects photos and documents still in use by another database in the same folder
  ([#143](https://github.com/mjs06-git/sde-for-mac/pull/143)).
- Show map tiles already on disk at once when the connection is bad. SDE downloads newer ones in the background, except
  FEMA's flood zones, which still wait for the new tile
  ([#165](https://github.com/mjs06-git/sde-for-mac/pull/165)).
- Set FEMA's Team name on structures a team already has when Assign to Team is asked to set it. The `assign_to_team`
  tool no longer refuses a call over a structure whose Team name it would not change
  ([#170](https://github.com/mjs06-git/sde-for-mac/pull/170)).
- Estimate flood depths again when the search radius, the number of marks, the quality, the datum or the grid's units
  change. Before, Save wrote the depths estimated before the change, about 3.28 times too small for a grid in meters
  ([#181](https://github.com/mjs06-git/sde-for-mac/pull/181)).
- Find backups made before upgrading an older database, and restore backups over damaged database or map files.
  Database moves carry saved map edits with them
  ([#143](https://github.com/mjs06-git/sde-for-mac/pull/143), [#147](https://github.com/mjs06-git/sde-for-mac/pull/147)).
- Set a finding aside, bring it back or mark assessments reviewed without the window freezing on a large database
  ([#161](https://github.com/mjs06-git/sde-for-mac/pull/161)).
- Check backup ownership, map layers and referenced files before retiring older backups. If restoring fails, keep
  the original database and layers together for recovery
  ([#143](https://github.com/mjs06-git/sde-for-mac/pull/143), [#149](https://github.com/mjs06-git/sde-for-mac/pull/149)).
- Write reports and submission folders with photos faster and with less memory. The two list reports make PDFs a fifth
  of the size
  ([#162](https://github.com/mjs06-git/sde-for-mac/pull/162)).
- Keep edits made on separate Excel rows for the same structure. The import flags conflicting values, and undoing a
  batch recalculates assessments that share the restored structure details
  ([#144](https://github.com/mjs06-git/sde-for-mac/pull/144)).
- Open assessments, change pages and return to the Structures page about twice as fast in a database of 50,000
  structures
  ([#166](https://github.com/mjs06-git/sde-for-mac/pull/166)).
- Never pass an old map tile off as the new one when a background download replaces it while it is being read.
  Printing and offline areas wait for the new tile, as intended
  ([#172](https://github.com/mjs06-git/sde-for-mac/pull/172)).
- Keep tasks moving when a queued task is stopped, open links and files in the right place at startup, and keep
  Next Unreviewed in the current database and event
  ([#146](https://github.com/mjs06-git/sde-for-mac/pull/146), [#147](https://github.com/mjs06-git/sde-for-mac/pull/147)).
- Save bulk edits, and undo them, in about two thirds of the time
  ([#163](https://github.com/mjs06-git/sde-for-mac/pull/163)).
- Recover interrupted community profile imports and keep file previews with the database they came from
  ([#147](https://github.com/mjs06-git/sde-for-mac/pull/147), [#148](https://github.com/mjs06-git/sde-for-mac/pull/148)).
- Open the Summary page almost twice as fast in a database of 10,000 structures or more
  ([#167](https://github.com/mjs06-git/sde-for-mac/pull/167)).
- Use the community threshold in Case File results and gauges. Case Files omit owner changes when **Leave out owner
  details** is on, and the CLI and AI assistant use the database's report and privacy settings
  ([#145](https://github.com/mjs06-git/sde-for-mac/pull/145), [#148](https://github.com/mjs06-git/sde-for-mac/pull/148)).
- Bring Final snapshots made in the field back with a work package. Deadlines based on finalization use the Final
  date even after a letter is sent, and Activity marks a merge reverted only when it was undone
  ([#144](https://github.com/mjs06-git/sde-for-mac/pull/144)).
- Keep work package check-in retryable when a file cannot be copied. Preserve the original structure of an edit
  through a merge and leave blocked reversals available to retry after unlocking
  ([#144](https://github.com/mjs06-git/sde-for-mac/pull/144)).
- Show damage gauge labels on the phone, keep newer edits visible while earlier ones sync, and preserve uploaded
  photos when visit tracking fails. Retrying a saved photo after a lost reply keeps one copy, even across a restart
  ([#146](https://github.com/mjs06-git/sde-for-mac/pull/146), [#148](https://github.com/mjs06-git/sde-for-mac/pull/148)).
- Keep map selections, bookmarks, shape edits, Water Surface and printing local across the date line. Pick the
  current version of edited shapes, and get a save prompt when opening an assessment or Case File from Map
  ([#149](https://github.com/mjs06-git/sde-for-mac/pull/149), [#150](https://github.com/mjs06-git/sde-for-mac/pull/150)).
- Open read-only databases with the CLI's read commands and the AI assistant. Leave negative permit costs blank,
  flag story values that do not match the structure type, and keep scanning after a damaged elevation certificate
  ([#145](https://github.com/mjs06-git/sde-for-mac/pull/145)).
- Flag negative permit costs already on file. Affected improvement determinations wait for a corrected amount
  ([#145](https://github.com/mjs06-git/sde-for-mac/pull/145)).
- Keep a previously selected elevation certificate when resolving another file for the same structure, and keep
  every file in a multi-file drag out of SDE
  ([#146](https://github.com/mjs06-git/sde-for-mac/pull/146)).

## 4.0.3 (2026-12-15)

Fixes for problems found after 4.0.2, with no new features and no change to the database or FEMA's calculation. See
the [release](https://github.com/mjs06-git/sde-for-mac/releases/tag/v4.0.3).

- Set the version to 4.0.3, with its changelog and test record
  ([#141](https://github.com/mjs06-git/sde-for-mac/pull/141)).
- Keep words and line breaks in place when two PDF reports are made at once, import one certificate per structure from
  a folder, show logos stored before 4.0.2 on reports, and say when the AI assistant's file isn't an SDE database
  ([#140](https://github.com/mjs06-git/sde-for-mac/pull/140)).
- Show an error instead of crashing when `sde` can't use a file, and leave other apps' databases unchanged
  ([#139](https://github.com/mjs06-git/sde-for-mac/pull/139)).

## 4.0.2 (2026-12-14)

Fixes for problems left over from the 4.0.1 audit and found in checks of the running app, with no new features and no
change to the database or FEMA's calculation. See the
[release](https://github.com/mjs06-git/sde-for-mac/releases/tag/v4.0.2).

- Set the version to 4.0.2, with its changelog and test record
  ([#138](https://github.com/mjs06-git/sde-for-mac/pull/138)).
- Keep the app open when a photo is dragged by its handle
  ([#136](https://github.com/mjs06-git/sde-for-mac/pull/136)).
- Click and drag past the date line, keep numbered street names, take event teams off under All events, and keep Back
  right after staying on the map ([#137](https://github.com/mjs06-git/sde-for-mac/pull/137)).
- Don't restore under a running task, keep report logos visible, and check zipped Shapefiles, certificate folders and
  backup storage ([#135](https://github.com/mjs06-git/sde-for-mac/pull/135)).

## 4.0.1 (2026-12-14)

Fixes for problems found in an audit of 4.0.0, with no new features and no change to the database or FEMA's
calculation. See the [release](https://github.com/mjs06-git/sde-for-mac/releases/tag/v4.0.1).

- Set the version to 4.0.1, raise the coverage floor, add the 4.0.1 test record, and fix a test that failed now and then
  ([#134](https://github.com/mjs06-git/sde-for-mac/pull/134)).
- Never hand Finder the stored photo when a photo is dragged out of the editor
  ([#133](https://github.com/mjs06-git/sde-for-mac/pull/133)).
- Ask before the phone sends work from an earlier run, retry photos after a server error, and don't open another
  database while a task is running ([#132](https://github.com/mjs06-git/sde-for-mac/pull/132)).
- Keep Back and Forward on the map, stop Command-D blanking a field, and keep totals and Next Unreviewed current
  ([#131](https://github.com/mjs06-git/sde-for-mac/pull/131)).
- Keep certificate imports honest about what they saved, refuse deleted assessments in `sde`, and read percent cells
  and odd CSVs right ([#130](https://github.com/mjs06-git/sde-for-mac/pull/130)).
- Select what you drew on a rotated map, put a declined drag back, and check what the map page sends
  ([#129](https://github.com/mjs06-git/sde-for-mac/pull/129)).
- Keep route planning within its time limit above 2,000 stops, and remove dead code
  ([#128](https://github.com/mjs06-git/sde-for-mac/pull/128)).
- Leave owners out of case files, the compliance report, event archives and diagnostics, and keep owners when an
  edited export comes back ([#127](https://github.com/mjs06-git/sde-for-mac/pull/127)).
- Restore any backup at the keep limit or over a damaged database, and use each database's thresholds for compliance
  cases and explanations ([#126](https://github.com/mjs06-git/sde-for-mac/pull/126)).

## 4.0.0 (2026-12-14)

See [What's new in 4.0](docs/WHATS-NEW-4.0.md) and the
[release](https://github.com/mjs06-git/sde-for-mac/releases/tag/v4.0.0).

- Add malformed-file tests and fix the four reader problems they found, add release checks, log startup timing, and
  clear three recorded shortcuts ([#120](https://github.com/mjs06-git/sde-for-mac/pull/120)).
- Split six of the largest source files into smaller partial files with no change in behavior
  ([#121](https://github.com/mjs06-git/sde-for-mac/pull/121), [#122](https://github.com/mjs06-git/sde-for-mac/pull/122),
  [#123](https://github.com/mjs06-git/sde-for-mac/pull/123)).
- Name a photo or document dragged out to Finder by its caption, not its stored ID
  ([#119](https://github.com/mjs06-git/sde-for-mac/pull/119)).
- Open a structure's result, damage and photos in a read-only window of its own
  ([#118](https://github.com/mjs06-git/sde-for-mac/pull/118)).
- Queue long tasks, add error details and Report a Problem, replace the walkthrough with a setup checklist, drag files
  out, and fold the sidebar ([#117](https://github.com/mjs06-git/sde-for-mac/pull/117)).
- Move through the assessment with Return, repeat a value with Command-D, paste a damage column, see field history,
  and save building presets ([#116](https://github.com/mjs06-git/sde-for-mac/pull/116)).
- Group the structure list and change status or team in place, step to the next unreviewed assessment, and close
  compliance cases together ([#115](https://github.com/mjs06-git/sde-for-mac/pull/115)).
- Undo the last list action with Command-Z, total the checked structures, and remember table sort on more pages
  ([#114](https://github.com/mjs06-git/sde-for-mac/pull/114)).
- Go Back and Forward, print the current page with Command-P, and search settings and help from the palette
  ([#113](https://github.com/mjs06-git/sde-for-mac/pull/113)).
- Make the charts interactive with table alternatives, compare two events, zoom and compare photos, and add cues
  beyond color ([#112](https://github.com/mjs06-git/sde-for-mac/pull/112)).
- Add loading and error states, table hover and numeric headers, VoiceOver headings, and a Largest text size
  ([#111](https://github.com/mjs06-git/sde-for-mac/pull/111)).
- Name the spacing and motion values, keep colors out of C#, and write the high-contrast styles from the tokens
  ([#110](https://github.com/mjs06-git/sde-for-mac/pull/110)).
- Edit shapes on the interactive map, save inspection zones, and read scanned elevation certificates
  ([#109](https://github.com/mjs06-git/sde-for-mac/pull/109)).
- Open databases, profiles and structure links from Finder, and add recalc, edit and JSON output to the command line
  ([#108](https://github.com/mjs06-git/sde-for-mac/pull/108)).
- Choose the Detailed Report's sections and photos per page, and preview reports before saving
  ([#107](https://github.com/mjs06-git/sde-for-mac/pull/107)).
- Serve the phone form over HTTPS with a certificate authority limited to private addresses
  ([#106](https://github.com/mjs06-git/sde-for-mac/pull/106)).
- Keep the phone's work when the signal drops, show the Mac's checks, navigate to stops and mark the water line
  ([#105](https://github.com/mjs06-git/sde-for-mac/pull/105)).
- Bring an edited Excel export back in ([#104](https://github.com/mjs06-git/sde-for-mac/pull/104)).
- Carry a community's settings between Macs in one file, and move depth tables to and from CSV
  ([#103](https://github.com/mjs06-git/sde-for-mac/pull/103)).
- Archive an event as its own database ([#102](https://github.com/mjs06-git/sde-for-mac/pull/102)).
- Check the database for damage, recover after a crash, keep backups in a second folder, show storage, and warn when
  another Mac has the database open ([#101](https://github.com/mjs06-git/sde-for-mac/pull/101)).
- List every batch of changes with Revert, keep photo thumbnails on disk, and download updates checked against
  SHA256SUMS ([#100](https://github.com/mjs06-git/sde-for-mac/pull/100)).
- Bring in permit lists and folders of elevation certificates, let imports be stopped, and refresh only the changed
  list rows ([#99](https://github.com/mjs06-git/sde-for-mac/pull/99)).
- Catch bad FEMA packages, uncertain geocodes and busy look-ups, and let exports leave out owners
  ([#98](https://github.com/mjs06-git/sde-for-mac/pull/98)).
- Judge the cost data and Recalculate previews by the database's threshold, and export the water surface with its mark
  settings ([#97](https://github.com/mjs06-git/sde-for-mac/pull/97)).
- Fill in tax factors by damage year, compare inspectors, and pick a sample for second review
  ([#96](https://github.com/mjs06-git/sde-for-mac/pull/96)).
- Catch more slips in the numbers, flag misplaced photos, and run the checks in the background
  ([#95](https://github.com/mjs06-git/sde-for-mac/pull/95)).
- Look up an event's NGVD 29 to NAVD 88 offset from NOAA instead of typing it
  ([#89](https://github.com/mjs06-git/sde-for-mac/pull/89)).
- Shorten field routes and split a set of stops evenly among teams
  ([#88](https://github.com/mjs06-git/sde-for-mac/pull/88)).
- Set compliance deadlines from a rule instead of typing each one
  ([#87](https://github.com/mjs06-git/sde-for-mac/pull/87)).
- Keep an audit record when an assessment goes Final, and recalculate an event with a preview
  ([#91](https://github.com/mjs06-git/sde-for-mac/pull/91)).
- Flag high-water marks that disagree with their neighbors, and export the water surface as a GeoTIFF
  ([#90](https://github.com/mjs06-git/sde-for-mac/pull/90)).
- Import a community's cost data and apply it to an event with a preview
  ([#86](https://github.com/mjs06-git/sde-for-mac/pull/86)).
- Let each database set a stricter substantial damage threshold and its own quality limits
  ([#94](https://github.com/mjs06-git/sde-for-mac/pull/94)).
- Back up a database before updating its tables, allow numbered data migrations, and turn on analyzers
  ([#93](https://github.com/mjs06-git/sde-for-mac/pull/93)).
- Keep the margin card short and drop zero counts from What If
  ([#92](https://github.com/mjs06-git/sde-for-mac/pull/92)).
- Catch unintended UI changes with image regression tests on macOS
  ([#83](https://github.com/mjs06-git/sde-for-mac/pull/83)).
- Add a typed calculation result with missing inputs, explanations, margins and what-ifs
  ([#84](https://github.com/mjs06-git/sde-for-mac/pull/84)).
- Add speed baselines, bigger scale tests and a coverage floor for v4.0
  ([#85](https://github.com/mjs06-git/sde-for-mac/pull/85)).
- Trim AI writing patterns from the docs ([#82](https://github.com/mjs06-git/sde-for-mac/pull/82)).
- Fix the flaky phone form test for oversized request bodies
  ([#80](https://github.com/mjs06-git/sde-for-mac/pull/80)).
- Bump Avalonia and 14 others ([#78](https://github.com/mjs06-git/sde-for-mac/pull/78)).
- Leave null values out of MCP results explicitly ([#79](https://github.com/mjs06-git/sde-for-mac/pull/79)).
- Use American spelling in the app and docs, and bring the changelog up to date
  ([#76](https://github.com/mjs06-git/sde-for-mac/pull/76)).
- Keep Microsoft.Data.Sqlite and Microsoft.Extensions on .NET 10 majors
  ([#77](https://github.com/mjs06-git/sde-for-mac/pull/77)).
- Bump actions/setup-dotnet from 6.0.0 to 6.1.0 in the actions group
  ([#72](https://github.com/mjs06-git/sde-for-mac/pull/72)).
- Smoke test the packaged apps in each release, and record the answer-key run on a Mac
  ([#71](https://github.com/mjs06-git/sde-for-mac/pull/71)).
- Step through map structures with the keyboard, import zipped Shapefiles, and add a Larger text setting
  ([#70](https://github.com/mjs06-git/sde-for-mac/pull/70)).
- Put the community's logo at the top left of every PDF report
  ([#69](https://github.com/mjs06-git/sde-for-mac/pull/69)).
- Show each layer's symbols in the web map legend, and add a right-click menu to the map
  ([#68](https://github.com/mjs06-git/sde-for-mac/pull/68)).
- Let the UI tests wait for Review's background read, so they see its rows on a slow CI runner
  ([#67](https://github.com/mjs06-git/sde-for-mac/pull/67)).
- Lasso select, palette actions, duplicate photos, a damage chart, an in-app guide, a CLI install and coverage
  ([#66](https://github.com/mjs06-git/sde-for-mac/pull/66)).
- Choose how many backups to keep and how long Recently Deleted keeps items
  ([#64](https://github.com/mjs06-git/sde-for-mac/pull/64)).
- Undo and redo square-footage shapes along with the rest of the assessment
  ([#63](https://github.com/mjs06-git/sde-for-mac/pull/63)).
- Reopen each database on the page and structure it was left on
  ([#62](https://github.com/mjs06-git/sde-for-mac/pull/62)).
- Switch between markers, clusters and a heat map from the web map's legend card
  ([#65](https://github.com/mjs06-git/sde-for-mac/pull/65)).
- Web map: honor layer and label scale ranges, and stop recounting clusters on every frame
  ([#61](https://github.com/mjs06-git/sde-for-mac/pull/61)).
- Add new Schema.sql columns to older databases on opening, and tie each logged letter to its file
  ([#60](https://github.com/mjs06-git/sde-for-mac/pull/60)).
- Open the structures a Summary bar counts, and add right-click menus to Agenda and Case File rows
  ([#59](https://github.com/mjs06-git/sde-for-mac/pull/59)).
- Flag a missing owner name and an unlikely year built, and load-test the phone form
  ([#58](https://github.com/mjs06-git/sde-for-mac/pull/58)).
- Export diagnostics from Help, and switch Compact density without reopening SDE
  ([#57](https://github.com/mjs06-git/sde-for-mac/pull/57)).
- Decode report photos smaller, show all palette matches, and search Settings
  ([#55](https://github.com/mjs06-git/sde-for-mac/pull/55)).
- Sort the Assignments route, open Agenda with ⌘9, and add a vulnerable-package check
  ([#53](https://github.com/mjs06-git/sde-for-mac/pull/53)).
- Add a content policy, nosniff and no stored data to the map's local server
  ([#54](https://github.com/mjs06-git/sde-for-mac/pull/54)).
- Bring the user guide up to date with 3.5 ([#52](https://github.com/mjs06-git/sde-for-mac/pull/52)).
- Stop backups from rotating out the last good copy of a damaged database
  ([#51](https://github.com/mjs06-git/sde-for-mac/pull/51)).
- Draw address and layer labels on the interactive map ([#50](https://github.com/mjs06-git/sde-for-mac/pull/50)).
- Show the Classic map, with a reason, when the interactive map fails
  ([#49](https://github.com/mjs06-git/sde-for-mac/pull/49)).
- Redraw the app icon and add favicons to the phone form and web map export
  ([#56](https://github.com/mjs06-git/sde-for-mac/pull/56)).
- The interactive map: MapLibre GL JS in a native web view, with offline assets, a floating toolbar and a loopback
  server ([#45](https://github.com/mjs06-git/sde-for-mac/pull/45),
  [#46](https://github.com/mjs06-git/sde-for-mac/pull/46), [#47](https://github.com/mjs06-git/sde-for-mac/pull/47)).
- Faster queries, GIS, exports, reports and UI across the solution
  ([#44](https://github.com/mjs06-git/sde-for-mac/pull/44)).
- Stop the map's tile layers without racing their downloads ([#43](https://github.com/mjs06-git/sde-for-mac/pull/43)).
- Cut CI wait time by building PR commits once and caching NuGet packages
  ([#42](https://github.com/mjs06-git/sde-for-mac/pull/42)).
- Close 19 security audit leads, and make large databases faster
  ([#41](https://github.com/mjs06-git/sde-for-mac/pull/41)).
- Simplify the README and make its video play ([#40](https://github.com/mjs06-git/sde-for-mac/pull/40)).
- Add a quick start video to the README ([#39](https://github.com/mjs06-git/sde-for-mac/pull/39)).

## 3.5.0 (2026-11-12)

A new look and fifteen new features. See [What's new in 3.5](docs/WHATS-NEW-3.5.md) and the
[release](https://github.com/mjs06-git/sde-for-mac/releases/tag/v3.5.0).

## 3.0.0 (2026-10-28)

See [What's new in 3.0](docs/WHATS-NEW-3.0.md) and the
[release](https://github.com/mjs06-git/sde-for-mac/releases/tag/v3.0.0).

## 2.5.0 (2026-10-22)

See [What's new in 2.5](docs/WHATS-NEW-2.5.md) and the
[release](https://github.com/mjs06-git/sde-for-mac/releases/tag/v2.5.0).

## 2.0.0 (2026-10-21)

See [What's new in 2.0](docs/WHATS-NEW-2.0.md) and the
[release](https://github.com/mjs06-git/sde-for-mac/releases/tag/v2.0.0).
