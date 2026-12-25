# SDE for Mac: user guide

This guide covers tasks in SDE for Mac, roughly in the order an office encounters them during an event. If you haven't
installed the app yet, start with [Install in the README](../README.md#install).

**How to read the steps.** Words in **bold** match labels on screen. For example, **File > New Database…** means open
the File menu and choose New Database. ⌘ is the Command key, ⇧ is Shift, ⌥ is Option, and ⌃ is Control. Buttons ending
in ▾ open a menu.

> SDE for Mac is not produced or endorsed by FEMA. It applies FEMA's method, but every determination remains the
> responsibility of the local floodplain administrator.

## Contents
1. [How SDE is organized](#1-how-sde-is-organized)
2. [Setting up for an event](#2-setting-up-for-an-event)
3. [Adding structures](#3-adding-structures)
4. [Assessing a structure, step by step](#4-assessing-a-structure-step-by-step)
5. [Photos](#5-photos)
6. [Reviewing, locking and undoing](#6-reviewing-locking-and-undoing)
7. [Working with many structures](#7-working-with-many-structures)
8. [Looking up locations and flood data online](#8-looking-up-locations-and-flood-data-online)
9. [The map and the summary](#9-the-map-and-the-summary)
10. [Reports and sending results to FEMA or your state](#10-reports-and-sending-results-to-fema-or-your-state)
11. [Owner letters](#11-owner-letters)
12. [Substantial improvement](#12-substantial-improvement)
13. [Appeals and contractor bids](#13-appeals-and-contractor-bids)
14. [Cumulative damage](#14-cumulative-damage)
15. [The phone form](#15-the-phone-form)
16. [AI assistants](#16-ai-assistants)
17. [Backups, moving and sharing](#17-backups-moving-and-sharing)
18. [Troubleshooting](#18-troubleshooting)
19. [Keyboard shortcuts](#19-keyboard-shortcuts)

---

## 1. How SDE is organized

### The words SDE uses
| Word | What it means |
|---|---|
| **Structure** | One building: its address, owner, building details and flood zone. |
| **Assessment** | One damage inspection of a structure: what was damaged, how much, and the result. A structure can have more than one assessment, for example after a second inspection or a later event. |
| **Percent damaged** | The cost of repairs divided by the value of the building before the damage. |
| **Result** (determination) | FEMA's finding for an assessment, such as *Substantially Damaged* (50 percent or more) or *Not Substantially Damaged*. |
| **Database** | One file holding structures, assessments and photos. Many offices keep one database per event. |
| **Event** | A disaster, such as a flood or storm, with its name, dates and FEMA disaster number. A database can hold several events; an assessment belongs to at most one. |

### The window
**The sidebar** on the left has four parts:

- **Library**: **All Structures**, then groups that show only some of them: **Substantially Damaged**, **Near
  Threshold**, **Not Substantial** and **Incomplete**. Each shows a count.
- **Events**: the events in the database. Click an event to see only its structures (see
  [Events](#26-events)).
- **Workflow**: **Review**, **Compliance**, **Agenda** and **Assignments**.
- **Data**: **Import & Export** and **Recently Deleted**.
- **Settings**, at the bottom.

Hide or show the sidebar with its button at the top of the sidebar, or at the left of the toolbar when the sidebar is
hidden. You can also choose **View > Hide or Show Sidebar** (⌃⌘S).

**The toolbar** across the top shows the page title, the open database's name and, when selected, the event name.
On Structures, Map and Summary, a switch lets you choose **List**, **Map** or **Summary**. Use the **New** (+)
pull-down to add a structure or event, start an import, or create a database. The Structures page also has a search
field. Each page has its own toolbar actions, such as **Change**, **Reports** and **Export** on Structures, or
**Check Again** and **Mark Reviewed** on Review. When an assessment is open, the title is its address, the arrow (‹)
beside it goes back, the toolbar holds its actions, and the sidebar lists its steps
([chapter 4](#4-assessing-a-structure-step-by-step)).

**The inspector** on the right of Structures and Review shows details for the selected row. On Structures, it shows
the building type, percent damaged against the 50 percent line, owner, community, inspection, status and costs, along
with **Report** and **Open** buttons. Hide or show it with the toolbar's inspector button or **View > Hide or Show
Inspector** (⌥⌘I).

Use **File** to open, create and back up databases; **Event** to add and manage events; and **View** to find pages and
their shortcuts. **View > Search and Commands…** (⌘K) finds structures, pages and commands by name. With nothing typed it lists the structures you opened recently and the
last five commands you ran. When a structure is selected (or open), it also lists that address's actions: Open, Show
Case File, and Pin or Unpin.

| Page | What it's for | Shortcut |
|---|---|---|
| **Structures** | The list of every structure with its latest result. This is home. | ⌘1 |
| **Map** | Every structure on a map, colored by result. | ⌘2 |
| **Summary** | Totals for the event, and files to share. | ⌘3 |
| **Review** | Assessments waiting for review, and the checks that flag problems. | ⌘4 |
| **Compliance** | Follow-up on substantially damaged structures: permits, deadlines, ICC claims. | ⌘5 |
| **Agenda** | What is overdue and coming up, by week: compliance deadlines, final inspections, appeal dates, letters sent and event dates. **Add to Calendar…** saves them as a calendar file. | ⌘9 |
| **Assignments** | Teams and the structures assigned to them. | ⌘6 |
| **Recently Deleted** | What you deleted in the last 30 days. | ⌘7 |
| **Import & Export** | Exchanging data with FEMA's SDE, spreadsheets, photos and GIS. | ⌘8 |
| **Settings** | Your name, default values, letters, the phone form, backups and other options. | ⌘, |

Map and Summary aren't in the sidebar. Open them from the **View** menu, their shortcuts or the toolbar switch.
**Event > Summary** opens the summary. Open Settings with **SDE > Settings…** (⌘,); **SDE > About Substantial Damage Estimator** opens **Settings > About**, with the version.

**View > Back** (⌘[) and **View > Forward** (⌘]) step through the pages and structures you have been to, like a
browser's history. **File > Print…** (⌘P) prints what the current page offers: the Percent Damaged List on Structures,
the open assessment's Summary report, the map, a case file or the Summary PDF. On a page with nothing to print it is
dimmed.

**Open in New Window** (**File > Open Structure in New Window**, **⋯ > Open in New Window** in the editor, or right-click
a row on Structures) shows one structure's result, damage and photos in a window of its own, to read beside the main
one. It is read only, and it isn't offered for a draft that hasn't been saved.

A long task, such as an import or a report, shows its progress at the bottom right with **Stop**. If you start a second
task while one is running, it waits its turn and is listed as **Waiting**; **Stop** on its line removes it. Finished
tasks stay in the list with their result, and **Reveal** shows the file one wrote in Finder. **Clear** empties the list.

Each database opens where you left it: on the same page, with the same structure chosen in the list. An assessment or
case file that was open comes back as its page with that structure chosen.

Import & Export has three tabs, switched in the toolbar: **Import** (SDE data, inspections, parcels and settings
files), **Export** (SDE data, spreadsheets, maps and your setup) and **Field Work** (photos, work packages and
coordinates). It remembers the tab you used last until you quit.

![The Structures list](screenshots/01-structures.png)

### Saving
Changes save as you type. To save immediately, for example before closing the lid, choose **File > Save** (⌘S).

### Where your data is kept
- The database is a single file. Until you make your own, SDE uses `~/Library/Application Support/SDE/sde.sqlite`.
- Photos are kept in an `attachments` folder next to the database file.
- Documents are kept in a `documents` folder next to the database file.
- Map layer data is kept in a GeoPackage next to the database, named after the database file with `.layers.gpkg` added.
- Automatic backups are kept in a `Backups` folder next to the database file.

**Settings > Backups** shows the database file and the photos folder, with **Show in Finder**. **File > Show Database
in Finder** does the same from anywhere.

### Dropping files on the window
You can drop a file anywhere on the window. While you drag, SDE says what it recognized. Then:

- An **SDE export folder** or a FEMA **.mdb** opens the import preview on Import & Export, as in [3.2](#32-from-femas-sde-or-another-sde-for-mac).
- An **SDE database** (.sqlite) asks before SDE switches to it.
- A **spreadsheet** (.csv, .xlsx, .xlsm, .xls, .dbf) asks what it holds: inspections or parcels, structures from a
  parcel spreadsheet, coordinates (a .xlsx), or high-water marks (a .csv, while an assessment is open).
- **Photos** go into the open assessment's Photos step. With no assessment open, SDE matches them to structures and
  shows the matches for you to check.
- A **map layer** (.shp, .geojson, .gpkg) is added on the Map.

Anything else gets a short note that SDE can't import it. Nothing is dropped while a sheet is open. The drop zones on
Import & Export, Import Inspections or Parcels and the Photos step still work as before.

### Opening files and links from Finder
Double-click a database (.sqlite) and choose SDE in **Open With** (SDE is offered, not forced, because other apps also
open .sqlite files). SDE asks before it switches, as for a drop. Double-clicking a community profile (.sdeprofile)
opens its import on Import & Export.

**Copy Link** (the structure list's right-click menu, and **⋯** in the editor) puts an `sde://structure/...` link on the
clipboard. Clicking it anywhere opens that structure's case file. The link carries the database's ID: if it was made
from a different database than the one open, SDE says so and doesn't guess. Open that database, then click the link again.

### What's new and updates
After an update, SDE shows **What's New** once. **Help > What's New in SDE** and **Settings > About** show it again.
The changes in 4.0 are listed in [What's new in 4.0](WHATS-NEW-4.0.md).

**Help > SDE User Guide** (also on **Settings > About**) shows this guide inside SDE: pick a section on the left, or type words in the search box to list only the sections that contain all of them.

**Help > Check for Updates…** asks GitHub whether a newer version is published. It runs only when you choose it, never
by itself. It sends a request for the latest release with the app's name and version, and nothing about you or your
data. If there is a newer version, **Download and Verify** saves the zip for your Mac in your Downloads folder, checks
it against the release's SHA256SUMS, and shows it in Finder. If the check fails, SDE deletes the file and says why.
**Open the Download Page** opens the release in your browser instead. SDE never unzips or installs an update: unzip it
yourself and move SDE to Applications. If macOS says it can't check SDE for malicious software, open System Settings,
choose Privacy & Security, scroll to Security and choose Open Anyway. On macOS 14 and earlier you can Control-click SDE
and choose Open instead.

---

## 2. Setting up for an event
Set up the event once at the start. This takes about ten minutes and saves typing later.

**Help > Setup Checklist** lists what is not yet set up in the open database: community details, report logo, letter
templates, depth tables, cost data, methods, tax factors and the phone form. A line's button (**Set up**, or **Review**
once it is done) opens the place that sets it, and the top of the sheet counts how many are done. **Open the Sample
Database** at the bottom opens a practice database. SDE shows the checklist when you open a database with no structures in it
and a line is not done.

### 2.1 Make a database for the event
1. Choose **File > New Database…** (or **Database…** in the toolbar's **New** pull-down, or **New Empty Database…** in
   **Settings > Backups**).
2. In the save panel, make a new folder named for the event (for example `2026-09 River flood`) and save the database
   inside it. Its photos and backups will go into the same folder, so the whole event stays together.
3. SDE switches to the new, empty database. To go back to another one, use **File > Open Recent** or **File > Open
   Database…** (⌘O).

Right-click SDE's Dock icon to see the same recent databases and open one from there.

### 2.2 Tell SDE who you are
1. Choose **SDE > Settings…** (⌘,) and click **General** on the left.
2. Check **Your name**. It starts as your Mac account's name and is shown in each assessment's
   history next to the changes you make.

### 2.3 Fill in default values
Default values fill in new structures and assessments, so you can enter information shared by the buildings in an
event once. FEMA calls this *Enter Default Data*.

1. In **Settings > Defaults**, fill in what is the same for most buildings: for example the community, the
   FIRM panel information, the cause and date of the damage, and the cost data. They save as you type.
2. Turn on **Fill new structures with my default values** at the top of the same page.

### 2.4 Optional preferences
These are in **Settings > General**.

- **Check coordinates are in the structure's state**: FEMA's *Lat/Long Validation*. Turn it on to catch coordinates
  entered with the wrong sign or in the wrong order.
- **Appearance** (in **Settings > Appearance**): **Match System**, **Light** or **Dark**; the accent color, SDE blue
  or the Mac's own; and **Comfortable** or **Compact** spacing. All three change at once.
- **Your fields**: three extra fields on every assessment. Name them for what your office tracks, such as *Permit
  number* or *Inspection team*.
- **Note snippets**: text you type often (for example a standard note about water lines). Click **Add Snippet**,
  give it a name and the text. In an assessment, **Insert Snippet** above any notes box adds it.

### 2.5 Things to set up only if you need them
| If you will… | Set it up in | Guide |
|---|---|---|
| Send letters to owners | Settings > Reports & letters | [Chapter 11](#11-owner-letters) |
| Track substantial improvement permits | Settings > Reports & letters | [Chapter 12](#12-substantial-improvement) |
| Count damage from several events together | Settings > Reports & letters | [Chapter 14](#14-cumulative-damage) |
| Use your community's depth-damage table | Settings > Depth tables | [Step 6 in chapter 4](#step-6-damage-by-element) |
| Apply your community's cost schedule | Settings > Cost data | [Applying cost data](#applying-cost-data) |
| Let inspectors use phones | Settings > Phone form | [Chapter 15](#15-the-phone-form) |
| Let an AI assistant such as Claude work with the database | Settings > AI assistants | [Chapter 16](#16-ai-assistants) |
| Use a substantial damage threshold below 50%, or change the quality-check limits | Settings > Methods | [Below](#a-stricter-threshold-and-other-limits) |

**Sharing the setup with colleagues:** see [Share your setup](#share-your-setup) in chapter 17.

#### A stricter threshold and other limits
If your ordinance counts less than 50% damage as substantial, set it in **Settings > Methods > Substantially damaged
at or above**. It can't be above 50, and **Shown as Close from** must be below it. The setting belongs to the database,
so every Mac that opens it uses it. The structure list, map, editor, Summary, Compliance, reports and letters then judge
results by it, and the letter field **DamageThreshold** prints it. FEMA's stored result and the files exported for FEMA
still follow the 50% rule. At exactly 50%, FEMA's own result decides, because FEMA compares the unrounded percent.

The same page holds the limits the quality checks and the high-water-mark estimates use. The event summary PDF lists
them and marks the ones that were changed.

### 2.6 Events
When a database holds more than one disaster, create an event for each so you can view them separately.

1. Choose **Event > New Event…** (or **Event…** in the toolbar's **New** pull-down). Give it a name, the kind, FEMA's
   disaster number if there is one, and its dates. The **datum offset** is only needed when high-water marks use a
   different vertical datum from the structures' elevations: it is added to the marks.
2. The event appears under **Events** in the sidebar, and SDE selects it. While it is selected, **Structures**, the
   **Map**, the **Summary**, and reports, letters and exports made from them cover only its assessments. New
   assessments also join the selected event. Its name appears under the page title. Click another event to select it,
   or click **All Structures** to see every event again.
3. To put existing assessments in it, click **All Structures**, tick them on the Structures list, then **Change ▾ >
   Set Event…**. In the editor, **⋯ > Set Event…** does the same for one assessment.
4. When an assessment's damage date falls between an event's dates and it is in no event, the editor offers to add it
   (**Add to Event**).

![An event in the sidebar](screenshots/84-event-in-sidebar.png)

Use **Event > Manage Events…** to rename or delete events. Deleting an event keeps its assessments, but removes their
event association. SDE remembers the selected event for each database. Cumulative damage still counts every event together
(chapter 14).

![The event summary](screenshots/88-dashboard-event.png)

#### Archive an event
When an event is finished, save it as its own database file. Choose **Event > Archive Event…** (or search for **Archive
event** with ⌘K), pick the event, and choose where to save the file. The file is an ordinary SDE database. It holds the
event's assessments and their structures, photos and documents, and everything SDE keeps only for itself: edit history,
quality checks, review comments, letters, status, appeals, compliance entries, tags, flood look-ups and high-water marks. It
also holds the reference data, thresholds, methods, cost data and tax factors, so it opens on its own and gives the same
results. Open it with **File > Open Database…** like any other.

A structure that also has assessments outside the event is copied into the archive and stays in this database. Photos
and documents are copied into the **attachments** and **documents** folders beside the archive file. Save each archive
in a new folder of its own and keep these files together. SDE refuses a folder that already holds a database. The
archive keeps assignments for this event and assignments that apply to all events.

SDE writes the archive under a temporary name, checks it, compares what is in it with what the event holds, and gives it
its real name only when everything matches. The notice afterward lists how many assessments, structures, photos,
documents and history rows it holds. **Stop** cancels the job and leaves no file. Nothing in this database changes.

To clear the event out as well, check **Move these assessments to Recently Deleted after archiving**. It is off by default.
SDE moves them only after the archive has been written and checked. Final and Letter sent assessments, and ones checked out
in a work package, can't be deleted, so they stay and the notice says so. Structures stay too. Restore the assessments
from **Recently Deleted** within 30 days if you change your mind.

---

## 3. Adding structures
There are four ways to add structures to SDE. Choose the one that matches where your information is now.

| The information is… | Use |
|---|---|
| Nowhere yet; you'll enter it as you inspect | [3.1 By hand](#31-by-hand) |
| In FEMA's SDE on Windows, or another copy of SDE for Mac | [3.2 From FEMA's SDE](#32-from-femas-sde-or-another-sde-for-mac) |
| In a permit or inspection system, a spreadsheet, or an assessor roll | [3.3 Inspections or parcels](#33-from-a-permit-system-spreadsheet-or-assessor-roll) |
| In a simple parcel spreadsheet, once | [3.4 Enterprise Import](#34-enterprise-import-femas-parcel-spreadsheet-import) |

### 3.1 By hand
1. Click **New** (+) in the toolbar and choose **Residential Structure** (⌘N) or **Non-Residential Structure** (⇧⌘N).
   **File > New Residential Structure** and **File > New Non-Residential Structure** do the same.
2. The editor opens on the first step. Go on to [chapter 4](#4-assessing-a-structure-step-by-step).

![The New pull-down](screenshots/83-new-menu.png)

Nothing is saved until you type something. If you open a new structure and close it immediately, no record is created.

### 3.2 From FEMA's SDE or another SDE for Mac
SDE reads three kinds of FEMA data: an **SDE export folder** (Export.json and photos, made by *Export SDE data* in
FEMA's SDE 3.0 or by SDE for Mac), a folder from the older **SDE 2.x**, and FEMA SDE 3.0's own database file,
**SDEDatabase.mdb**.

1. Get the data from the other computer: an export folder, or a copy of `SDEDatabase.mdb` together with the
   `attachments` folder beside it (that's where its photos are).
2. Choose **File > Import SDE Data…** (⌘I), or **Import SDE Data…** in the toolbar's **New** pull-down. Or open
   **Import & Export** (⌘8) and, on the **Import** tab, click **SDE Export Folder…** or **SDE Database (.mdb)…**. You
   can also drop the folder or `.mdb` file on the Import & Export page. A dropped spreadsheet opens **Import
   Inspections or Parcels** instead.
3. Under **Ready to import**, SDE lists what it found before anything is added. Untick anything you don't want.
4. Choose what happens **If a structure is already in your database**:
   - **Keep mine (skip it)**,
   - **Replace mine with the imported one**, or
   - **Keep both (import a copy)**.
5. Click **Import Checked**. A progress bar shows while it runs. **Stop** cancels it and nothing is imported. Assessments
   that are Final, Letter sent or checked out to another Mac are not replaced, and the result says so.

![The import preview](screenshots/32-import-preview.png)

### 3.3 From a permit system, spreadsheet or assessor roll
This import turns **inspections** into assessments and a **parcel list or assessor roll** into structures. You can
import an updated file at any time: only changes in that file are updated, and edits made in SDE are kept. For full
details, see [Importing inspections or parcels](IMPORTING.md).

1. **Export from the other system.** Save its report or search results as `.xlsx`, `.xls`, `.csv` or a shapefile's
   `.dbf`. Include a **record ID** that never changes (a permit, inspection or parcel number).
2. Choose **File > Import Inspections or Parcels…** (⇧⌘I) or the same item in the toolbar's **New** pull-down, or
   **Import & Export > Import > Other systems > Import Inspections or Parcels…**, and choose the file.
3. **Pick a profile.** A profile remembers how one source's files map to SDE. The first time, click **Start from an
   example** and pick the closest: **Generic inspections**, **County parcels** or **Accela (example)**. Next time, SDE
   picks your saved profile automatically.
4. **Say what the file is.**
   - **Source**: the system's name in your words, such as *Permits* or *County assessor*.
   - **Each record becomes** an assessment (inspections) or a structure (parcels).
   - **New records match** existing structures by record ID only, by parcel number, or by address.
   - **One row is** one building, or several: **A number of buildings in a column** or **A list of buildings in a
     column** makes one structure per building, told apart in the unit or the lot number (see
     [A record that covers several buildings](IMPORTING.md#a-record-that-covers-several-buildings)). The preview
     shows each building under its row of the file.
5. **Map the columns.** For each SDE field, pick the column it comes from, or type one value for every record (for
   example the cause of damage). Each mapped field shows an example from the file.
6. **Translate the file's words.** Text that isn't one of FEMA's choices is listed with how many records use it. Pick
   what each means, for example *Slab on grade* is **Slab - on - Grade**.
7. **Confirm the building value** if SDE asks. FEMA's market value is the building only, never the land. If the column
   is a total of land and building, every percent damaged would come out too low.
8. **Check the preview** at the bottom: each record shows whether it is new, an update, unchanged, ambiguous or can't
   be imported, with its projected result. Untick any you don't want, then click **Import**.
9. Click **Review the N in Structures →** to see just what came in. The **Last import** chip above the list shows the
   filter; click its × to see everything again.

![Mapping an import](screenshots/36-accela-mapping.png)

### 3.4 Enterprise Import (FEMA's parcel spreadsheet import)
FEMA's SDE has a simpler import that makes one structure per row of a parcel or GIS spreadsheet. SDE for Mac keeps it
for compatibility; for anything you will import again, use [3.3](#33-from-a-permit-system-spreadsheet-or-assessor-roll)
instead.

1. Open **Import & Export** and, on the **Import** tab, find **Structures from a parcel spreadsheet** under **Other
   systems**.
2. Click **Choose Spreadsheet…** and pick a `.xlsx`, `.xlsm`, `.xls` or `.csv` file (a shapefile's `.dbf` or `.shp` table also works). Choose the **Sheet** and whether the **First row
   has the column names**.
3. Match columns to fields, or pick a **Saved mapping**.
4. Click **Create Checked Structures**. SDE warns about rows that look like a structure already in the database (same
   parcel or address). **Stop** cancels the import if you click it before the structures start to be saved.

### 3.5 Adding coordinates
Structures need a latitude and longitude to appear on the map and in GIS files. Add coordinates in any of these ways:

- [Look them up online](#8-looking-up-locations-and-flood-data-online) from the address.
- [Click each one on the map](#the-map) with **Set location**.
- Use a photo's GPS position ([chapter 5](#5-photos)).
- Add them in bulk with a spreadsheet:
  1. **Import & Export > Field Work > Coordinates > Save Coordinates Spreadsheet…**
  2. Fill in the **Latitude** and **Longitude** columns, by hand or with a geocoder.
  3. Click **Read Coordinates…**. SDE shows each structure's coordinates **Now** and **From spreadsheet**. **Stop** cancels a long read.
  4. Untick anything wrong and click **Save Checked Coordinates**.

---

## 4. Assessing a structure, step by step

### Opening the editor
On **Structures**, double-click a row, or select it and press Return or click **Open** in the inspector. The editor
has three areas:

- **The sidebar** lists the assessment's eight steps, numbered. A count beside a step shows how many of its fields are
  left to check, in red when one is required.
- **The fields** for the current step appear in the middle.
- **The result** on the right: the **Percent Damaged** and FEMA's result, the bar with the 50 percent line, the values
  behind them, and **To Check**, which lists what is still missing.

The toolbar above holds the save state, the status pop-up (such as **Draft**, see [Statuses](#statuses)), **Previous
Step** and **Next Step**, the comments button, the **Assessments** and **Reports** pull-downs, and **⋯** (More), which
has the rest of the assessment's commands.

![The editor's Result step](screenshots/16-editor-result.png)

Move between steps by clicking them in the sidebar, using the **Previous Step** and **Next Step** buttons in the
toolbar, or choosing **View > Previous Step** (⌥⌘[) or **Next Step** (⌥⌘]).
Click the arrow (‹) beside the address in the toolbar to return to the list. Hold the pointer over a field's name for
a short explanation; the **?** next to it explains what to enter and identifies the relevant page of FEMA's SDE User
Manual.

When you change something that makes other fields irrelevant, SDE clears them, as FEMA's SDE does. For example,
changing the cause of damage away from flood clears the flood details.

### Entering values faster
- **Return** in a one-line box or a closed drop-down moves to the next field in the step. In **Notes**, Return starts
  a new line.
- **⌘D** fills the field you are in with the last value you entered for that field since you opened this database. A drop-down is left alone when that value is not one of its choices, such as a county from another state.
- **A field's history button** (beside the field's name, on a field that has been changed) shows who last changed it,
  when, and what it was before.
- **Building presets** keep the Building step's choices under a name, for rows of similar buildings. Choose **⋯ > Save
  Building as Preset…** to name the current choices, and **⋯ > Apply Building Preset…** to set them on another
  assessment. **New ▾ > Structure from Building Preset…** on Structures starts a new structure with a preset already
  applied. A preset leaves out any field left blank.

### Step 1: Location & owner
The address, parcel number, owner, owner's phone numbers, the mailing address if it differs, and the latitude and
longitude. **Look up online…** fills in the coordinates from the address ([chapter 8](#8-looking-up-locations-and-flood-data-online)).

### Step 2: Building
- **Structure type** and **Number of stories**.
- For homes: **Residence type**, **Foundation**, **Superstructure**, **Roof covering**, **Exterior finish** and
  **Heating & cooling**.
- For other buildings: **Structure use**, **Sprinkler system** and **Conveyance (elevators)**.
- **Year built**, **Construction quality** and **Notes about the structure**.

### Step 3: Inspection
- **Inspector**, **Inspector phone** and **Inspection date**.
- **Date damage occurred** and **Cause of damage** (with **Describe the cause** for *Other*).
- For floods: **Flood duration** with its units, **Flood elevation** and **Depth above lowest floor**.
- **Damage undetermined**, with the **Reason damage is undetermined**, when the building couldn't be assessed.

### Step 4: Flood zone
**NFIP community ID**, **Community name**, **FIRM panel number**, **Panel suffix**, **FIRM panel date**, **FIRM zone**,
**Base flood elevation (BFE)**, **Regulatory floodway**, **Elevation of lowest floor** and **Datum**. **Look up
online…** proposes values from FEMA's National Flood Hazard Layer for you to confirm.
**Elevation certificate…** reads these values from a filled elevation certificate (see
[Elevation certificates](#elevation-certificates)).

### Step 5: Cost & depreciation
1. **Square footage.** Add the building's footprint as shapes (**+ Rectangle**, **+ L-shape**, **+ T-shape**,
   **+ U-shape**) with lengths, widths and stories, or **+ Type a total**.
2. **Base cost per sq ft**, **Geographic adjustment**, **Cost data source** and **Cost data date**.
3. **Cost adjustments**: features that add to the replacement cost. The list depends on the type of building.
4. **Additional adjustments**: anything else that belongs in the replacement cost, up to seven lines.
5. **Condition rating**, which sets the **Depreciation**. If you choose *Other*, say why.

The step shows the arithmetic: base cost × square footage × geographic adjustment, plus adjustments, gives the
**Replacement cost**; minus depreciation gives the **Actual cash value (pre-damage)**.

### Step 6: Damage by element
For each part of the building, estimate how much is damaged: 0 percent means untouched; 100 percent means it must be
fully replaced. FEMA's tables set each part's share of the replacement cost (**Share**). This step shows each
element's cost and damage, as well as the total.

- On a slider, the keys **0** to **4** set 0, 25, 50, 75 and 100 percent.
- To paste a column of percentages from a spreadsheet, copy it, click the first damage box to fill and paste. The values
  go into that row and the rows below it, one per line (**40**, **40%** or **12.5**). If a line isn't a number, or
  there are more values than rows, SDE pastes nothing and says why. **Undo** takes the whole paste back.
- **Using a depth table** (if your community made one in **Settings > Depth tables**):
  1. If there is more than one, choose the table beside **Suggest from Depth Table**.
  2. Click **Suggest from Depth Table**. SDE fills in the values your table gives for the depth above the lowest floor,
     each marked **Suggested**.
  3. Look at each one, then click **Accept**, change it, or click **Accept All**.

  An assessment can't be made Final while any suggestion is still unaccepted, because a suggestion is not an
  inspector's judgment.

![Damage by element](screenshots/15-editor-damage-by-element.png)

### Step 7: Result
Choose the two numbers the percent damaged is based on:

- **Value of the building (before damage)**: **Computed actual cash value** (from step 5), a **Professional market
  appraisal** (the structure only, from a licensed appraiser), or the **Adjusted tax assessed value** (the tax assessed
  value × the **Tax factor adjustment**, which turns assessed value into market value).
- **Cost of repairs**: **Computed damages** (from step 6), a **Contractor's estimate**, or the **Community's estimate**.

**Pre-existing improvements** is recorded for the report; FEMA's calculation doesn't use it.

### Step 8: Photos & notes
Photos ([chapter 5](#5-photos)), notes (with **Insert Snippet**), and **Your fields**.

### When is an assessment finished?
Check **To Check** in the result panel. Required fields appear first, and a count beside the heading shows how many
remain (for example, **2 required**). When no required count appears, everything FEMA's SDE requires has been entered.
**Nothing missing** means no required or recommended fields remain. You can add optional details, such as the owner's
mailing address, later.

When the result is **Data Entry Incomplete**, the hint under the percentage names what FEMA's calculation is waiting
for, such as **Square footage** or **Professional market appraisal**, and each one is listed under **To Check** and
counted on its step.

### Why this number
**Why this number** under the result lists each step of FEMA's calculation in plain English, from the replacement cost
to the percent damaged. For a **Close** result, **What would make it substantial** shows the repair cost, the building
value or one element's % damaged at which the result would cross the threshold, one input at a time with everything
else as entered.

### More than one assessment of a structure
In the editor, the **Assessments** pull-down in the toolbar lists every assessment of the structure. **New Assessment
of This Structure** starts another one, for example for a re-inspection or a later event.

### Copying from a similar building
For rows of similar buildings, open the new assessment and choose **⋯ > Copy from Another Structure…**. Pick the
structure and tick the steps to copy. The location, owner and damage are never copied.

---

## 5. Photos

### Adding photos
1. Open the assessment and go to **Photos & notes**.
2. Drag photos onto **Drag photos here**, or click **Choose Photos…**. JPEG, PNG and HEIC (the iPhone's format) all
   work; HEIC photos are converted to JPEG.
3. If a photo has a GPS position or a date, SDE offers **Use as the Structure's Location** and **Use as the Inspection
   Date**. Click **Not Now** to skip.

### Order, report photo and descriptions
- Reports show the photos in their order, with the starred **Report photo** first. Drag a photo by its handle, or use
  the arrows, to change the order. **Use on reports** stars a photo.
- Type a **Description** under each photo; it appears on the reports.
- **Remove** moves a photo to Recently Deleted, so it can be restored for 30 days.

![Photo order](screenshots/61-photo-order.png)

### Quick Look
Click a photo, or select it and press Space, to see it large. The arrow keys step through the photos, and Space or Esc
closes it. Zoom up to 8 times with a pinch, ⌘+ and ⌘−, and return to the whole photo with ⌘0. When there is more than
one photo, a filmstrip of thumbnails under the photo jumps to any of them. **Side by Side** shows a second photo next
to the first: Command-click a thumbnail, or right-click it and choose **Compare With**. **Single Photo** goes back.

### Marking up a photo
Click the pencil at the top of a photo to draw on it: a **Water line** where the water reached (with an optional
label such as "Water 2 ft 6 in"), an **Arrow**, a **Box**, an **Ellipse** or **Text**.

1. Choose what to draw and a color. A water line is blue and the others red unless you pick a color.
2. Drag across the photo: along the water line, from an arrow's tail to its point, or from one corner of a box or
   ellipse to the other. For text, type the words first, then click where they go.
3. **Undo** takes back the last change and **Clear All** takes every mark off. Click **Save**.

The original photo file never changes. The thumbnail, printed reports and marked-up copies in the submission folder
show the marks; FEMA's export keeps the original photo. You can view marks on a Final or Letter sent assessment, but
you can't change them.

![Photo markup](screenshots/61b-photo-markup.png)

### Matching a whole folder of photos to structures
When field teams bring back a folder of photos:

1. Open **Import & Export > Field Work > Photos** and click **Match a Photo Folder to Structures…**.
2. Choose the folder. SDE matches each photo by a record ID, parcel number or address in its file name, or otherwise
   by its GPS position (within 40 metres).
3. Check the list (**Photo**, **Structure**, **Why**, **Distance**). Photos that match no structure, or two structures
   equally, are left out.
4. Click **Attach Checked Photos**.

---

## 6. Reviewing, locking and undoing

### Statuses
Every assessment has a review status. Set it with the status pop-up in the editor's toolbar, which shows the current
status, such as **Draft**:

| Status | Meaning |
|---|---|
| **Draft** | Being entered. Every new assessment starts here. |
| **Reviewed** | Someone has checked it. |
| **Final (Locks It)** | The determination is made. Nothing can change it. |
| **Letter Sent (Locks It)** | The owner has been told. Set by **Mark as Sent…** after writing letters. |
| **Appeal** | The owner has appealed and it is being reconsidered. |

The Structures list has a **Status** column and a status filter under **Filters**, so you can list everything not yet
Final.

### The Review page
Use **Review** (⌘4) to work through assessments before making them Final. The page follows the event selected in the
sidebar. Its sidebar count is the number of assessments in review (Draft or Reviewed). A red warning sign and number
beside it count the open errors and warnings from the quality checks, which SDE runs again in the background a few
seconds after anything changes.

- **Queue** lists the assessments in review, the ones with the most problems first. Each row shows the result, how
  many quality checks found something (**Checks**, with errors in red) and how many comment threads are open
  (**Comments**). Choose another status in the toolbar, or **Every status**. Click a column's header to sort by it. Double-click a row to
  open the assessment; closing it brings you back to Review.
- **Checks** (the toolbar's Queue | Checks switch) lists what the checks found, grouped by check; hold the pointer
  over a check's name to see what it looks for. Errors, such as an
  inspection dated before the damage, should be fixed before you export. Check the warnings and notes as well.
  - A check with many findings lists the first 50. **Show 100 More** under them adds the next ones.
  - **Go to field** opens the assessment at the field to fix.
  - When something doesn't need fixing (two units on one parcel, say), click **Set Aside…** and say why.
  - Tick **Show Set Aside** in the toolbar to see them with their reasons. **Bring Back** lists one again.
  - Setting aside and bringing back are kept in the history.
- Select an assessment in the queue to see its open checks (**Show** opens the field) and its **comments** in the
  inspector at the right. Write a comment for
  the inspector or other reviewers, **Reply** to one, and **Resolve** it when it is settled. In the editor, the
  comments button in the toolbar (or **⋯ > Comments…**) shows the same threads. A comment about a field links to it.
- **Next Unreviewed** (⇧⌘U) opens the next Draft or Appeal assessment after the open one, and starts over at the top
  after the last. It says so when nothing else is waiting for review.
- **Mark Reviewed** (in the toolbar) sets the ticked assessments (or the selected one) to Reviewed. Final and Letter
  sent assessments are left alone. **Check Again** runs the checks again.
- The status bar under the list shows how many assessments, open checks and open comments there are.
- **Pick a Sample…** picks a share (10 percent to start) of each inspector's assessments in the event for a second
  review, at least one each. Final, Letter sent and already picked assessments are left out. Tick **Sample** beside the
  status filter to list the picked assessments of any status. The line beside it, such as "12 of 20 sampled reviewed",
  counts the ones marked Reviewed or Final since they were picked.

Seven more checks look for slips in the numbers: repairs that cost more than replacing the structure, every element at
the same percent, cost data more than 3 years older than the damage, a photo dated before the damage, a square
footage far from similar structures', an adjusted tax value with no factor (the value would be $0, so this is an error),
and a percent that was rounded up to 50 while FEMA's result is not substantially damaged. The years and the
square-footage limits are in **Settings > Methods**.

A photo taken more than 200 m from its structure is also flagged, since it may be attached to the wrong structure. The
limit is in **Settings > Methods**. SDE keeps a photo's GPS position when you add it in the editor, from a photo folder
or from the phone form (the phone's browser sometimes leaves the position out). Photos with no kept position aren't
checked, and Review lists them as **not checked** ("Not checked for 3 of 40 photos").

Two checks compare with data from outside SDE: the **flood map zone** check (does the FIRM zone match what FEMA's
flood map shows at the structure?) and the **high-water mark** check (is the flood elevation near what nearby marks
suggest?). Checking never goes online by itself. It uses what SDE has kept:

- Every time SDE looks a structure up on FEMA's flood map (**Look up online**, the look-up for checked structures, or
  **Check Online** here), it keeps what the map said, whether or not you apply the values. The structure's own FIRM
  fields stay as entered. If the structure has moved more than about 25 m since the look-up, the kept answer is too old
  to use, and the check says "moved since the flood lookup" until you look it up again.
- High-water marks loaded in the flood depth tool are kept with their event (see
  [Flood depth from high-water marks](#flood-depth-from-high-water-marks)).

When there is nothing kept for some structures, the check is listed as **not checked**, for example "Not checked: no
stored flood lookup" or "Not checked for 3 of 40 structures", so a quiet Review page is never mistaken for a clean
one. **Check Online** on that line looks the data up, a step you choose. From a terminal, `sde qa` uses the same kept
data, `sde qa --marks FILE` uses a marks file instead, and `sde qa` ends with a "Not checked" line (this never changes
its exit code).

The `sde` command is part of the packaged SDE app. To use it from Terminal, choose **Help > Install Command Line
Tool…** and click **Copy Command**, then paste the line into Terminal and press Return. It asks for your password,
because it links `sde` into `/usr/local/bin`; SDE never does this for you. A copy of SDE that is not the packaged app
says so instead. Run `sde` with no arguments to see all its commands.

![The Review page](screenshots/110-review.png)

### Locks
A **Final** or **Letter sent** assessment can't be changed in the editor, by bulk changes or imports, or from the phone
form. To change it, choose another status from the status pop-up. SDE asks for a reason and records it in the history.

![A Final assessment](screenshots/53-editor-final.png)

### History
**⋯ > History…** in the editor shows who changed what and when, including bulk changes, imports and changes made from
a phone. A change can be reversed from the history with **Undo this change**. Once the assessment has been marked
Reviewed, tick **Changed since Reviewed** to list only the fields changed after that.

![Edit history](screenshots/54-editor-history.png)

Every time an assessment is made Final, SDE also keeps a **Final snapshot**: the numbers it was calculated from, the
result with each step of the calculation, the app version, and a fingerprint of FEMA's cost tables. History shows
"Final snapshot kept" with its time. If you reopen the assessment and make it Final again, a second snapshot is added;
earlier ones are never replaced. **Save Snapshot As…** in the History sheet writes the latest one as a JSON file for an
auditor. Snapshots stay with the assessment in Recently Deleted. Earlier snapshots stay at the office during
checkout. Check-in brings back snapshots created in the field and keeps the office's audit history.

### Activity
**Edit > Activity…** (or ⌘K, then "Activity") lists every batch of changes, newest first: bulk edits, imports, depth
applies, merges and calls by AI assistants, with who made it, when, and how many assessments and changes it touched.
Pick one to see each change, then click **Revert** to put the values back. SDE asks first, then says how many it put
back. Values changed again since are left as they are, and Final, Letter sent and checked-out assessments are skipped,
so a batch with any of those left stays on the list with Revert until they are put back. A batch that is fully put back
shows **Reverted**.

Revert puts back changed values only. Assessments or structures an import created, photos and statuses stay as they
are, and the note under the list says so. A batch that changed nothing Revert can put back has no Revert button, and
the note says why. Undoing a merge puts both structures back as they were, and is refused if either was changed since.
The list shows the newest 100 batches; **Show Older** adds 100 more.

### Undo and redo
In the editor, **Edit > Undo** (⌘Z) and **Edit > Redo** (⇧⌘Z) step back and forward through your changes, the
square-footage shapes included.

### Recently Deleted
- To delete a structure or assessment, use **⋯ > Move to Recently Deleted** in the editor, or right-click its row on
  Structures.
- Deleted items stay in **Recently Deleted** (at the bottom of the sidebar, ⌘7) for 30 days. Click **Restore** beside
  one to bring it back, or **Delete Now…** to remove it for good. **Empty Recently Deleted…** in the toolbar removes
  everything there.
- To keep them longer or shorter, choose **Settings > Backups > Keep deleted items for**. The choice belongs to the
  database, so it applies on every Mac that opens it, and to what's in Recently Deleted now, counted from when each item
  was deleted. A shorter time removes older items the next time the database is opened.

---

## 7. Working with many structures

### Finding structures
- **Search** (the field in the toolbar, ⌘F): type part of an address, owner, parcel number or record ID.
- **The groups under Library** in the sidebar (**Substantially Damaged**, **Near Threshold**, **Not Substantial** and
  **Incomplete**) show only the structures with that result.
- The pop-ups above the table:
  - **All Types**: residential, non-residential or both.
  - **All Sources / Imported / Entered in SDE**: shown once anything has been imported.
  - **Filters ▾**: **Inspected from** and **to**, **Damaged at least** and **at most** (percent), **Street**, **ZIP
    code**, **Parcel number** and **Status**. **Clear Filters** removes them. Filters are remembered.

The status bar under the table says how many structures are shown and how they are sorted, or how many are checked.

### Grouping the list
**Group by** above the table lists the structures in groups by **Status**, **Team**, **Tag** or **Determination**
(**None** turns it off). The status bar says what the list is grouped by. A structure with several tags is listed
under its first tag. Sorting still works inside each group.

To change a structure's **Status** or **Team** without opening it, double-click that cell and pick a value.

### Sorting, columns and saved views
- Click a column heading to sort by it. **The order you see is the order reports print in.**
- **Columns ▾** shows or hides columns such as ZIP, parcel, FIRM zone, source record and last changed.
- **Views ▾ > Save View…** saves the current search, filters, sort and columns under a name, for example
  *Not yet Final on Main Street*. Pick it from **Views ▾** later.

### Checking structures
Tick the box at the start of each row, or tick the box in the heading to select every structure shown. **Change ▾,
Reports ▾ and Export ▾** (above the table on the right) act on checked structures. **If none are checked, they act on
every structure shown.**

### Setting one field on many structures
1. Check the structures (or filter the list to them).
2. Choose **Change ▾ > Set a Field…** (or **Edit > Set a Field on Checked Structures…**).
3. Pick the field and the value, check the preview and apply.

Final assessments are skipped. The whole change is one entry in each assessment's history, so it can be undone there.

![Set a field on many](screenshots/58-bulk-edit.png)

### Filling in tax factors by year
When the building value is the **adjusted tax value**, the **Tax factor adjustment** must be filled in, or the value is
$0. Choose **Change ▾ > Set Tax Factors…**, enter the factor for each damage year, and SDE lists the assessments it
would fill in: those valued by adjusted tax value, with the factor blank, and a factor set for the year of their damage
date. **Set Factors** fills them in as one batch in History, which **Revert** can undo. Final and Letter sent
assessments are skipped. The table of years is kept with the database, so the next event starts from it. When there
is nothing to fill in yet, such as before any structures are in, the button reads **Save Table** and saves the table
alone.

### Search and replace
**Change ▾ > Search and Replace…** (or **Edit > Search and Replace…**) replaces text in the same fields FEMA's SDE
allows, with a preview before anything changes.

### Applying cost data
SDE includes no cost data. If your community has a cost schedule, bring it as a CSV file and apply it to many
assessments at once.

1. In **Settings > Cost data**, choose **Import CSV…**. The first row names the columns: **Structure type**
   (Residential or Non-Residential) and **Cost per sq ft** are required. **Residence type**, **Stories** and
   **Structure use** are optional and use the names SDE's own lists show; leave one blank to mean any. A row with a
   residence type is for residential structures, and one with a structure use is for non-residential ones.
2. Every problem is listed by row (an unknown structure type, a cost of zero or less, a repeated combination). A file
   with any problem is not imported; fix it and choose it again. Then give the set a name, a year, a source and, if
   it has one, a geographic factor.
3. Check the structures, or show one event, and choose **Change ▾ > Apply Cost Data…**. Pick the set. SDE shows each
   assessment's base cost and percent damaged before and after, and how many results cross the database's threshold
   (50% unless **Settings > Methods** sets a lower one). Nothing is saved yet.
4. Choose **Apply Cost Data**. Each assessment gets the most specific row that fits its building (a residence type or
   use counts more than the number of stories), the set's name and date as its cost data, and the set's geographic
   factor if it has one. Assessments are recalculated.

Final, Letter sent and checked-out assessments, and structures the set has no row for, are left alone and counted. The
whole change is one entry in each assessment's history. Deleting a set later does not change any assessment.

### The command line
Once **Help > Install Command Line Tool…** has linked `sde` ([Review](#the-review-page)), it can work through many
assessments from Terminal. Add `--json` to print list, show, validate, calc, recalc, events and qa as JSON, and
`--db PATH` to choose a database.

- `sde recalc [--event NAME-OR-ID | ASSESSMENT-ID...] [--save]` lists the assessments whose stored values would change
  on recalculation, as **Recalculate…** on the Summary does. Nothing is saved without `--save`, which saves one batch
  in the history.
- `sde edit ASSESSMENT-ID FIELD=VALUE...` changes fields on one assessment, checked the way the phone form and AI
  assistants are, and saves them as one batch.
- `sde calc INPUT` runs FEMA's calculation on a `.json` file (one input), or on every row of a `.csv` or `.jsonl`
  file (one result per row).

Run `sde COMMAND --help` for the options of each.

### Right-clicking a row
**Open**, **Copy from Another Structure…**, **Set a Field on the Checked Structures…**, **Set Event for the Checked
Structures…** and **Move to Recently Deleted**.

### Field teams and routes
Use the **Assignments** page to assign structures to field teams and prepare a driving order, route sheet and
worksheets. When an event is selected in the sidebar, the page shows that event's assignments.

1. Click **New Team…** in the toolbar and give the team a name, its members and a color.
2. On Structures, check the structures (or filter the list) and choose **Change ▾ > Assign to Team…**, or select
   structures on the map and click **Assign to Team…**. Pick the team and, if you like, the event.
3. On **Assignments**, choose the team in the list at the left. **Order Route** puts its structures in a short
   driving order (straight-line distance); structures without coordinates go at the end. Double-click a structure to
   open its assessment.
4. **Route Sheet…** saves a one-page list of the stops, and **Worksheets…** a page per structure with a short code the
   phone form's search accepts and a small map around it (from the map's background, when it has one). The pin beside
   a structure opens directions in Maps. **⋯ > Keep Map Offline…** keeps the map of the team's area on this Mac for
   the field. **⋯ > Edit Team…** and **Remove Team…** change or remove the team (or right-click it in the list).
5. As the team works, set each structure's **Status**: Assigned, Visited, Done or Skipped. The team's line shows how
   many are assigned, assessed and done (so does the status bar), and the Summary has a **Field teams** chart with
   the same numbers.
6. To take structures off a team, check them and click **Remove from Team…** (in the toolbar, or right-click).
7. **More > Split Among Teams…** shares the checked structures between teams you choose, or the event's unassigned
   ones when none are checked. Each team gets structures close together, and the counts differ by at most one. The
   sheet shows each team's count and route length first. **Assign** then assigns them as one batch in the history and
   puts each team's route in order.

![Assignments](screenshots/115-assignments.png)

### Work packages: assessing on another Mac without a connection
A work package takes assessments to a Mac in the field and brings the work back.

**At the office**
1. On Structures, check the structures (or filter the list) and choose **Export ▾ > Work Package for the Field…**.
   Final and Letter sent assessments, and ones already out, are left out.
2. Type who takes it (**Checked out to**) and click **Save Work Package…**. SDE writes a `.sdework` file with the
   assessments, their structures, photos and documents.
3. Until the package comes back, those assessments are read-only here. The editor says where they are.

**In the field**
1. Choose **File > Open Work Package…** and choose the file. SDE opens the package as its own database, with a banner
   across the top.
2. Work as usual, without a connection.
3. When you're done, click **Send Back to the Office…** in the banner and save the file.

**Back at the office**
1. On **Import & Export > Field Work**, under **Work packages**, click **Check In a Work Package…** and choose the file. The field's
   work replaces the copies here, and History shows each change as the field made it. If an assessment was made
   Final in the field, its Final snapshot is available in History after check-in.
2. An assessment someone changed here meanwhile, or took back early, isn't checked in; SDE lists it.

**Taking back early.** If the package won't come back, click **Take It Back…** in the editor, or **Take Back…** on
Import & Export for a whole package. You can edit the assessment at the office again, but the package can no longer
check it in. If the package does return later, use **⋯ > Copy from a Work Package…** in the editor and tick the field
values to copy over.

![A checked-out assessment](screenshots/116-editor-checked-out.png)

---

## 8. Looking up locations and flood data online
SDE can propose:

- **coordinates** from the address, using the U.S. Census Bureau's geocoder, and
- **flood data** from FEMA's National Flood Hazard Layer (NFHL): the flood zone, floodway, base flood elevation, FIRM
  panel, suffix and effective date, and the community ID.

An internet connection is required. The address is sent to the Census Bureau and the coordinates to FEMA; nothing else
leaves your Mac. SDE doesn't change any values until you confirm them.

### For one structure
1. Open the assessment and go to **Location & owner** or **Flood zone**.
2. Click **Look up online…**.
3. SDE shows each **Field** with its value **Now**, the value **Found Online**, and where it came **From**.
4. Tick the values you want and click **Apply Checked Values**. The history notes where they came from.

![Online look-up](screenshots/63-auto-fill.png)

### For many structures
1. On Structures, check the structures (or filter the list).
2. Choose **Change ▾ > Look Up Flood Data Online…**. SDE looks them up a few at a time.
3. Review the results, tick the ones you want and click **Apply Checked Values**.

**Addresses that fit several places.** When an address fits more than one place, such as the same street address in
two towns, the Census geocoder sends them all. SDE then holds the first for review instead of filling it in. It shows
the address you entered, the address Census matched and how many places fit, with **Accept** or **Skip** for each.
Nothing is applied until you accept it, and adding the town, state or ZIP code usually leaves one place. In the
many-structures review you can click **Accept All Matches**. Flood data is looked up after the coordinates are saved,
so run the look-up again once you have accepted a match.

**Check before you rely on it.** The NFHL is FEMA's online flood map. It can differ from the effective FIRM your
community has adopted (for example while a map revision is pending), so confirm against the effective FIRM.

### Elevation certificates
SDE reads FEMA's fillable elevation certificate (FEMA Form FF-206-FY-22-152) once a surveyor has filled it in.

1. Open the assessment, go to **Flood zone** and click **Elevation certificate…** (or choose **⋯ > Elevation
   Certificate…**).
2. Choose the PDF. SDE lists each **Field** with its value **Now** and the value on the **Certificate**: the location,
   community ID, FIRM panel and suffix, base flood elevation, first floor elevation and datum. Values that already
   match are left unticked.
3. If the address on the certificate doesn't match the structure, SDE says so. Check you chose the right certificate.
4. Tick the values to use and click **Save**, or click **Keep the PDF Only** to keep the certificate without changing
   any value.

On a Mac, a scanned certificate is read by text recognition instead. SDE takes the base flood elevation, the C2 datum, the building diagram number, and the elevations of the bottom floor and lowest adjacent grade only when the label and one number are on the same line (or the number is alone on the next line). The sheet says the values came from a scan, and none is ticked until you have checked it against the certificate, because recognition can misread digits. Check boxes can't be read from a scan, so a datum is filled only when the line names one, and feet are assumed (with a note) when no unit is written.

If SDE can't read the PDF at all, for example a scan with no recognizable values or a copy printed to PDF, it shows an entry sheet instead. Type the
values from the certificate and click **Save**. Either way, SDE keeps the PDF with the structure and records the
changes in history as an EC import.

![Elevation certificate](screenshots/64b-elevation-certificate.png)

#### A folder of certificates
To import many certificates at once, go to **Import & Export**, open the **Field Work** tab and click **Import a Folder
of Elevation Certificates…**. Choose the folder. SDE reads every PDF in it (you can stop it) and matches each one to a
structure by the address in section A2.

The review sheet has one row per file with the **Address read**, the **Structure** it matched, how many values would
change and a box. Open **Proposed changes** on a row to see them. A file that matches one structure is checked if it
would change something. A file that matches several structures lets you choose one from the list. A file with no match,
no address, or no readable form data (a scan, a copy printed to PDF, a damaged file) is listed with the reason and can't
be checked. Import those one at a time from the assessment. If two files are for the same structure, the second starts
unchecked.

Click **Import Checked Certificates**. Final, Letter sent and checked-out assessments are skipped, and SDE says how many.
All the changes are one EC import in history, so **Revert** puts the values back. It leaves the PDFs with the
structures; remove one from the structure's documents if you don't want it.

### Flood depth from high-water marks
SDE can estimate flood depth at each structure from the water-surface elevation.

1. On Structures, check the structures (or filter the list), then choose **Change ▾ > Flood Depth from High-Water
   Marks…**. For one structure, use **⋯ > Flood Depth from High-Water Marks…** in the editor.
2. Choose where the water surface comes from:
   - **High-water marks file**: a CSV or GeoJSON file with each mark's latitude, longitude and elevation in feet
     (USGS exports read as they are). Say which datum the marks use when the file doesn't.
   - **USGS high-water marks**: click **Load USGS Events**, choose the event and the states, then **Download Marks**.
     This needs an internet connection; SDE asks USGS's Short-Term Network for the marks.
   - **Water-surface grid**: a GeoTIFF of water-surface elevations (not depths), in feet or metres.
3. **Options for marks** sets how far to look (**Search radius**), how many of the **Nearest marks** to use and the
   **Worst quality** of mark to trust.
4. SDE proposes the flood elevation and the depth above the lowest floor for each structure, with a **Confidence** and
   **How** it got there. Structures with no lowest floor elevation, or too far from any mark, say why.
5. Tick the depths to use and click **Save Checked Depths**. The history lists them as the depth tool's.

Marks loaded from a file or from USGS are kept with the event while **Keep these marks with the event** is ticked (it
is at first). When the structures aren't all in one event, the choice reads **Keep these marks for every event**, and
the marks are used for any event without marks of its own. Loading new marks replaces the ones kept before. The next
time the depth tool opens for that event, the kept marks are loaded already, with where they came from and when, and
**Remove Stored Marks** forgets them. Kept marks are also what the Review page's high-water mark check and the map's
water surface use. They stay on your Mac and are never exported.

The map uses one vertical datum for the entire grid. A structure can use a different local set of compatible
marks, so the two estimates can differ if the event has marks in more than one datum. Check the datums before
using the depths. If SDE reports oversized blocks in a GeoTIFF, export the single band you need as a tiled GeoTIFF
in QGIS. Tiles of 256 by 256 pixels keep each read small.

**Check the marks** tries each mark against the others nearby and says how far off its estimate is on average. It lists
the marks that miss their neighbors by more than 1 ft, with the size of the miss.

When an event's marks use a different datum from your elevation certificates, set the event's **datum offset** (see
[Events](#26-events)). To look it up, turn on **Settings > Online services > NOAA VDatum (NGVD 29 to NAVD 88 offset)**,
then click **Look Up Offset Online…** in the event's settings. SDE asks NOAA's VDatum for the offset at the center of the
event's mapped structures, sending only a latitude and longitude rounded to about 1 km, and asks you to confirm the
offset before it fills it in.

![Flood depth](screenshots/65b-flood-depth.png)

---

## 9. The map and the summary

### The map
**Map** (⌘2, or **Map** in the toolbar's switch) shows every structure that has coordinates, colored by its result,
over a background map and any layers you add.

What a click does depends on the mode selected in the toolbar. Its tooltip explains what clicking and dragging do.
Options for the selected mode appear in a bar above the map:
- **Open**: click a dot to open that structure's assessment, or click a layer's shape to see its values. Hold ⌘ and
  drag to select structures.
- **Select**: click a dot or drag a box to select structures (hold ⌘ to add to the selection). **Select in** picks a
  layer to select its shapes instead. **Draw an Area** selects what is inside the corners you click (double-click or
  press Return to finish). **Lasso** does the same by dragging a freehand outline (let go to finish, Esc to cancel). **By Attribute…** selects by the values of fields, for example *flood_zone = AE* and
  *land_value > 30000*.
- **Set Location**: pick the structure under **Structure to place**, then click where it is on the map.
- **Measure**: click points to measure a distance, or choose **Area** for an area and its perimeter. Double-click or
  press Return to finish; Delete takes back the last point. Distances are measured along the earth's surface, areas on
  an equal-area projection.

Selected structures are also checked in the Structures list. Use the status bar under the map to act on them: **Show
in Structures**, **Set a Field…**, **Assign to Team…**, or **More** for **Reports**, **Add to Web Map…** and **Copy
Values…**. The status bar also shows the result of the last action.

Right after you draw an area (box, polygon or lasso) that selects structures, **Save as Zone…** names it and keeps it
with this database. The **Zones** button in the toolbar lists the saved zones. Tick a zone to outline it on the map
(both the interactive and Classic maps), rename it by editing its name, or delete it. **Select** checks the structures
inside it now, and **Assign to Team…** gives those structures to a team the same way a selection does. The list shows
the zone's team, but nothing is assigned until you ask, so structures added later are not assigned on their own.

When the map has focus, use the arrow keys to move it and = and - to zoom. On the interactive map, **]** and **[** step
through the structures in address order (the map says which one, and brings it into view), and Return opens it. In the toolbar, use the zoom buttons or
**Show All Structures** (the house) to change the view. **Bookmarks** saves a view so you can return to it. Choose
**More > Background Map** to select USGS topographic map, USGS aerial imagery, OpenStreetMap or no background.

The map is drawn with MapLibre, which uses the Mac's graphics card. **More > Interactive Map (MapLibre)** switches it
off and on; with it off, the Classic map draws instead, and SDE remembers the choice. Drawing and changing shapes
(**Edit**) works on either map. If the interactive map can't start, SDE shows the Classic map and says why;
choose **More > Interactive Map (MapLibre)** to try again.

Labels (addresses, or a layer's label field set in **Style…**) sit above the dots and on the shapes. Where labels would
overlap, some are left out until you zoom in.

![The map with a parcel layer and FEMA flood zones](screenshots/56-map.png)

#### Layers
Click **Layers** beside the map. The list shows the top layer first; click **+** to add a layer:
- **Add Layer > From a File…** reads a Shapefile (or a .zip holding one, as counties often send them), GeoJSON,
  GeoPackage, or CSV with latitude and longitude (or WKT).
  SDE copies the shapes into a GeoPackage next to the database (`sde.sqlite.layers.gpkg`), which QGIS and ArcGIS
  open too.
- **Add Layer > From an ArcGIS Web Address…** downloads a FeatureServer or MapServer layer for the area in view.
- **Add Layer > FEMA Flood Zones** draws FEMA's National Flood Hazard Layer over the map.
- Each layer's **⋯** menu has **Style…** (one color, by category or by number range, labels, and the scales it shows
  at), **Attribute Table**, **Zoom to Layer**, **Move Up**, **Move Down** and **Remove…**. **Opacity** fades it.
- **Style…** under **Structures** colors the dots by result (the default), status, team, event or any field.
- **Markers**, **Clusters** and **Heat map** on the legend card (bottom left of the map) switch how the structures are
  drawn, like **Show as** in the side panel. They stay on the card when the legend is folded.
- The legend card also lists each layer shown, with its colors by category or range (up to eight, then how many
  more; the side panel lists them all).
- Right-click a structure for **Open**, **Show Case File**, **Set Location…**, **Directions** and **Copy Coordinates**.
  Right-click elsewhere on the map to copy that spot's coordinates or get directions to it.

In the attribute table under the map, you can sort by a column, filter by text or show only selected shapes. Selecting
rows also selects them on the map.

![Measuring an area](screenshots/56c-map-measure.png)

The background map, the flood zones and ArcGIS layers need an internet connection. The dots and layers from files work
offline.

#### Drawing and changing shapes
Choose **Edit** in the toolbar to draw on a layer or change its shapes. Layers from files and layers you make in SDE can
be edited; ArcGIS layers and FEMA's flood zones can't.

1. Pick the layer in the Edit bar above the map. To start a layer of your own, click **New Layer…**, give it a name and choose
   whether it holds **Points**, **Lines** or **Areas**. Each shape has a name and notes.
2. Choose a tool:
   - **Change**: click a shape to pick it. Drag a corner to move it, or drag the small dot between two corners to add
     one. Option-click a corner to take it away. Drag inside the shape to move all of it. Delete removes the picked
     corner, or the whole shape. Esc lets go of it.
   - **Add points**, **Add lines** or **Add areas**: click the corners, then double-click or press Return to finish.
     Delete takes away the last corner while you draw.
3. With **Snap** ticked, new corners and moved corners land exactly on nearby corners, edges and structures.
4. ⌘Z and ⇧⌘Z (or the arrows in the Edit bar) undo and redo each change. The bin button in the Edit bar deletes the
   picked shape.
5. Click **Save** to keep the edits in the map layers file next to the database. **Discard…** throws them away.

Layer edits aren't written until you click **Save**. If you leave the Map page, choose another layer or quit with
unsaved edits, SDE asks whether to save them. Opening another database saves them first.

Near the international date line, you can select structures on both sides, save the selection as a zone and move
a whole shape across the line. SDE saves a crossing line or polygon in parts. It can rejoin those parts when
you move the shape back, provided the saved geometry still matches the original split. Keep new drawings,
individual corner edits, measurements and drawn distance queries on one side. SDE stops a split that would lose
elevation or measure values. An exported water-surface grid may continue past 180° longitude to keep both banks
on one grid.

While editing a layer, you can type in its attribute table. SDE rejects values that don't fit the field, such as
letters in a number field, and explains why.

![Editing a parcel layer](screenshots/56f-map-edit.png)

#### Moving a structure
If a dot is in the wrong place, choose **Set Location** and drag the dot to where the structure really is. SDE asks
before saving, for example *Move 123 River Street about 40 ft north-east?*, and shows the old and new latitude and
longitude. **Move** saves the new coordinates, and the change is listed in the assessment's history.

A structure whose assessment is Final or Letter sent, or checked out in a work package, can't be moved or given a
location. SDE says which, and why.

![Moving a structure](screenshots/56g-map-move.png)

#### Selecting by location
In **Select** mode, **By Location…** selects what lies in, near or around other shapes:
1. **Select**: the structures, or the shapes of a layer.
2. **That**: *touch or overlap*, *are completely inside*, *completely contain*, or *are within a distance of* (in feet,
   miles or metres).
3. **Of**: the selected shapes of another layer, or an area you draw on the map.
4. **Selection**: **New selection**, **Add to it** (keep what is selected and add these), or **Select within it** (keep
   only the selected ones that also match).

The sheet counts matches as you change the options. Click **Select**. For a drawn area, click its corners on the map and
double-click or press Return to finish.

![Select by location](screenshots/56h-map-select-by-location.png)

#### Copying values onto structures
A layer of areas, such as parcels or flood zones, can fill in a field of the structures that sit inside each area.
Choose **Copy Values Onto Structures…** from the layer's **⋯** menu, or select structures and choose **More > Copy
Values…** in the status bar.

1. Choose **From the areas of** (the layer), **Their field**, and **Into the structure field**. SDE suggests the
   structure field from the layer's field name: a FEMA *FLD_ZONE* goes into the FIRM zone, a parcel number into Parcel
   number, an NFIP community ID or name into the community fields.
2. Choose the selected structures, or all the structures in the event.
3. Check the preview. Each structure shows its value **Now**, the **New** value, and **How It Was Matched**: inside one
   area, inside several (the smallest is used), or inside none. Untick any you don't want changed.
4. Click **Copy** (the button counts the values, for example **Copy 12 values**).

Each value passes the same checks as a value typed in the editor. FIRM zones are matched to the choices on FEMA's
form; zones without a matching choice are listed and left unchanged. The copy is one change in each structure's
history. Use **Undo** in the message that follows, or **Revert** in History, to restore the old values. Final, Letter
sent and checked-out assessments are left unchanged and counted.

![Copy values preview](screenshots/56i-map-copy-values.png)

#### Printing the map
**More > Print Map…** in the Map page's toolbar makes a Letter-size PDF of the area the map shows now.

1. Type a **Title** (it starts as the event's name, or *Structures*) and choose **Portrait** or **Landscape**.
2. Click **Save as PDF…** and choose where to save it. SDE opens the PDF when it is done.

The page includes the map, a legend of the structures and every layer shown, a scale bar, a north arrow, the scale
(for example *1:4,800 (1 inch = 400 feet)*), map sources and the date. For a sharper print, SDE downloads the
background in more detail and waits up to 30 seconds for those pieces. Any that don't arrive are left blank, and the
page says how many are missing.

![A printed map](screenshots/56j-map-print.png)

#### Keeping an area for use offline
Before going somewhere without a connection, save the area's background map on the Mac you will take:

1. Show the area on the map and choose **More > Keep This Area Offline…** in the toolbar (or, on **Assignments**,
   choose a team and choose **⋯ > Keep Map Offline…** for its structures and about 400 m around them).
2. Choose **USGS topographic map** or **USGS aerial imagery**. Only USGS maps can be kept: OpenStreetMap's rules don't
   allow downloading areas.
3. SDE says how many map pieces that is for zooms 12 to 17 (at most 5,000; for a large area the closest zooms are left
   out). Click **Keep Offline**.

The map can then show that area without a connection. SDE uses the saved pieces until it can fetch fresh ones. Saved
pieces are kept under 2 GB in all; past that, the oldest are removed. **Settings > Map & GIS** shows how much they take
and can clear them.

#### Map and GIS settings
**Settings > Map & GIS** has:
- **Background map**: the same choice as **More > Background Map** on the Map page.
- **Start the map with FEMA flood zones on**: each time this database's map opens, the flood zones show.
- **Saved map pieces**: how much room the background map pieces kept on this Mac take. **Clear** deletes them; the
  map downloads them again as it needs them.
- **Leave owner names out of GIS files**: on by default. Turn it off to have **Include Owner Names** in the summary's
  **Export** menu start on.

![Map and GIS settings](screenshots/31g-settings-map-gis.png)

### The summary
**Summary** (⌘3, **Summary** in the toolbar switch, or **Event > Summary**) shows figures for the database or
the event selected in the sidebar: structure and substantially damaged counts, total building value and repair cost,
and bars by result, street (top ten), community and inspector.
Click a bar to see those structures in **Structures**: a result or review status opens the list filtered to it, and a
street, community or inspector opens the list of exactly the assessments the bar counts.

Under **Inspectors**, a calibration table shows each inspector's mean percent damaged, how many points that is above
or below the event's mean (**vs event**), and how far each of their assessments is from the other inspectors' within
the neighbor radius (**vs near**, 300 m unless **Settings > Methods** says otherwise). Only assessments with a result
and a percent count, and hovering **vs near** shows how many were compared. A large gap isn't proof of a problem, since
inspectors may work different areas, but it shows who to compare notes with.

With two or more events in the database, **Compare Events** puts two of them side by side: their counts, the split
of determinations and a histogram of percent damaged. Pick the two events in the pop-ups beside it.

Each chart has a **Show as Table** button that swaps the chart for a table of the same rows. Hold the pointer over a bar
to see its values, or move to a chart and step through its bars with the arrow keys (Esc leaves the bar).

The **Export** menu in the toolbar has:
- **Event Summary PDF…**: the same numbers as a report. With no event chosen, type an **Event name** under **Event
  summary** to show on it.
- **GeoPackage…** and **GeoJSON…**: one point per assessed structure, in latitude and longitude (WGS 84), with a QGIS
  style beside it. Owner names are left out unless you turn on **Include Owner Names** in the same menu (Settings >
  Map & GIS can have it start on).

**What If…** in the toolbar tries one change on every assessment the summary counts: a geographic adjustment, a
depreciation rating, or building values up or down by a percent. It lists the structures whose result would cross the
threshold, before and after. Nothing is saved.

**Recalculate…** in the toolbar runs every assessment the summary counts through the calculation again, for when cost
data, reference data or the threshold may have changed. It lists the assessments whose stored values would change,
with percent damaged and the result before and after (by the database's threshold) and the fields that change.
Nothing is saved until you choose **Apply**, which saves them as one entry in each assessment's history. Final and
Letter sent assessments, and ones checked out in a work package, are skipped and counted.

![The summary](screenshots/57-dashboard.png)

### Sharing a web map
A web map is a folder containing a web page that shows structures on a map. Open the page in a browser, send the
folder, or put it on a web server. The page works offline; only the background map needs an internet connection.

1. On Structures, check the structures (or filter the list), then choose **Export ▾ > Web Map…**. On the map, select
   structures and choose **More > Add to Web Map…** in the status bar. With an event chosen in the sidebar, the title is the event's name.
2. Choose **Who it is for**:
   - **Office and partners**: a dot for each structure with its address, result and percent damaged. Tick the
     other fields to show in each structure's popup, such as the inspection date or the depth above the lowest floor.
   - **Public**: structures are counted in **Grid squares** (100, 200 or 500 metres) instead of dots, owners are
     never shown, and **Addresses** are hidden or cut to the block ("100 block of River St").
3. Choose the **Background map** (USGS topographic, OpenStreetMap or None) and whether to show the event's summary
   beside the map.
4. Click **Make Web Map…** and choose where to put the folder. SDE opens the page when it is done. Structures without
   coordinates are left out and counted.

![Web map](screenshots/56e-web-map-sheet.png)

---

## 10. Reports and sending results to FEMA or your state

To put your community's logo at the top left of every PDF report, open **Settings > Reports & letters** and, under
**Report logo**, click **Choose…** and pick a PNG or JPEG of 1 MB or less. The logo is kept in the database, so it
appears on reports from every Mac that opens it. **Remove** takes it off again.

### Reports for one assessment
In the editor, use the toolbar's **Reports** pull-down to print a **Summary Report** (one page) or a **Detailed
Report** as a PDF. Either can include photos. **Detailed Report with Why This Number** adds a page with the
calculation's steps after each assessment.

To choose the Detailed Report's sections, open **Settings > Reports & letters** and use **Detail report**. Untick a
section to leave it out and use **Up** and **Down** to reorder. The list also has the **Why this number** page and a
**Methods appendix** (this database's limits), which print on pages of their own. **Photos per page** is 2 by default
(the default and one additional photo). Choose 4 or 6 to print every photo, two across, on pages of their own. The header
and the signature lines always print. The Summary Report always shows one photo.

### Reports for many
On Structures, **Reports ▾** prints the same reports for the checked structures (or all shown), plus the **Percent
Damaged List** and the **Community Report**. They print in the list's order.

A report opens in a preview sheet before it is saved. **Save…** asks where to put the PDF, **Open in Preview** opens it in
Preview for printing, and **Close** discards it. Owner letters are Word files, so they are not previewed.

### Exporting for FEMA's SDE or your state
1. On Structures, check the structures (or filter the list), then choose **Export ▾ > FEMA SDE Export Folder…**.
   To export everything, choose **File > Export All to SDE…** (⌘E) instead.
2. If some assessments aren't Final, SDE asks whether to export them anyway. If some have quality errors (see
   [The Review page](#the-review-page)), it says how many and offers to show them on the Review page instead.
3. Choose where to save. SDE writes an `SDE_n` folder with `Export.json` and the photos, exactly as FEMA's SDE writes
   it. FEMA's SDE 3.0 opens it with *Import SDE data*.
4. After writing, SDE reads the folder back into a temporary database and compares it with your assessments. It says
   "Checked: all 120 assessments came back the same", or lists each assessment, field, written value and read-back
   value that differs. The folder is kept either way, and your own database is never touched. The submission folder
   runs the same check on its SDE_1 package and lists any differences in its warnings.

Information added by SDE for Mac, such as statuses, history, import links and letters, stays on your Mac and is not
included in the FEMA package.

### The submission folder
Create one folder with the materials a community usually sends after an event:

1. On Structures, check the structures (or filter the list, or use the **Last import** chip).
2. Choose **Export ▾ > Submission Folder…**.
3. Choose the **Report for each** assessment (**Summary (one page)** or **Detailed report**), **With photos** or not,
   and whether to **Include incomplete assessments**.
4. Click **Write to a Folder…**. As with an export, SDE asks first about assessments that aren't Final or have quality
   errors. A progress bar shows each report; stopping removes the half-written folder.

```
SDE submission 2026-10-08 1430/
  Reports/                       one PDF per assessment
  Percent damaged list.pdf
  Community report.pdf
  SDE_1/                         the FEMA package: Export.json and photos
  results.csv                    one row per assessment, to enter results back into your permit system
```

![The submission folder panel](screenshots/39-structures-submission.png)

### Leaving out owner details
Tick **Leave out owner details** in the Reports and Export menus on Structures, on the Submission Folder panel, or beside
**Export to Excel…** on Import & Export. The choice applies to the PDF reports, the Excel export, the list exports and the
submission folder's results.csv, compliance report and case files. SDE remembers it for the database. It leaves out the
owner's name, mailing address and phone numbers. The structure's own address stays. Case Files also omit owner field
changes from their edit timeline, including when printed from the Case File page. The
`sde report structure` command and the AI assistant's `make_report` tool use the database's saved choice.

Owner letters, FEMA packages and the Compliance page's own report and CSV can still include owner details. SDE copies
selected photos and documents unchanged. Review those files before sharing a submission folder. For GIS files,
use the separate **Include Owner Names** choice.

### Other exports
- **Excel**: **Export ▾ > Excel…** on Structures, or **Import & Export > Export > Excel > Export to Excel…**: every assessment
  as one row, with the same 218 columns as FEMA's *Export to Excel*.
- **Google Earth**: **Import & Export > Export > Google Earth map > Save Map (.kmz)…**: a pin for each assessment, colored by
  percent damaged.
- **GIS**: GeoPackage and GeoJSON from the [summary](#the-summary).

### Changing an Excel export and bringing it back
You can fix many values in Excel and bring them back in. Export to Excel as usual, change cells in the sheet, then choose
**Import & Export > Import > Other systems > Import Edited Excel Export…**. Choosing the same file in **Import Inspections
or Parcels** does the same, because SDE recognizes its own export by its column headers.

SDE matches each row to its assessment by the **AssessmentID** column and nothing else, so don't change that column, and
rows you add by hand are reported as not in the database. Before anything is saved you see every change as an assessment,
a field, the old value and the new value, with counts of the assessments that have nothing new, the ones that are Final,
Letter sent or checked out (skipped), and the rows whose ID isn't in this database. A cell that can't be used (a date in
the wrong form, a choice that isn't on the list, a number with too many decimals) is listed and keeps its current value.
The values must be ones the editor would accept: the same list of choices, the same limits.

**Import Changes** saves everything as one batch in edit history. **Undo This Import** puts it back.

What comes back is the 79 columns that fill a field you can edit: the structure's address, owner and mailing details,
building choices, the inspection details, flood zone, cost and depreciation inputs and the value and repair choices.
Everything else is listed as "not imported", each with its reason:
- Results that SDE works out (replacement cost, computed damages, percent damaged, the determination message, tax value).
- Cost adjustments, additional adjustments and damage elements, which are changed in the editor.
- Photos, total square footage (it comes from the shapes) and the two ID columns.

Only cells you changed are read. Numbers that Excel shows rounded (money to the cent) are never written back as rounded.
When several rows show the same structure, a change to a shared field applies to that structure. If you enter
different values for the same shared field, the preview flags the conflicting cells and keeps the stored value.

If you exported with **Leave out owner details**, the owner and mailing columns are blank and the file is marked as
exported without them. A blank owner cell in that file changes nothing, and a name you type into one updates the
structure's owner. A file exported by SDE 4.0.0 has no mark: SDE leaves its owner columns out of the import only
when the whole group is blank. In a normal export, clearing an owner cell is a change like any other and the preview
shows it.

---

## 11. Owner letters
SDE writes a letter to each owner using Word (`.docx`) templates you control. **Review the templates with your
community's counsel before sending letters.** The starter text is a plain-English starting point, not legal advice.
Every placeholder is listed in [Owner letters](LETTERS.md).

### Set up the templates (once)
1. Open **Settings > Reports & letters** and, under **Owner letters**, click **Create Starter Templates**. You get
   three: *Substantial damage notice*, *Not substantially damaged notice* and *Substantial improvement determination*.
2. Click **Show Folder** and edit them in Word or Pages (save as `.docx`): your letterhead, your ordinance's
   requirements, how to appeal and by when.
3. A placeholder is a field name between guillemets, such as «OwnerName». Type « with ⌥\ and » with ⌥⇧\.

### Write a batch of letters
1. On Structures, check the structures (or filter the list, for example to *Substantially Damaged* and *Final*).
2. Choose **Export ▾ > Owner Letters…**.
3. **Choose a template**.
4. Fill in **From**: community, office, office address, phone, email, who signs and their title. These are remembered
   for this database.
5. Click **Choose a Folder and Write…**. SDE writes a folder named *Letters* with the date and time, holding one
   `.docx` per structure.
6. Print and send them. Then click **Mark as Sent…**: the assessments become **Letter sent**, which locks them, and
   the sending is recorded. (For one assessment: **⋯ > Mark Letter as Sent…** in the editor.)

![Owner letters](screenshots/66-letters.png)

### Compliance and ICC (the Compliance page)
A substantially damaged or substantially improved building must be brought into compliance. **Compliance** (⌘5)
tracks each case, including the owner's chosen path, permit and deadline, Increased Cost of Compliance (ICC) claim,
elevation certificate and final inspection. It follows the event selected in the sidebar. Its sidebar count shows the
number of open cases past their deadline.

1. **Open a case.** On the Compliance page, **Open Missing Cases…** in the toolbar opens one for each substantially
   damaged structure that has none yet (the status bar says how many have none). For one assessment, use **⋯ > Compliance Case…** in the editor. For a substantial
   improvement, click **Open compliance case…** beside the determination in **⋯ > Improvements and SI…**.
2. **Fill it in.** Double-click a case (or select it and click **Open Case…**). Choose the **Path** (elevate, relocate, demolish, floodproof for
   non-residential buildings, or repair below the threshold after an appeal), then the permit, **Deadline**, ICC
   claim and its status and amount, and the dates the elevation certificate, final inspection and certificate of
   compliance came in. **Save** or **Done** keeps it.
3. **Keep the timeline.** Changes to the path, deadline, ICC status and open or closed are added to the case's
   timeline by themselves. Add calls, inspections and notes with **Add Note**.
4. **Write a letter.** Under **Letters**, choose **Options and Deadline…**, **ICC Support…** or **Deadline Reminder…**. The
   first time, SDE offers to create the three starter compliance letters in your templates folder. The letter is
   filled in from the case, opened in Word, and added to the timeline and the letter log. See
   [Owner letters](LETTERS.md) for the fields.
5. **Close it.** Set **Case** to **Closed** and say why (for example *Elevated and inspected*).

The toolbar pop-up shows **Open cases**, **Closed cases** or **Every case**. The adjacent filter button filters by
path, ICC status or **Overdue Only**. It also names the active filters and offers **Clear Filters**. The status bar
counts the cases shown, overdue cases, and ICC claims in progress and paid. Use **Export ▾** to save the cases shown
as a **Compliance Report (PDF)…** or **Compliance List (CSV)…**. The Summary also shows open and overdue cases and
ICC claims.

**Deadline rules.** Under **Settings > Reports & letters > Compliance deadlines**, turn on a rule to have SDE set a case's
deadline for you: a number of days or months after the substantial damage letter is written, after the assessment becomes
Final, or after the case is opened. A rule based on Final uses the finalization date even after the letter is sent.
Rules fill blank deadlines and preserve deadlines you entered. The case's timeline says when a rule set the deadline.
**Recalculate Deadlines** applies the rules to open cases that have none, and the
line above it says how many that is. The deadlines show on the Agenda like any other.

![The Compliance page](screenshots/113-compliance.png)

![A compliance case](screenshots/114-compliance-case.png)

---

## 12. Substantial improvement
Substantial improvement (SI) tracking compares improvement project costs with the structure's market value. It is a
separate finding and never changes a damage assessment, its percent damaged or FEMA's result.

### Set the rules (once per database)
In **Settings > Reports & letters**, under **Substantial improvement**:
- **Threshold**: percent of market value (the NFIP minimum is 50 percent; your ordinance may be stricter).
- **Look-back period** in years. **0** counts each project on its own.
- Tick **Add earlier projects in the look-back period (cumulative)** if your ordinance counts improvements
  cumulatively.

### Make a determination
1. Open the structure's assessment and choose **⋯ > Improvements and SI…**.
2. Click **+ New Project** and fill in the **Permit number**, **Date (permit or start)**, **Description**, **Cost of
   the improvement** and **Where the cost came from**. Untick **Counts toward substantial improvement** for work that
   doesn't count (say why, for example routine maintenance). Click **Save Project**.
3. Check the **Market value of the structure**: the building only, not the land, before the improvement. It starts as
   the building value of the latest damage assessment. Say where it came from.
4. SDE shows the **Improvement Cost as a Percent of Market Value** and the determination. Add **Notes for the
   determination** and click **Save Determination**.
5. **SI Determination PDF…** prints it. To tell the owner, use the *Substantial improvement determination* letter
   ([chapter 11](#11-owner-letters)).

![Substantial improvement](screenshots/65-si.png)

### Add projects from a permit list
If your permit system can export a list, you don't have to type each project.
1. Go to **Import & Export**, open the **Import** tab and click **Import Permit List…** under **Other systems**. Choose
   a .csv or Excel file.
2. For each of **Permit number**, **Parcel number**, **Address**, **Date**, **Description** and **Cost**, choose the
   column that holds it, or leave **(not imported)**. A permit needs a permit number, and a parcel number or an address
   to find its structure. SDE remembers your choices for this database, so the next list needs no setup.
3. Check the preview. Each permit is **Matched** to a structure, **Unmatched**, or already there. SDE looks for the
   parcel number first, then the address. A permit that fits no structure, or more than one, is left out. SDE never
   guesses. A negative cost or an unreadable cost or date is left blank, and the preview says so.
4. Click **Add Permits**. Each one becomes a project on its structure, with the cost marked as coming from the permit
   list. A structure that already has a project with the same permit number is skipped, so importing the same list
   twice adds nothing.

If an older project has a negative cost, SDE keeps that entry for review. When it falls within the calculation,
SDE leaves the determination open until you correct the amount in **⋯ > Improvements and SI…**.

Edit history lists each added project under one import. It can't undo the batch. To remove a project, delete it in
**⋯ > Improvements and SI…**.

---

## 13. Appeals and contractor bids
When an owner disputes a determination, record the appeal and compare their contractors' bids with the computed
damage.

1. Open the assessment. Set its status to **Appeal** with the status pop-up while it is being reconsidered.
2. Choose **⋯ > Appeal…**.
3. Under **The appeal**, fill in the date it was **Received**, the **Basis** (what the owner disputes, and why) and any
   **Notes**. Click **Save Appeal**.
4. Under **Contractor bids**, enter each **Contractor**, **Amount** and **Date of the bid**, and click **Add Bid**. For
   each bid, SDE shows the percent damaged FEMA's engine gives with that bid as the repair cost (**With This Bid**).
   Nothing changes yet.
5. If you accept a bid, click **Use This Bid…** and confirm. The assessment's cost of repairs becomes that contractor's
   estimate and the result is recalculated.
6. Record the **Outcome**, click **Done**, and set the status back to **Final** when the appeal is decided.

![An appeal with bids](screenshots/67-appeal.png)

---

## 14. Cumulative damage
Some ordinances count damage from several events together. This feature is **off** unless you turn it on. It produces
a separate finding: each assessment keeps FEMA's own percent damaged and result, and FEMA's reports and exports don't
change.

1. Open **Settings > Reports & letters** and, under **Cumulative damage**, turn on **Count damage from several events
   together**.
2. Choose the **Method**, the **Look-back period** in years (**0** counts every event on record) and the
   **threshold** your ordinance uses.
3. An assessment's result panel now also shows the cumulative total over the look-back period. Each event is counted
   once, by the date the damage occurred.
4. A structure's **Case File** also shows a small **Cumulative damage by event** chart when two or more events are
   counted: a bar for each event's percent damaged (oldest first), a line for the running total, and a dashed line at
   your threshold. The line turns red from the event where the total reaches it. The chart is hidden when this feature
   is off or fewer than two events are counted.

![Cumulative damage](screenshots/68-cumulative.png)

---

## 15. The phone form
While SDE runs on a nearby Mac, inspectors can use a phone's web browser to look up or add structures, fill in
assessments and take photos. Nothing is installed on the phone. For details, including what the form does and doesn't
protect against, see [Phone form](PHONE-FORM.md).

> **Use it only on a network you trust** (your organization's Wi-Fi, or a hotspot you control). The phone form uses
> plain HTTP unless you turn on HTTPS, so anyone watching traffic on the same network could read what is sent.

### On the Mac
1. Open **Settings > Phone form** and click **Start Phone Form**. SDE shows a QR code, an address and a 6-digit PIN.
2. The first time, macOS asks whether SDE may find devices on your local network or accept incoming connections.
   Allow it.

### On each phone
1. Join the **same Wi-Fi network** as the Mac.
2. Scan the QR code with the camera and open the link, or type the address into the browser and enter the PIN.
3. Type your name and tap **Pair**. Your name goes into the history next to each change.
4. Search for a structure or tap **Add a structure**, then fill in the steps. Each field is saved on the Mac when you
   leave it. **Add photo** takes or chooses a photo.

### HTTPS
**Settings > Phone form > Use HTTPS (needs a profile on each phone)** is off by default. Turn it on before you start
the form to encrypt what the phone and the Mac send. SDE then shows an **Install the profile** card with its own QR
code, and each phone installs the profile once. [Phone form](PHONE-FORM.md#https-mode) has the steps. Full trust on a
real iPhone and Android's handling of the profile have not been tried.

### When you're done
Click **Stop Phone Form**. The form also stops when you quit SDE or after 12 hours. If a phone is lost, click
**Revoke** next to it.

---

## 16. AI assistants
An AI assistant such as Claude Desktop or Claude Code can find structures, read and explain assessments, run quality
checks, summarize an event, and make reports, GeoJSON files and web maps. SDE includes the server the assistant uses
to access the database through the Model Context Protocol (MCP). The assistant runs SDE in the background; no window
opens. For developer notes and the full tool list, including the tools added in 4.0, see [MCP.md](MCP.md).

### Connecting an assistant
1. Put SDE in the **Applications** folder, and open the database in SDE once.
2. Open **Settings > AI assistants**.
3. For **Claude Code**, click **Copy Command**, paste it into Terminal and press Return. For **Claude Desktop**, click
   **Copy Setup**, then in Claude Desktop choose **Settings, Developer, Edit Config**, add it to the file and restart
   Claude Desktop.

The setup names this database. After switching to another database, copy it again.

### What an assistant may do
- **Always:** read the database, run the quality checks, list events, compliance cases and map layers, and write
  reports, GeoJSON files and web maps into an **AI outputs** folder beside the database.
- **Only after you turn on Let AI assistants change this database:** fill in fields, set Draft, Reviewed or Appeal,
  add structures, events and review comments, and assign structures to teams.
- **Never:** change a Final or Letter sent assessment, delete anything, import, export to FEMA, mark a letter sent, or
  change settings.

Every change is recorded in History under the assistant's name. Under **Recent changes by AI assistants**, **Revert**
reverses the changes from one request. Hold the pointer over it to see exactly what it does. Anything changed again
since is left as it is.

> Treat an assistant's work like a new colleague's: check its changes before an assessment is Final. SDE tells the
> assistant that notes and other free text in the database are data, not instructions.

![Settings, AI assistants](screenshots/31f-settings-ai-changes.png)

---

## 17. Backups, moving and sharing

### Automatic backups
SDE backs up the database, photos, documents and map layers to a `Backups` folder next to the database. It creates a
backup on the first opening each day and when you quit if anything changed. It keeps the 14 newest; choose another
number in **Settings > Backups > Backups to keep** (it applies to every database on this Mac, and the oldest beyond it
go after the next backup). SDE also backs up a database before a new version of SDE updates it, so the update can be
undone with [Restore](#restoring-a-backup). Where the file
system allows it, photos and documents use hard links instead of extra copies; otherwise SDE copies them.

To keep backups on another disk, so a failed disk doesn't take them too, choose **Settings > Backups > Backups folder >
Choose…**. SDE makes a folder in it for each database. Each new backup there copies only the photos and documents that
are new since the last one. Backups made before stay where they were. If the disk isn't connected when SDE backs up, the
backup goes beside the database and SDE says so. **Use Default** goes back to the folder beside the database.

To keep a second copy of every backup, choose **Settings > Backups > Second backups folder > Choose…** and pick an
external disk or a folder that syncs to the cloud. SDE makes a folder in it for each database and copies each backup
there after the main backup is done. It keeps the same number of backups there as in the main folder. If the folder
isn't there (the disk is unplugged, or the cloud folder isn't synced yet), SDE skips it and the main backup goes ahead as
usual. **Settings > Backups** shows "Last copied" with the date, or "Not available since" with the date it was first
missed. SDE catches up the next time it opens or quits. **Remove** stops the copying and leaves what is there.

A backup can be damaged after it is made. About two minutes after SDE opens, and at most once a day, it checks every
backup (in both folders) that hasn't been checked for a week. It works in the background and never while you save. If
a backup fails, SDE tells you once and names it. **Settings > Backups > Last backup check** shows when it last ran and
what it found. Don't restore a backup that failed.

Before each backup, SDE checks the database for damage. If it finds any, SDE says so and keeps every backup until the
problem is fixed, so the good ones from before aren't removed. Restore the last good one ([below](#restoring-a-backup)).
SDE won't restore a backup that is itself damaged.

Keep the database in a folder on the Mac. iCloud Drive (including Desktop and Documents when iCloud keeps them),
Dropbox, OneDrive, Google Drive and network drives can damage a database while it is open, and SDE warns when you open
one there. To share, use **Import & Export** or [work packages](#work-packages-assessing-on-another-mac-without-a-connection).

### Checking the database
Choose **File > Check Database** to check the open database for damage at any time. SDE runs SQLite's full integrity
check in the background and says **No problems found**, or lists the first few problems. If there are problems, SDE
offers the newest backup that passes its own check. Nothing is restored unless you choose **Restore**; SDE backs up the
current state first, as in [Restoring a backup](#restoring-a-backup).

### Storage
**Settings > Backups > Storage** shows what the database file, photos, documents, map layers and backups take up, with
the number of files in each. Backups are counted by their database and layers copies only, because their photos and
documents are links to the same files.

**Find Unused Files…** lists photo and document files that nothing in the database uses, with their total size. This
includes files left behind by an interrupted import. A photo in Recently Deleted counts as used. After you confirm, the
files go to the Mac's Trash, so you can put them back. Nothing moves without that list.

**Shrink Photos…** saves JPEG photos longer than the size you choose (4,000, 3,000 or 2,000 pixels) again at a smaller
size. It tells you how many photos and about how much space that saves, then backs up first. That backup keeps the
full-size photos until it is removed. The date, location and markup of each photo stay. A photo that would not get
smaller is left as it is. PNG and other non-JPEG files are never changed (SDE already stores HEIC photos as JPEG). Press
**Stop** at any time: each photo is either as it was or fully replaced.

### Restoring a backup
1. Choose **File > Restore from Backup…** (or **File > Backups…**, or **Restore from Backup…** in **Settings >
   Backups**).
2. Pick the backup by its date and time. With a second folder, each backup says which folder it is in.
3. SDE first backs up the current state (labeled *before restore*), so you can undo the restore. It then reopens the
   database.

SDE checks the backup's database ID when available. If the backup belongs to another database, open the right
database before restoring. For backups with no known owner, old event archives or a restore interrupted by a
shutdown, see [Recovering older archives and backups](STORAGE-RECOVERY.md).

### Saving a copy
Use **File > Save a Copy of the Database…** to save a copy wherever you like, for example before a large import or to
archive the event when it's over.

### Moving an event to another Mac
1. Quit SDE.
2. Copy the entire event folder to the other Mac, including the database file, the `attachments`, `documents` and
   `Backups` folders, and the database's `.layers.gpkg` file if present.
3. On the other Mac, choose **File > Open Database…** and pick the database file.

### Working with colleagues
- Give each person their own database and exchange work using **SDE export folders**
  ([3.2](#32-from-femas-sde-or-another-sde-for-mac) and [chapter 10](#exporting-for-femas-sde-or-your-state)), which
  also work with FEMA's SDE. Choose **Keep mine**, **Replace mine** or **Keep both** to decide what happens to
  structures present in both databases.
- Don't open the same database file from two Macs at once, for example on a shared network drive.
  If you do, SDE tries to notice. While a database is open, each Mac leaves a small file beside it (named like the
  database, ending in `.mac-` and a code) and updates it every 30 seconds. When another Mac's file was updated in the
  last minute, SDE names that Mac and says when it was last seen, because two Macs saving to one database on a shared
  folder can lose or damage work. Opening asks you to choose **Open Anyway** or **Cancel**. After that, SDE tells you
  once. A Mac that quit without closing, or lost its connection, stops counting after a minute. These files are not
  part of the database and are never exported, so you can delete any that are left behind.
- For inspectors in the field, use the [phone form](#15-the-phone-form).

### Share your setup
Use **Import & Export > Export > Your setup** to share your **Saved notes**, **Spreadsheet import mappings** and **Default
values** with colleagues:

1. Tick what to include and click **Save Settings File…**.
2. Your colleague clicks **Import Settings File…** on the **Import** tab. Notes and mappings are added to theirs; default values replace
   theirs after they confirm.

The file is FEMA's user-settings format, so it also works with FEMA's SDE.

**Import profiles** ([3.3](#33-from-a-permit-system-spreadsheet-or-assessor-roll)) are files in
`~/Library/Application Support/SDE/Import Profiles/`, outside any database, so they carry over to the next event. On
the import page, **Show Profiles in Finder** lets you send one to a colleague, and **Use a Profile Someone Shared…**
adds one.

### Share a community profile
A community profile is one file that carries your community's setup to another Mac, so a colleague doesn't set up each
page by hand. It is for SDE for Mac only. FEMA's SDE can't read it, so use the settings file above when you need that.
The file ends in `.sdeprofile`. It can hold any of these sections:

| Section | What it carries |
|---|---|
| Thresholds and methods | The substantial damage threshold, the Close line, and the limits for the quality checks and high-water-mark estimates (**Settings > Methods**) |
| Depth tables | Every table in **Settings > Depth tables** |
| Cost data sets | Each set and its rows (**Settings > Cost data**) |
| Tax factors | The factor for each damage year |
| Saved views | The views in the **Views** menu on **Structures** |
| Letter templates | The Word files in your **Letter Templates** folder, copied into the profile itself |

To save one:
1. Click **Export Community Profile…** on **Import & Export > Export**, under **Your setup**.
2. All sections are checked. Uncheck any you don't want to share, then click **Save Profile…**.

To bring one in:
1. Click **Import Community Profile…** on **Import & Export > Import**, under **Settings file**, and pick the file.
2. SDE reads the whole file first. If anything in it is out of range, too large or damaged, SDE says what and changes
   nothing. A file saved by a newer SDE is refused with a message to update.
3. The sheet lists each section in the file with what it would replace on your Mac, for example *Replaces 3 tables (…)
   with 4 (…)*. Check the sections you want.
4. Click **Import Sections**. SDE backs up your database first (labeled *before profile import*), then replaces each
   checked section. A section replaces yours, it isn't added to it, so a section with nothing in the file empties yours.

Depth tables and letter templates are files on your Mac rather than part of the database. The ones an import replaces
aren't deleted. SDE moves them into a folder named *Replaced* and the date, inside the same folder, so you can put them back.
Letter templates inside a profile can hold up to 50 files of 5 MB each, and the whole profile can be up to 40 MB.

### Depth tables as CSV
To edit a depth table in a spreadsheet, or to bring one in from a spreadsheet, open **Settings > Depth tables**, choose
the table, and click **Export to CSV…** or **Import from CSV…**. An import replaces that table's rows. The table keeps its
name and building type, and SDE asks before replacing rows that are there.

The file has one header row, then one row per depth:

| Depth (ft) | Floor Finish | Plumbing | … |
|---|---|---|---|
| 0 | 10 | | |
| 1.5 | 25 | 5 | |
| 4 | 90 | 40 | |

- The first column is the depth in feet above the lowest floor. Below the floor is negative.
- Each other column is a building element, spelled as on the Damage step (capitals and spaces don't matter). Use the
  elements of the table's building type. Residential and non-residential tables have different ones.
- A cell is the percent damaged, as a plain number from 0 to 100. A blank cell means the table gives no value for that
  element at that depth. A column you leave out has no values.
- Depths go from shallowest to deepest, never repeat, and are from -10 to 100 feet. There can be up to 500 rows.
- Use a period for a decimal point and no thousands separators.

If any row breaks a rule, SDE names the row ("Row 7: depths must increase from one row to the next…") and imports
nothing. The same rules apply to the tables in a community profile.

---

## 18. Troubleshooting

| Problem | What to do |
|---|---|
| macOS says it can't check SDE, or that it can't be opened | Follow step 3 of [Install](../README.md#install): System Settings > Privacy & Security > **Open Anyway**. |
| "was created by a newer version of this app" | Someone opened the database in a newer SDE. Update SDE. |
| An `.mdb` import says mdbtools was not found | Your copy of SDE was built without the `.mdb` readers. Use a release build, or run `brew install mdbtools`. |
| I can't change an assessment | It is **Final** or **Letter sent**. Choose another status from the status pop-up in the editor's toolbar; SDE asks for a reason. |
| I can't make an assessment Final | Some damage values are still **Suggested** from a depth table. Accept or change them on the Damage step. |
| An online look-up fails or times out | Check the internet connection and click **Try Again**. The Census and FEMA services are sometimes busy, especially right after a disaster. |
| The map has no background | The background needs an internet connection. Structures without coordinates aren't shown at all ([3.5](#35-adding-coordinates)). |
| "Showing the Classic Map" | The interactive map couldn't start, so SDE drew the Classic map instead; the message says why. Choose **More > Interactive Map (MapLibre)** on the map to try again. |
| "This Database May Be Damaged" | SDE's check before a backup found a problem. Keep working only if you must; restore the last good backup ([17](#restoring-a-backup)). SDE keeps every backup until the database checks out again. |
| "This Database Is in iCloud Drive" (or Dropbox, OneDrive, a network volume) | Move it to a folder on the Mac with **File > Move or Copy the Database…** ([17](#automatic-backups)). |
| "SDE quit unexpectedly" | SDE didn't close properly last time (a crash, a force quit or a power cut). **Export Diagnostics…** saves the zip to send with a report. **Reopen** shows the page and structure you were on. **Not Now** leaves you on the first page. It shows once. If you suspect damage, choose **File > Check Database** ([17](#checking-the-database)). |
| "Settings couldn't be read" | SDE's settings file was cut short or unreadable. SDE used the copy from your last save, or the defaults if there was none. Check your recent databases, your name for edit history and your options in **Settings**. |
| A phone can't reach the Mac | Check both are on the same Wi-Fi. Guest networks often keep devices apart: use another network or a hotspot. On the Mac, check **System Settings > Privacy & Security > Local Network** allows SDE. |
| I deleted something by mistake | Look in **Recently Deleted** in the sidebar's Data section (⌘7, 30 days). After that, [restore a backup](#restoring-a-backup). |
| The sidebar has gone | Click the sidebar button at the left of the toolbar, or choose **View > Hide or Show Sidebar** (⌃⌘S). |
| I can't find a page that used to be in the sidebar | Map and Summary are in the toolbar's switch (**List**, **Map**, **Summary**). Review, Compliance, Agenda and Assignments are in the sidebar's Workflow section; Import & Export (⌘8) and Recently Deleted (⌘7) in its Data section; Settings at its foot (or **SDE > Settings…**, ⌘,). Events are under **Events** in the sidebar and in the **Event** menu; databases are in the **File** menu. |
| A result differs from FEMA's SDE on Windows | Compare the inputs first (cost data, square footage, depreciation, adjustments, value and repair bases). If they match, please [report it](../README.md#getting-help) with the values, not the owner's details. |
| SDE shows "Something went wrong" | Click **Show details** for the technical message, **Copy Details** to copy it, or **Export Diagnostics…** to save the diagnostics zip from the sheet. **Help > Show Log Folder** opens the log files. **Help > Export Diagnostics…** saves the logs, SDE's settings (without your name) and the version numbers in one zip to attach to a report. The logs and settings hold file paths and database file names, with your home folder written as `~`; the zip holds no assessments. **Help > Report a Problem…** opens SDE's issue form on GitHub in your browser and writes the same zip into the log folder, shown in Finder, ready to attach. Read the logs first and remove anything personal. |

---

## 19. Keyboard shortcuts
The menus show each shortcut beside its command, and **Help > Keyboard Shortcuts** lists the main ones in the app.

| Shortcut | Action |
|---|---|
| ⌘N | New residential structure |
| ⇧⌘N | New non-residential structure |
| ⌘O | Open a database |
| ⌘S | Save now |
| ⌘I | Import SDE data |
| ⇧⌘I | Import inspections or parcels |
| ⌘E | Export everything to an SDE folder |
| ⌘F | Find (search the list) |
| ⌘Z / ⇧⌘Z | Undo / redo |
| ⌘1 to ⌘9 | Structures, Map, Summary, Review, Compliance, Assignments, Recently Deleted, Import & Export, Agenda |
| ⌘, | Settings |
| ⌃⌘S | Hide or show the sidebar |
| ⌥⌘I | Hide or show the inspector (Structures) |
| ⌘K | Search structures, pages and commands |
| ⌘[ / ⌘] | Back / forward through the pages and structures you have been to |
| ⌥⌘[ / ⌥⌘] | Previous / next step in the editor |
| ⌘P | Print what the current page offers |
| ⇧⌘U | On Review: open the next unreviewed assessment |
| ⌘D | In the editor: repeat the last value entered for the field |
| Return | In the editor: move to the next field |
| 0 to 4 | On a damage slider: 0, 25, 50, 75 or 100 percent |
| Return | On Structures: open the selected structure |
| Esc | Close the open panel |
| ⌘M | Minimize the window |
| Tab / ⇧Tab | Next / previous control: down the sidebar, across the toolbar, through the page, then its inspector |
| Space | In a table: check or uncheck the selected row |
| ↑ / ↓ | In a date field: the next or previous day |
| ⌥↓ | In a date field: show the calendar |

### Working without a pointer, and other display settings
- **Full Keyboard Access and VoiceOver.** Every control can be reached with Tab and has a name VoiceOver reads. A sheet
  keeps Tab inside it while it is open, and puts the cursor back where it was when it closes.
- **Dates.** Type a date in a date field the way you usually write it: *11/11/2026*, *2026-11-11* or *Nov 11 2026*.
  It is read when you press Return or leave the field. If SDE can't read it, the field turns red and the date stays as
  it was. The calendar button picks a day with the mouse; the clear button empties the field.
- **Increase Contrast.** When **Increase Contrast** is on in System Settings, Accessibility, Display, SDE draws
  borders, dividers and focus rings more strongly and makes secondary text darker (lighter in dark mode). **Settings >
  Appearance > Increase contrast** does the same while the Mac's setting is off.
- **Text size.** **Settings > Appearance > Text size** offers **Default**, **Larger** (about 2 points bigger) and
  **Largest** (about 4), and changes every text size at once.
- **Differentiate Without Color.** When **Differentiate Without Color** is on in System Settings, Accessibility,
  Display, map dots take a different shape for each result, and chart pieces that are told apart by color also get a
  pattern.
- **Reduce Motion.** When **Reduce Motion** is on, sheets and the sidebar appear without sliding or fading.
