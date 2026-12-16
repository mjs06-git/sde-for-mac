# Recovering older SDE archives and backups

Keep the original files unchanged. Quit SDE and close other programs using the database or map layers.
Make a separate copy of the entire folder, including the photos, documents, layers and any SQLite logs.
Keep this copy outside both automatic backup folders. Later backups can remove older ones under the
**Backups to keep** setting, including a backup made before an upgrade.

Use a second, working copy for inspection. Keep it in a new folder on a local disk, away from any live
database and outside folders that sync. Give its database a unique name before opening it. If any file
has a matching `-wal` or `-journal` file, leave the names together and have your database administrator
recover the set first. Renaming just the database can leave committed changes behind.

## Event archives made with SDE 4.0.3 or earlier

An older archive can share the source database's ID. With the same database filename, the two can also
share the same automatic backup history in a chosen folder. An assignment for another event can appear
to cover **all events** in the archive. Updating SDE cannot reconstruct the original scope from that row.

- If you have the original database with the event intact, check its assignments there. Use the current
  SDE and choose **Event > Archive Event…**. Choose a fresh folder and leave **Move these assessments
  to Recently Deleted after archiving** unchecked. Verify the new archive against the source, including
  the assessments, assignment scopes, photos, documents and map layers.
- If the event is missing from the source, look for an intact copy from before archiving. Keep later work
  separately. If only the old archive remains, verify each uncertain assignment against independent
  records before relying on it. Leave the scope unresolved when there is no evidence.
- If you need to inspect an older archive, use the working copy. When renaming `event.sqlite` to
  `Archive-review.sqlite`, also rename its matching `event.sqlite.layers.gpkg` to
  `Archive-review.sqlite.layers.gpkg`. Keep the `attachments` and `documents` folders beside it.
  If the old archive shared these folders with the live database, preserve both folders in full.

## A backup folder ending in 00000000

Older SDE versions sometimes saved pre-upgrade copies in a folder such as `sde 00000000` under the
chosen backup folder or second backup folder. The zeros mean the database ID was unavailable. Several
databases may have used that folder. These copies stay outside **Restore from Backup…**.

1. In Finder, look in both backup locations for the dated folders inside that folder. Preserve each
   candidate separately. Skip folders ending in `.partial`, which may be incomplete.
2. In a working copy of one dated folder, rename `sde.sqlite` to a unique name such as
   `Recovery-01.sqlite`. If the backup has `layers.gpkg`, rename it to `Recovery-01.sqlite.layers.gpkg`.
   Keep `attachments` and `documents` alongside it. Leave the original dated folder where it was.
3. Choose **File > Open Database…** and open the renamed working copy. SDE may upgrade it. Choose
   **File > Check Database**. If SDE offers a restore during inspection, decline it and inspect a different
   copy. A clean check only confirms database integrity.
4. Compare the events, specific assessments, edit history and files with independent records. A filename,
   creation time or folder suffix alone cannot establish ownership. Keep uncertain copies separate.
   Reopen your usual database before returning to work. Never move an unidentified backup into its history.

## An interrupted restore

If SDE reports an unfinished restore, stop using the database. Keep its entire folder, the folder ending
in `.restoring` and the **before restore** backup together for recovery. A folder named `original`
inside `.restoring` may contain only part of the original file set. Do not remove it to bypass the warning.
If present, `pending-edits.geojson` contains the map layer as it looked with the pending edits.
Ask your database administrator to recover a complete matching set in a separate folder and compare the
edited layer there before applying changes. Avoid sharing database files, photos or maps in public reports.
