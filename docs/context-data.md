# Context data: location and device events

Opt-in, off by default, per account **and** per phone. Two key groups, `location` and `device`, sealed on the phone
like health data (suite VS1). They are never writable through the API (blocked tier), and an API key needs its own
tick box (with a confirmation, like workout routes) to read each of them.

| Group | Types | Sealed content |
| --- | --- | --- |
| `location` | `VitalStreamContextLocation` | latitude, longitude (rounded to about a metre), accuracy, source (significant change, region exit, Wi-Fi change) |
| `location` | `VitalStreamContextVisit` | the same fields, source visit arrival or departure |
| `location` | `VitalStreamContextTrack` | the same fields, source activity, and when known the activity (walking, running, cycling, driving) and the speed (0.1 m/s); also every fix of a workout route |
| `device` | `VitalStreamContextWifi` | Wi-Fi connected or disconnected, with the network's name (only if the per-phone toggle is on) or a stable id |
| `device` | `VitalStreamContextCharging` | charging started or stopped |

## What the phone records

- Workouts: when a workout with a route syncs from Health, the phone records two location events of type
  `VitalStreamContextWorkout`, source `workoutStart` at the route's first point and `workoutEnd` at its last, at the
  times of those fixes. They are location data: recorded only while context data is on, also when workout routes are
  not synced, sealed and padded like every other location event (448 bytes, see
  `test/vectors/vs1/context-location.json`), and erased with the rest when context data goes off. Only workouts that
  start after recording was seen on count; their ids come from the route's own HealthKit id by a keyed hash, so a
  resend is refused.
- **Whole workout routes** (the owner's choice): the route is read whole and thinned to the Detailed preset's track
  spacing by the rule live track points follow (a fix is left out while it is both under 10 s and under 15 m from the
  last kept one; the first and last fix are always kept), so a Watch route of about a fix a second keeps roughly one in
  ten. Each kept fix becomes a track point (`VitalStreamContextTrack`, source `activity`, with the speed when Health
  knows it), so a Watch workout's route is in the location history like an activity session's points. They are location data like the rest: only while
  context data is on, also when workout routes are not synced, sealed and padded to the same 448 bytes, ids from the
  route's HealthKit id and the kept fix's index among all the route's fixes by the same keyed hash (a resend is refused), erased with the rest
  when context data goes off. They are written to the phone's log in one go and sent like every context type, at most
  500 a batch (the server's batch limit). A route Health gives empty or not in time is tried again on the next syncs,
  three times in all, and then left out; the others go on. A route deleted in Health (with its workout) sends
  deletions of both events and of each of its points; the phone keeps which fixes of the last 200 routes were kept for
  that (an older route's deletion reaches its start and end only, long after its points left the phone's 21 days).
  The log's limits hold for them too: 21 days, 20,000 events, track points dropped first; thinned, an hour's walk is
  about 360 points, so it neither crowds out live tracks nor fills a day's map (2,000 location records). While the routes group is on, the route itself shows on the map, and these points, being phone location
  points within the workout's window, are left off the map and out of the timeline as the page does for all of them.
- Turning context data on asks Health for workout route read access alone (nothing else, and no sync starts before the
  owner agreed to syncing). Someone who had context data on before sees a row in its settings to allow it while Health
  was never asked.
- Location: significant location changes and visit monitoring (the battery-friendly way), plus one fix when the Wi-Fi
  network changes. That is the **Battery saver** preset, the default.
- Other presets (Balanced, Detailed during activity, custom; Settings → Location detail) add activity sessions. A
  custom rule comes from fixed choices within the engine's limits (never more than Detailed). Motion & Fitness is asked
  for only when such a preset is chosen, after the app explains why.
- **Location recording diagnostics** (Settings, the row right under Location detail, with today's minutes on it) shows
  today's minutes of activity recording, when the last session started and stopped with the battery at each, what the
  last wake decided and why (a reason code: started, already running, live updates refused, no motion data, not moving,
  moving too short, Low Power Mode, heat, low battery, daily cap), and the minutes iOS counted at high accuracy
  (MetricKit). Numbers only, on the phone, never uploaded, erased when recording is turned off. Turning recording off
  and on again also starts today's minutes (and the daily cap) at zero, since turning off erases the rules' state. A
  significant change, a visit departure or leaving a 150 m departure region (`CLMonitor`) wakes the app; it reads the
  last 30 minutes of motion (`CMMotionActivityManager`, which asks for Motion & Fitness once), since Core Motion may
  report a steady walk only once, when it began; the rules look at the last 5 minutes and the activity under way. A confirmed walk, run or ride starts live
  updates (`CLLocationUpdate.liveUpdates` with a `CLBackgroundActivitySession` and the blue indicator; a session that
  starts while the app is in the background uses standard location updates, with Always authorization; when iOS refuses
  them, the diagnostics say so and the next decision asks again), recorded as track points at the preset's spacing. Sessions stop by the rules engine (no motion, slow,
  3 hours, daily cap, Low Power Mode, low battery, heat). Motion values decide only and never leave the phone; a track
  point carries only the kind of movement.
- Turning recording off, on the phone or by the account, stops live updates and the background session, removes the
  departure region (also one an earlier run set) and erases the rules' state.
- Authorisation: When In Use is requested when the owner turns the feature on; Always only when they tap "Allow in the
  background" afterwards, which is what lets iOS start the app for a move or a visit.
- Wi-Fi events: connected and disconnected. The network is a hash (HMAC-SHA256 with a 32-byte secret that is made on
  the phone and never leaves it, truncated to 6 bytes) of the router's gateway address, unless "Record Wi-Fi network
  names" is on. Only then is the network's name read at all (`NEHotspotNetwork.fetchCurrent`, which needs the
  `com.apple.developer.networking.wifi-info` entitlement, now in the entitlements file, and location access); if it
  cannot be read, the gateway hash is used. A gateway hash is coarse: networks that share a router address share an id.
- Charging changes are recorded when the app runs or wakes, comparing with the last state it saw.
- The phone records only while its toggle is on **and** the last verified manifest lists the two groups; it checks that
  before recording and before sending. When the manifest drops them, recording stops and the unsent log is erased.
- **Turning it on for the account from the phone** (when this phone holds the keys): with the toggle on and the groups
  not listed yet, Settings shows "Turn on for your account". After Face ID the phone makes the `location` and `device`
  keys (group epoch 1, or one above an earlier listed epoch), keeps them sealed under RK in its key file with the other
  group keys before anything is sent, sends their seals, then signs and sends a change 0 that lists them beside the
  other groups and keeps the grants (`ContextGroupsActivation`). A lost reply leaves the change 0 waiting in the slot:
  the next try, or any flow that sends what waits, sends the same bytes, and a retry before that takes the same keys
  from the key file again. Every flow that sends what waits (turning it on, a grant's approval or stop, a new kit)
  first sends the seals of keys not listed yet again, so a change 0 the server refused for want of them goes through.
  Only when the manifest intake itself refuses what waits for good (a 409 with one of its reasons that never pass,
  such as `seals` or `Rollback`) and the server's head, read with a 200, names none of it, does the phone drop it, so
  nothing stays blocked behind it; any other answer (a 409 or 400 from the device check, a proxy's 403, a 404 head, a
  freeze) leaves it waiting. The keys stay in the key file, and the next try sends them again. A grant's stop dropped
  this way shows on the key's screen, so the owner can stop it again. Recording starts once the next sync has verified the new manifest. A new kit, a move to a
  new phone and a recovery copy the listed groups (new keys one epoch up, the old ones sealed as history), and a
  grant's change 0 keeps them, so it stays on.
- **Turning it off on the phone stops recording only.** The groups stay listed: a reader or webhook grant ends as soon
  as the manifest stops listing a group it names, so dropping them would end every location and device grant. Stored
  data, webhooks and readers stay; the web shows that it was turned on from the phone.
- Events wait on the phone in one file plus a journal of the latest ones (readable after first unlock, not backed up, 21 days and 20,000 events at most, track points dropped first and visits last;
  event numbers are never reused, even after a wipe or an unreadable file; nothing older than 21 days is sent). They are sealed and sent with the normal sync, dropped from the
  file once acknowledged, and follow "Upload over mobile data": they are small, so they go on cellular unless that
  setting is Off.
- A Wi-Fi join takes one location fix at reduced accuracy (about 100 m), at most once in ten minutes.
- iOS may hand over the same fix or visit more than once (when monitoring starts in a relaunched app, or a Wi-Fi fix
  that the significant-change monitor reports too). Monitoring starts once per run, and the log records an event only
  once for its type, exact time and place (or device event), whatever its source; the last 128 such keys are kept with
  the log, so a repeat after the first was sent is caught too. Track points and deletions take no key (iOS does not
  repeat them, and track points would push out the others).

## Server

- **Accounts whose phone holds the keys** (every account made since phone setup): the phone turns context data on.
  It makes the two group keys, sends their seals under RK (`POST /sync/v1/phone-manifest/seals`) and then a change 0
  that lists both groups (see [phone keys](phone-keys.md#adding-a-group-post-phone-manifestseals-first)). The server
  takes no newly listed group without its seal, so a recovery, a new phone and the next kit carry the keys on. The
  anchored phone manifest is the switch: on while it lists both groups, with no web flag involved. `/security/context`
  shows whether the phone turned it on and the stored count, and offers deleting what is stored (a fresh passkey
  sign-in; no key is needed for it). The phone never drops the groups
  again: a reader or webhook grant ends once the manifest no longer lists a group it names, so turning context data off
  on the phone stops recording there only, and stored data, webhooks and readers of it stay.
- Accounts whose keys the server holds (made before phone setup): the account switch is the **signed key manifest**: the `location` and `device` group keys are listed in it only while
  the owner has context data on. Turning it on or off publishes a new manifest (counter up, signed with the identity key
  in the unlocked session), so a database writer cannot turn it on: the upload check also needs the group in the
  anchored manifest. `users.context_data_enabled` mirrors it for the pages. A full key rotation and an account reset start with it off.
  A manifest is published only if the stored one is the anchored one and signed by the
  unlocked identity key. Every other manifest (a group rotation, a new queue-signing key) carries the context state of the signed manifest it
  replaces, never the database flag. Turning it on for an account older than this feature first creates the two group
  keys.
  While off, a batch of either group is refused with **423**; the phone pauses only those groups for six hours and
  everything else syncs. "Sync now" ends that pause too, also while a sync is running. If the switch goes off during a
  sync and a batch is refused with 409 instead, the phone fetches the manifest again, sees the groups gone and pauses
  them the same way. On either refusal the phone fetches the manifest at once, so recording stops without waiting for
  the next sync. Whether a batch may still go is asked when its turn on the device session comes, retries too.
- One check (`ContextSwitch`) serves uploads, webhooks and API reads. The web flag has no say: **on** is the newest
  phone manifest the anchor vouches for listing both groups; **off** is such a manifest without them; no manifest the
  anchor vouches for, or an account that does not read as phone-keyed (a server manifest still in its row), is
  **not known**.
- Webhooks send stored location and device records only while it is on. The dispatcher reads the newest change, then
  the switch, when it chooses a range, and asks again before every attempt, so a switch turned off in between still
  holds them back and a record stored after it came on again is never passed over. What it passes over while off is
  passed over for good (`webhooks.context_skipped_through`, under the row tag), so turning it on again, a retry or a
  resync never sends it. While not known, a hook that carries those groups waits, health records included, and passes
  nothing over: it has one cursor, so sending the rest would pass the context records. The Webhooks page says why it
  waits. While off, deletions (tombstones without data) still go. See [webhooks](webhooks.md#what-arrives).
- API reads: unless it is on, a page or a single sample of either group answers **423**, the type list and sync status
  leave both groups out, and the change feed leaves out their stored rows but keeps their deletions. The feed marks
  nothing: a page read gets the data once it is on.
- The web has no switch any more: on an account whose phone holds the keys, the phone's manifest is the switch. Turning
  it off keeps stored data. The owner deletes it on `/security/context` (`POST /account/context/delete`, a passkey
  sign-in at most 10 minutes old): every location and device sample is marked deleted with no undo window, so the
  hourly purge drops their ciphertext (the change feed only carries a tombstone). It leaves
  the owner a notice (`ContextDataDeleted`, shown on the web and on the phone).
- Phones skip a group without a key. Deploy the server before a phone build that sends these types.
- `/context` lists points and events for one day in time order, read and opened in a browser the phone approved by
  the [browser reader](web-reading.md); the server renders only the frame and sees no position. Days and times are in
  the browser's own time zone, which the page's script reads from `Intl` and does not send. A time of day that comes
  twice carries its offset. Opening the page shows the newest day with locations (or, without any, with events), and
  draws the day's locations on a map; a map that cannot start, or whose images cannot be loaded, says so. Without
  JavaScript nothing is shown.

## The map

The line joins the day's location points in time order; arrivals, departures, Wi-Fi changes and significant changes
have their own marks, and each point's accuracy is a circle around it. Pointing at or tapping a point reads its time
and accuracy. Drag, wheel with Ctrl or Command, double click, the buttons or the keyboard (arrows, `+`, `-`, `N` and `P` for the next
and previous point, `0` for all) move it. It draws up to 2,000 location records of the day, the newest, and says when
there are more or when some could not be read. The list below it holds the same points.

**Workout routes** are on the same page and map, but they are health data, not context data: they show when the
browser's grant opens the `routes` group, **also while context data is off**, and are read in the browser like the
rest of the page. Each route that runs on the chosen day (in the viewer's zone; one
that started up to a day earlier counts too) is a layer of its own: a thick dashed line from a running figure at its
first point to a walking figure at its last, labelled with the workout's kind and time when its workout sample can be
read (of overlapping workouts, the one overlapping the route most), else "Workout route" and the route's own time. The
timeline has a "Workout started" row at the route's first point and a "Workout ended" row at its last, each on the day
it falls in and once per day. During the workout (the workout sample's start to
end, both included, else the route's first to last point) the route takes precedence over the phone, which may have
stayed at home: the phone's location points in that window are left off the map and out of the timeline, and the start
row says how many, the same count the map gives; Wi-Fi and charging events keep their rows.

A route's summary and chunks all carry the series' start and end, so the page lists the day's route records (chunks
stay sealed: they are over a view's 8 KiB) and reads each series whole, its chunks in their order, at most 65 records
of up to 64 KiB each per read. A day shows up to 8 routes and 12,000 points; past that every route is thinned evenly,
first and last points kept. The map says "incomplete" only when something was left out: by that budget, by the phone
(`omitted`), a missing chunk (also a gap in the chunk numbers; a chunk sent twice counts once), or as unreadable.
Route coordinates are never logged.

The phone's own workout events (above) show with the same figures, on the map and in the timeline, and are never
hidden by a route's window. An event belongs to the route whose workout window (with a minute's slack) holds it, of
several the one whose start or end is nearest, so back-to-back workouts never take each other's events. It is then
that route's "Workout started" or "Workout ended" row and carries its detail, so there is never a second row; the route
adds a row of its own only for an end the phone has no event for. Without a route (routes not synced, or the routes group off) they are rows of their own with their
position.

**The background is off by default**: points are drawn on a plain surface, and the browser asks nobody for anything.
The operator may set a tile source. Even then no image is requested until the viewer taps "Load map images", on each
page view anew, with a line beside the button saying what that tells the tile host. The setting:

| Setting | Chart value | |
| --- | --- | --- |
| `VitalStream:Map:TileUrl` | `map.tileUrl` | Empty (default): off. `https://tile.openstreetmap.org/{z}/{x}/{y}.png` turns on OpenStreetMap's tiles. Any other https address of one host with `{z}`, `{x}` and `{y}` once each in its path works too. Anything else stops the start |
| `VitalStream:Map:Attribution` | `map.attribution` | The credit shown on the map. Required for a host other than OpenStreetMap's; for that one the map shows its credit and a link to report a map issue |

With a source set, only `/context` gets that one origin added to `img-src`; the rest of the policy, and every other
page, stay as they are.

**Using OpenStreetMap's servers** is subject to their
[tile usage policy](https://operations.osmfoundation.org/policies/tiles/): best effort without any guarantee, access
may be blocked at any time, and no bulk or offline use. The map keeps to it as follows: attribution on the map, the
standard address, tiles loaded by the viewer's browser (no proxy, its caching as the server's headers say), only the
tiles on screen, only after the viewer's tap and only once the view rests (no prefetch), and this site's origin as the `Referer` of tile requests
(`referrerpolicy="origin"` on those images only; pages keep `same-origin`). The policy also asks not to send personal
data to their services: whether the areas you look at are acceptable to send is the operator's decision. Read the
current text before turning it on, or use a tile server you run.

The viewer is a small script of the instance's own (`wwwroot/js/map`, a canvas) rather than a library: the map needs
one tile layer, a line and some marks; this adds no third-party code to a page that holds locations, needs nothing from
the content security policy beyond the tile images, and decides itself what is requested, when, and with which referrer.

## SECURITY

**What the server sees.** Group (`location` or `device`), event type (`VitalStreamContextLocation`, `…Visit`,
`…Track`, `…Wifi`, `…Charging`), the time rounded down to the minute (the exact time is inside the sealed record), upload time, and one
fixed size: every context event is padded to the same length before sealing. It does not see coordinates, accuracy, networks,
names or whether a Wi-Fi event is a connect or disconnect; those are inside the sealed payload. The type tells it that
a Wi-Fi or charging event happened, and which minutes hold a visit, a track point or another location, and timing leaks routine (when a phone leaves Wi-Fi). While the web session is
unlocked the server holds the plaintext for the pages and API reads that decrypt, as with health data (design D2).

**What the tile server sees** (only when the operator sets a tile source, off by default, and the viewer taps "Load map
images"): for each such viewing of the
map, the viewer's IP address, browser identification, this instance's origin (as `Referer`), the time, and which tiles
are fetched, that is which areas at which zoom levels. The map first shows the area of the day's points, so this tells
the tile server roughly where the account was, and zooming in narrows it to some tens of metres: **it learns locations,
approximately**. It is not sent coordinates, accuracy, the points' times, the line, or anything naming the account, and
nothing goes through the VitalStream server. Any cookies the browser itself holds for that host travel as the browser's
rules allow. The tile server's own privacy policy and logs apply.

**Retention.** On the phone: unsent events stay for 21 days (inside the 23 days a deletion's tombstone lasts at least: 30 days, minus the undo window deletion skips, so nothing
is resent after its tombstone is gone) or until the log holds 20,000 newer ones (track points go first, visits last); sent ones are dropped; erased at once when the feature is turned off or the phone is unpaired. On the
server: kept until the owner deletes it; deletion drops the ciphertext within an hour and the tombstone after 30 days.
Backups keep it for up to 30 days like all deleted data.

**Opt-in.** Two switches, both off: the account switch (signed into the manifest: on the phone with Face ID when it
holds the keys, else on the web with a passphrase step-up) and the phone's toggle. A phone that is on while the account is off records and sends nothing; if something reaches the server
anyway it answers 423 and retains nothing.
**Opt-out.** Phone toggle off: recording stops and the unsent log and the Wi-Fi secret are erased. Account switch off (server-keyed accounts only; a phone-keyed account keeps the groups listed once on):
uploads are refused from then on. "Delete the stored data" removes what is already stored.

**Other risks.** A leaked read key that was ticked for these groups reads this data (scopes are cryptographic, per group,
as for routes). The phone's log is plaintext in a file protected until first unlock, like HealthKit's own caches, so a
stolen unlocked phone has it. Network ids are not secret from someone who holds the phone (they can see the secret).
