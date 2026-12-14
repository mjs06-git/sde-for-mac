# What's new in SDE for Mac 4.0

SDE for Mac 4.0 explains its results, lets each database set its own threshold and cost data, checks its own work in
the background and keeps your work safer when something goes wrong. FEMA's calculation, the exchange format and
FEMA's tables in the database are unchanged. 4.0 opens a 3.5 database after saving a backup of it, which Restore
Backup lists as made before a new version updated the database. If that backup can't be made, SDE says so and updates
anyway. 3.5 can still open a database that 4.0 has used. It keeps what it doesn't know about (cost data, Final
snapshots, review samples and zones) and doesn't show it.
<!-- TODO(verify): the 3.5 check was made with 3.5.0's command line tool. Open a 4.0 database that has Final snapshots, cost data sets and zones in the 3.5.0 app itself before publishing the sentence above. -->

![Structures in 4.0](screenshots/01-structures.png)

## Results and methods
- **Why this number.** Under the result, the editor lists each step of FEMA's calculation in plain English. A result
  that is Data Entry Incomplete names what is missing. A Close result shows how far the building value, the repair
  cost and each element's percent damaged would have to move to cross the line. The Detailed Report can include the
  same steps on a "Why This Number" page.
- **Your own threshold.** Settings › Methods sets, for each database, a substantial damage threshold of 50 percent or
  lower, the Close line below it and the limits the quality checks and the high-water-mark estimates use. The
  structure list, map, Summary, Review, reports, letters and the command line all judge results by it. At exactly 50
  percent FEMA's own message still decides, and the files exported for FEMA keep the 50 percent rule. The Detailed
  Report can print a Methods appendix.
- **Recalculate an event.** On Summary, Recalculate… runs every assessment in memory and lists the ones whose stored
  values would change. Nothing is saved until you choose Apply, which saves one batch that Activity can revert. What
  If… tries a different geographic adjustment, depreciation rating or building value on the whole event and shows
  which results flip. It saves nothing.
- **Your community's cost data.** Settings › Cost data imports base costs from a CSV, with every row checked and the
  problems listed before anything is saved. Change › Apply Cost Data previews each assessment's old and new base cost
  and percent damaged, then applies them as one batch. No cost data comes with SDE.
- **Tax factors by damage year.** Change › Set Tax Factors fills in the factor for assessments valued by adjusted tax
  value, so a blank factor no longer makes the building value $0.
- **A snapshot when an assessment goes Final.** SDE keeps the full calculation input, the stored values, a fresh
  calculation with its steps and the app version. History shows it, and Save Snapshot As… writes it for an auditor.
- **Compliance deadline rules.** Each database can have up to three rules that set a deadline a number of days or
  months after the letter is written, the assessment becomes Final or the case is opened. A deadline someone typed is
  never changed.

## Review and quality
- **Seven new checks.** Repairs that cost more than replacement, every element at the same percent, cost data more
  than 3 years older than the damage, a photo dated before the damage, an unusual square footage, an adjusted tax
  value with no factor, and a percent that shows as 50.0 only because of rounding. A photo more than 200 m from its
  structure and the same photo attached twice are flagged too. The limits are in Settings › Methods.
- **Checks in the background.** They run a few seconds after anything changes, and the sidebar shows the count of
  open errors and warnings beside Review.
- **Pick a Sample.** Review picks a random share of each inspector's assessments for a second look and counts how
  many have been reviewed. Next Unreviewed (⇧⌘U) opens the next Draft or Appeal assessment.
- **Compare inspectors and events.** Summary's inspector table adds each inspector's mean percent damaged against the
  event's mean and against nearby assessments by others. With two or more events in a database, Compare Events puts
  their counts, determination split and damage histograms side by side.
- **Compliance.** Select several cases and Close or Reopen them together. Agenda has an inspector for the selected
  date and opens with ⌘9.

## Field work and the phone
- **The phone keeps your work.** When the signal drops, saves and photos wait in the phone's browser, the page counts
  them, and they send when the phone reconnects. Photos are shrunk in the browser first, keeping their date and GPS.
- **The Mac's checks on the phone.** Each structure shows the FEMA validation rules and QA rules in a "To check" card
  and beside the field they belong to.
- **Stops.** A Navigate link opens Apple Maps on an iPhone and Google Maps elsewhere. A save from the phone marks the
  stop Visited when the structure has one Assigned stop. An inspector can draw the water line on a photo, and it shows
  in the Mac's photo editor.
- **HTTPS for the phone form.** Settings › Phone form › Use HTTPS is off by default. Turning it on makes a small
  certificate authority on the Mac that can vouch only for private network addresses, and each phone installs its
  profile once. Full trust on a real iPhone and Android's handling of the profile have not been tried.
- **Routes and teams.** Order Route adds a pass that moves runs of one to three stops, which shortened a 500-stop
  random route from 340.3 km to 333.2 km. Split Among Teams… divides an event's stops among the teams you choose,
  with counts that differ by at most one.
- **Elevation certificates and permits.** A scanned certificate is read with Apple's text recognition, and each value
  stays unticked on the import sheet until you check it. Import a Folder of Elevation Certificates… matches every PDF
  to a structure by its A2 address. Import Permit List… turns a CSV or spreadsheet of permits into improvement
  projects.

## The map
- **The interactive map.** The Map page draws with MapLibre GL JS in a native web view. If it can't start, SDE shows
  the Classic map with the reason, and More › Interactive Map tries again. Edit mode stays on the interactive map:
  draw points, lines and areas, drag corners, undo and redo.
- **Zones.** Save a drawn area as a named zone, then select the structures inside it or assign them to a team.
- **Select and move through structures.** Lasso select, a right-click menu, and ] and [ to step through structures
  with the keyboard, with the address and result read out to VoiceOver. Return opens the highlighted structure.
- **Layers.** Address and layer labels, each layer's symbols in the legend, and layer and label scale ranges. Add
  Layer › From a File… takes a zipped Shapefile.
- **Water surface.** Export Water Surface as GeoTIFF… writes the grid with your mark settings. The Depth sheet's
  Check the marks lists high-water marks that miss their neighbors by more than 1 ft. An event's NGVD 29 to NAVD 88
  offset can be looked up from NOAA (off until you turn the source on in Settings › Online services).
- **Print Map** now frames what is on screen.

## Data, backups and sharing
- **Check Database.** File › Check Database runs SQLite's integrity checks and offers the newest backup that passes
  its own check. After a crash, the next launch offers Export Diagnostics and Reopen.
- **Backups.** Settings › Backups takes a second folder, such as an external disk, and chooses how many backups to
  keep (7, 14, 30 or 60) and how long Recently Deleted keeps items (7 days, 30 days, 90 days or 1 year). SDE
  re-checks old backups, and a backup is made before any update to a database's tables.
- **Storage.** Settings › Backups › Storage shows what photos, documents and layers take up, finds unused files and
  can shrink large photos.
- **A second Mac.** Opening a database that another Mac has open names that Mac and asks Open Anyway or Cancel.
- **Activity.** Edit › Activity… lists every batch of changes (bulk edits, imports, the phone form, the depth tool,
  AI assistant edits and merges) with Revert for each.
- **Archive Event…** saves one event as its own database, with the settings that affect its results.
- **Community profile.** Export Community Profile… carries thresholds, methods, depth tables, cost data, tax factors,
  saved views and letter templates to another Mac in one `.sdeprofile` file. Depth tables also export to and import
  from CSV.
- **Edited Excel exports.** Import Edited Excel Export… reads back the cells you changed in 79 of the export's 218
  columns, shows the old and new values, and saves one batch.
- **Leave out owner details.** The Excel export, list exports, Submission Folder and PDF reports can leave out owner
  names, mailing addresses and phone numbers.
- **Checked packages.** After SDE writes an `SDE_1` package, it reads it back into a scratch database and compares it
  with the source.
- **Online look-ups** retry a busy server up to 3 times. A geocode that fits several places, or that Census marks as
  a tie, waits for you to accept it.
- **Updates.** Help › Check for Updates… can download this Mac's zip and check it against the release's
  `SHA256SUMS`. SDE never installs it.
- **Reports.** The Detailed Report's sections can be ticked and reordered, with 2, 4 or 6 photos per page. A report
  opens in a preview sheet before you save it. The community's logo prints at the top left of every PDF report.

## Working faster
- **Undo on lists.** ⌘Z takes back the last bulk edit, delete, merge or tag change from this session, and ⇧⌘Z puts
  it back. The Edit menu names what it will undo.
- **Back, Forward and Print.** ⌘[ and ⌘] step through the pages and structures you have been to. ⌘P prints what the
  current page offers.
- **One search.** ⌘K also finds Settings categories and sections of the user guide, ranked by fit.
- **Entering an assessment.** Return moves to the next field, ⌘D repeats the last value entered for that field, and a
  column of percentages pasted from a spreadsheet fills the damage rows. Each field has a history button showing who
  last changed it, and History can show only the changes made since the assessment was Reviewed. Save Building as
  Preset and Structure from Building Preset reuse a set of building choices. The Damage step shows the photos.
- **The structure list.** Group by status, team, tag or determination, and double-click a Status or Team cell to
  change it. Checking structures totals their actual cash value and damages. Right-click a cell to Filter by this
  value or Copy.
- **A structure in its own window.** Open in New Window shows its result, damage and photos, read only.
- **Long tasks wait their turn.** A second task queues behind the first, and finished tasks list their result with a
  Reveal button.
- **Problems.** Error sheets have Copy Details and Export Diagnostics. Help › Report a Problem opens the issue form
  and shows the diagnostics zip in Finder.
- **Setup checklist.** It replaces the walkthrough. It lists what is not yet set up (community details, logo, letter
  templates, depth tables, cost data, methods, tax factors and the phone form) and opens the place that sets each.
- **Drag out.** Drag a photo, document or letter from SDE into Finder or Mail. A photo or document is named by its
  caption or original file name.
- **The sidebar.** Sections fold, pinned structures and saved views reorder, and pages you don't use can be hidden.
  Each database reopens on the page and structure you left it on, and Review, Compliance and Assignments remember
  their column widths and sort.

## Appearance and accessibility
- **Text size.** Settings › Appearance offers Default, Larger and Largest in place of the Larger text switch.
- **Charts.** Hover a bar for its values, step through bars with the arrow keys, and use Show as Table for a plain
  table of the same rows.
- **Cues beyond color.** With the Mac's Differentiate Without Color on, map dots take a shape for each result and
  chart pieces get patterns. The dark not-substantial green is a little lighter so it stays apart from red.
- **Quick Look.** Zoom a photo up to 8x, step through a filmstrip and compare two photos side by side.
- **VoiceOver.** Page titles are headings, and the sidebar, page, title band and search are landmarks.
- **Smaller changes.** Compact density applies at once. Review shows placeholder rows while it loads and an error
  with Try Again if the read fails. Tables highlight the row under the pointer. The app icon is redrawn.

## Finder, the command line and AI assistants
- **From Finder.** Double-click an SDE database or a `.sdeprofile` file to open it. `sde://structure/<id>?db=<id>`
  links open a structure's case file, and Copy Link is in the structure list's menu and the editor's menu.
- **The `sde` command line** adds `recalc`, `edit` and `calc` over a `.csv` or `.jsonl` file, and a `--json` flag for
  most commands. Help › Install Command Line Tool… shows the one line that links it.
- **AI assistants** can read a result's calculation steps, its margin to the threshold and an event-wide what-if. The
  new tools save nothing.

## Where things moved

| In 3.5 | In 4.0 |
|---|---|
| The walkthrough at first launch | The setup checklist, from Help or at launch while the database is empty |
| The Larger text switch | Default, Larger and Largest in Settings › Appearance |
| Assessment step keys ⌘[ and ⌘] | ⌥⌘[ and ⌥⌘], since ⌘[ and ⌘] now go Back and Forward |
| ⌘Z outside the editor did nothing | ⌘Z undoes the last list action |
| Agenda had no number | Agenda opens with ⌘9 |
| Check for Updates opened the download page | It can also download the zip and check it |
| Reports asked where to save first | A preview sheet first, then Save… |

The page shortcuts ⌘1 to ⌘8 are unchanged.
