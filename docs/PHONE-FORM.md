# Phone form

The phone form lets inspectors work in the field while SDE runs on a nearby Mac, such as in a vehicle, field office or
shelter. The Mac serves a web page over its Wi-Fi network. A phone on the same network can open it in a browser (Safari
on iPhone, Chrome on Android), with nothing to install. From the phone, an inspector can:

- see the structures assigned to their team, in route order (**My assignments**);
- search for a structure by address, owner, parcel number, record ID or the code on a field worksheet, or add a new
  one (residential or non-residential);
- fill in the fields of its assessment, step by step, as in the Mac's editor (only the fields that apply are shown, and
  the same rules run: a new structure type clears the stories, a cause other than flood clears the flood details, and so
  on);
- enter the percent damaged of each building element (**Damage by element**), with quick values 0, 25, 50, 75 and 100
  or an exact number; the elements are the ones the Mac shows for the structure type (residential, manufactured house
  or non-residential);
- enter the cost adjustments on the **Cost & depreciation** step: the standard lines offered for the structure (garage,
  porch and so on) and up to 7 additional lines of your own;
- set the assessment's status to **Draft** or **Reviewed**;
- start another assessment of a structure that already has one, for a re-inspection, and switch between a structure's
  assessments;
- take photos with the phone's camera, or choose them from the phone, and add them to the assessment.

Every change is saved on the Mac straight away, and SDE works out the result again exactly as it does after an edit on
the Mac; the phone only shows what the Mac worked out. If the same assessment is open in the Mac's editor, the editor
updates.
Edit history records **Phone** as the way each change was made and the name the inspector entered when pairing as the
person who made it.

The phone form doesn't do everything the Mac does. These stay on the Mac:

- making an assessment **Final**, marking its letter sent, setting **Appeal**, and reopening a Final or Letter sent
  assessment;
- reports and letters, deleting, and import and export;
- the square-footage calculator, the depth table's damage suggestions, custom fields, and changing or removing photos
  already added.

## Using it

### On the Mac

1. Open **Settings** and choose **Phone form**.
2. Press **Start phone form**. SDE shows a QR code, the address phones use (for example `http://192.168.1.20:52814/`) and
   a 6-digit PIN.
3. The first time, macOS may ask whether SDE may accept incoming network connections, or find devices on your local
   network. Allow it; otherwise phones can't reach the Mac.

While the phone form runs, SDE keeps the Mac from going to sleep. The form stops when you press **Stop phone form**,
when you quit SDE, or automatically after 12 hours. The card shows how long is left.

### On a phone

1. Join the same Wi-Fi network as the Mac.
2. Scan the QR code with the camera and open the link, or type the address into the browser and use the PIN.
3. Type your name and tap **Pair**. The name goes into the Mac's edit history next to each change you make.
4. If the office has made teams, choose yours under **My assignments**; the phone remembers it. Tap a structure on the
   list, search for one (the code printed on a field worksheet works too), or tap **Add a structure**. Open a step and
   fill in the fields; each one is saved when you leave it ("Saved on the Mac"). Use **Add photo** to take or choose a
   photo.

   Each stop, in My assignments and in search results, has a **Navigate** link beside it. It opens directions in Apple
   Maps on an iPhone or iPad and in Google Maps elsewhere, to the structure's position when it has one and otherwise to
   its address. The first time the phone saves anything to a structure that is on a team's list as Assigned, the Mac
   marks that stop **Visited** (history says "Visited from the phone"). Done and Skipped stay as they are. When a
   structure is still Assigned on two lists (two events), the phone can't tell which is its team's, so neither changes;
   mark those on the Mac.

<p>
  <img src="screenshots/90-phone-find.png" alt="My assignments on the phone" width="260">
  <img src="screenshots/91-phone-edit.png" alt="An assessment open on the phone, with its result and status" width="260">
  <img src="screenshots/93-phone-damage.png" alt="Damage by element on the phone, with quick values for each element" width="260">
</p>

On **Damage by element**, tap one of the quick values for each element, or type an exact percentage in its box. Each
element shows its share of the replacement cost and its damage in dollars, and the step ends with the total damage. On
**Cost & depreciation**, each adjustment line saves when you leave its quantity or unit cost; **Add a line** shows the
next additional line.

Several phones can be paired at once. Each QR code and PIN can pair one phone and expires after 10 minutes; a new code
appears as soon as one is used. **New code** on the Mac makes a fresh one at any time. Each paired phone is listed on
the Mac with **Revoke**, which signs it out immediately.

An assessment that is **Final** or **Letter sent** can be read on the phone but not changed; the phone says so, and it
can be reopened on the Mac. To look at the structure again, tap **Start another assessment** at the bottom of the page.

### Rule checks

Under a field, a tinted box shows what the Mac's checks say about it: FEMA's validation rules (the editor's red and
yellow pins) and the quality checks that look at one assessment, run on the saved assessment after every save. They are
advice and never stop a save, and they look different from the plain red text the phone shows when a value can't be
stored. **Fix** (red) is a required rule or a quality error; **Check** (amber) is a recommended rule or a quality
warning. A check that is about no field the phone shows, such as "There are no photos", is listed in the **To check**
card under the result. The same message on one field is shown once.

The database's quality settings apply: thresholds, and findings someone set aside on the Mac stay hidden. The checks that
compare structures (same parcel, address or location, unusual value or flood elevation) and the photo checks need the
whole database or the photo files, so the phone doesn't run them. FEMA's green "suggested" rules and the quality notes
are left out, as the Mac keeps them out of its To check list. A required rule can name a field the phone doesn't show for
this structure; it then appears in the **To check** card. Each save adds about 4 ms on the Mac (three small reads).

### Status

The **Status** card sets **Draft** or **Reviewed**, the two statuses before a determination is made. The Mac has no
separate inspector and reviewer roles, so the phone allows only these two: Final and Letter sent lock an assessment and
are set on the Mac, and Appeal goes with the appeal recorded on the Mac. An assessment under appeal shows its status on
the phone, which says its status is changed on the Mac. Every status change is in edit history with the inspector's
name.

### Re-inspections

**Start another assessment** (under **Assessments of this structure**) asks once, then starts a new Draft assessment of
the same structure, as **New assessment for this structure** does on the Mac. Its own fields start empty; the address,
owner and building details are the structure's and are shared. The list above the button shows each assessment of the
structure; tap one to open it.

Before you add a photo you can mark the water line on it. Under **Mark the water line**, drag across the photo where the
water reached (drag again to redo it, or tap **Clear the line**). The two sliders place the line without dragging, and
the optional label can say, for example, "Water line 3 ft 2 in". The line is saved on the Mac in the same markup format
the Mac's photo markup uses, so it shows in reports like one drawn there. The phone only marks a photo as it adds it;
changing or removing marks on a photo already added is done on the Mac. If the browser can't show the photo (HEIC in
Chrome, for example), the step is hidden and the line can be drawn on the Mac.

Photos can be JPEG, PNG or HEIC, up to 25 MB each. HEIC photos (the iPhone's default format) are converted to JPEG on the
Mac, as when photos are added on the Mac. Before a JPEG is sent, the phone shrinks it to 2560 pixels on its long edge
(about 85% quality) when it is larger than that or over 3 MB, and keeps its date taken, position and the rest of its
Exif data, which the Mac's checks read. A photo that isn't a JPEG, or can't be shrunk, is sent as it was taken.

### When the signal drops

Changes to an open assessment (fields, damage, costs, status and photos) are saved on the phone first and sent to the Mac
one at a time, in the order you made them. If the Mac can't be reached, or it is busy, they wait and the page says, for
example, "3 changes waiting for the Mac. They send when this phone reconnects." The phone tries again when it is back
online, when you return to the page, and every 15 seconds. When the queue is empty the page says "Saved on the Mac." A
change the Mac refuses (for example a locked assessment) is dropped and its reason is shown beside the field.

Adding a structure and starting an assessment need the Mac to answer first, so they are not queued; the page says it
can't reach the Mac. Each queued photo carries an id, so a photo sent twice because the Mac's answer was lost is added
once. The waiting changes are kept by the browser for that address and port, so they survive a reload or a closed tab.
The Mac reuses the same port when the phone form starts again, so changes can also outlast a stop and start. After you
pair again, the page lists any changes made before the phone form was last started and asks whether to send them to the
Mac or discard them; nothing from an earlier run is sent until you choose. A queued change replaces the Mac's value for
that field when it arrives, even if someone edited that field on the Mac in the meantime. A browser with no storage
(some private tabs) keeps the queue only while the page stays open.

## Security

**Traffic is not encrypted.** The phone form uses plain HTTP, so anything sent between the phone and the Mac (owner
names and addresses, field values, photos, and the phone's session cookie) can be read by anyone who can watch traffic
on that network. Use it only on a network you trust: your organization's Wi-Fi, or a hotspot you control with a strong
password. Don't use it on open or shared public Wi-Fi.

Plain HTTP is the default because a Mac on a field network has no certificate a phone would trust; a self-signed one
would make every phone show a security warning that inspectors would learn to click through. If the network is not one
you trust, turn on [HTTPS mode](#https-mode).

What protects the phone form:

- **Off by default.** Nothing listens until someone presses Start on the Mac. It stops after 12 hours, when SDE quits, when
  someone presses Stop, and when the Mac opens another database. Stopping ends every phone's session.
- **Local network only.** The server listens only on the Mac's private network address (10.x.x.x, 172.16-31.x.x or
  192.168.x.x), never on every address, so it isn't reachable on a public address the Mac might have. It also refuses any
  request whose sender isn't on a private network or the Mac itself, and any request addressed to another host name (so
  a web page elsewhere can't reach it through a look-alike domain name).
- **Pairing.** Until a phone has paired, the server shows only the pairing screen. Pairing needs the one-time token in
  the QR code or the 6-digit PIN on the Mac's screen, so it needs someone who can see the Mac. Both work once and expire
  after 10 minutes. After 5 wrong PINs, PIN pairing pauses for 10 minutes (the QR code still works). Only the page and
  pairing are open to an unpaired phone; everything else needs pairing, however its address is spelled.
- **Sessions.** A paired phone gets a random 256-bit session cookie. Page scripts can't read it (HttpOnly), and
  SameSite=Strict restricts it from being sent with cross-site requests. The session ends when the server stops. The
  Mac keeps only a hash of the cookie, lists every paired phone and can revoke any of them.
- **Requests from other sites are refused.** Every request that changes something must carry a custom header
  (`X-SDE: 1`). A page on another site cannot add it without the browser asking the server first, and the server never
  allows that request. The page itself is served with a strict Content Security Policy and builds everything from
  text, never from HTML in the data.
- **Limits.** Requests are limited to 1 MB, photos to 25 MB, and uploaded files must be JPEG, PNG or HEIC images
  (checked by their content, not their name: a JPEG or PNG must describe a picture with a size, and a HEIC must convert).
  The Mac converts at most two HEIC photos at a time, and gives up on one after a minute.
- **Same rules as the Mac.** Values are checked like the editor checks them, including its lowest and highest numbers
  (an element's percent damaged from 0 to 100, a cost adjustment's quantity 0 or more), only elements and adjustments
  that apply to the structure are accepted, Final and Letter sent assessments can't be changed, and every change is
  recorded in edit history. Assessments checked out in a work package can be read but not changed. The phone can set
  only Draft or Reviewed, never to or from Final or Letter sent, and never out of Appeal.
- **A structure's own fields.** A structure's own fields (address, owner, flood zone, elevations) belong to all of its
  assessments, so the phone can't change them while another assessment of the structure is Final, Letter sent or
  checked out. The Mac's editor can; the phone is stricter, because a change there would also change the inputs of the
  locked assessment. A new assessment of such a structure can still be started from the phone, and its own fields
  filled in. Starting another assessment needs a separate, deliberate request from the page, so a double tap can't
  start two.

What it doesn't protect against:

- Someone who can watch traffic on the network can read what is sent, and could copy a phone's session cookie and act as
  that phone until it is revoked or the server stops.
- Anyone on the same network can open the pairing page. Without the QR token or PIN they can't get further, but they
  could use up the PIN attempts and pause PIN pairing for 10 minutes (the QR code still works).
- A paired phone can change any assessment that isn't Final, Letter sent or checked out (including marking it Reviewed),
  and add structures, assessments and photos. Pair only phones you trust, and revoke a phone that is lost.
- It checks devices by network address and pairing, not by user account. There are no passwords.

### HTTPS mode

HTTPS mode encrypts what the phone and the Mac send, so someone watching the network can't read it or copy the
session cookie. It is off by default. Turn it on in **Settings**, **Phone form**, with **Use HTTPS (needs a profile on
each phone)**, before pressing Start. Each phone then installs a certificate from your Mac once.

How it works: the first time HTTPS is turned on, SDE makes a small certificate authority on your Mac. It can vouch only
for private network addresses (10.x.x.x, 172.16-31.x.x, 192.168.x.x) and this computer, never for a web site, so a phone
that trusts it is not exposed to a forged certificate for a public site, even if the key leaked. Each time the phone form
starts, SDE makes a certificate for the address it listens on, valid for 2 days, and signs it with that authority. The
authority and its private key are in one file, `Phone Form Certificate/phone-form-ca.pem` in SDE's Application Support
folder (beside `app-settings.json`), readable only by your Mac account. SDE never puts it in a Keychain and never changes
the Mac's own trust settings.

To install the profile on an iPhone (once per phone):

1. Start the phone form. The card shows **Install the profile**, with its own QR code and address.
2. Scan that QR code, or open the address, in Safari on the phone. Tap **Allow** when Safari asks to download a
   configuration profile.
3. Open **Settings**, tap **Profile Downloaded**, then **Install**.
4. Open **Settings**, **General**, **About**, **Certificate Trust Settings**, and turn on full trust for
   "SDE phone form". Without this step the phone still refuses the address.
5. Check that the certificate's SHA-256 fingerprint on the phone matches the one on the Mac's card (the profile page
   also shows it).

Then scan the pairing QR code as usual; the address starts with `https://`. On Android (not tested), open the profile
address, download the `.cer` file and install it as a CA certificate in Settings, Security. Whether Android enforces the
authority's address limits is not confirmed.

The profile itself is downloaded over plain HTTP, because the phone can't trust the HTTPS address before it has the
profile. For that, SDE opens a second port on the same private address that serves only the profile page, the profile
(`/sde-ca.mobileconfig`) and the certificate (`/sde-ca.cer`), and nothing else: no pairing and no data. It applies the
same private-network and host-name checks and stops with the phone form. Someone on the same network could try to swap
the profile in transit, so compare the fingerprint on the phone with the one on the Mac. If the file is deleted or can't
be read, SDE makes a new authority at the next start in HTTPS mode, and the Mac says so: every phone then needs to
install the new profile (installing it replaces the old one).

The phone form remembers the port it used and tries it again at the next start in either mode, so the address a phone
bookmarks stays the same while the port is free and the Mac's network address doesn't change. If the port is taken, it
picks a free one.

### Networks where it won't work

Guest networks and some office networks keep devices from reaching one another ("client isolation"). Phones on those
networks can't reach the Mac. Use a network without client isolation, or a hotspot from a phone or a travel router. If
the Mac has no private network address (for example, it is connected only by a cellular modem with a public address),
the phone form won't start.

## For developers

- `src/Sde.Field`: the server (`FieldServer`, Kestrel minimal APIs), pairing and sessions (`PairingManager`), network
  checks (`NetworkAccess`), field reading and checking (`FieldApi`, built on `FieldCatalog` and `FieldRules`), and the
  page (`wwwroot/`, plain HTML, CSS and JavaScript, embedded). It references only Sde.Core and Sde.Data; the app supplies
  an `IFieldWriter` (its `AssessmentWriteCoordinator`, so changes reach the open editor) and an `IPhotoConverter`
  (`PhotoConversion`, which uses macOS's `sips`).
- `src/Sde.Field/LocalCertificateAuthority.cs`: the HTTPS mode's authority (made with .NET's own certificate classes, no
  extra package), its Name Constraints, leaf certificates and the Apple profile. `FieldServer` serves HTTPS with
  `FieldServerOptions.Https` and runs the profile listener; `tests/Sde.Field.Tests/HttpsTests.cs` covers them.
- `src/Sde.App/Services/PhoneFormService.cs` and `Views/PhoneFormPanel.axaml`: the Settings card, `caffeinate` while
  running, and stopping on quit.
- `tests/Sde.Field.Tests`: the server over real HTTP on 127.0.0.1 (pairing, cookies, the custom header, locks, uploads,
  history, element damage, cost adjustments, status and re-inspections, each checked against what the store's engine
  works out). The endpoints that change an assessment are `POST /api/assessments/{id}/changes`, `/elements`
  (`{"elements":[{"id":4,"damaged":50}]}`), `/costs` (`{"adjustments":[{"id":…,"quantity":…,"unitCost":…}],
  "additional":[{"line":1,"name":…,"quantity":…,"unitCost":…}]}`), `/status` (`{"status":"Reviewed"}`) and `/photos`, and
  `POST /api/properties/{id}/assessments` (`{"another":true}` for a structure that already has one).
- Status changes go through `IFieldWriter.SetStatusAsync`. Its default saves an editor open on the Mac first and catches
  it up after (with `ApplyAsync` and no change); a writer that can run the change inside its own write coordination can
  implement it instead. `tests/Sde.App.Tests/PhoneFormUiTests.cs`: the Settings card and a change reaching the open editor.
- The packaged app's `Info.plist` has `NSLocalNetworkUsageDescription` (see `tools/packaging/package_app.sh`).
