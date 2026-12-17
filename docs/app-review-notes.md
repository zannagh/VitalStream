# App Review notes

The text below goes into App Store Connect, under App Review Information, Notes.

---

VitalStream sends a person's Apple Health data, encrypted on the iPhone, to a VitalStream server that the person runs
themselves or was invited to. There is no shared public service and no sign-in inside the app, so no demo account can
be given.

To review the app without a server, tap "Try with sample data" on the first screen. The demo:

- shows the app as if set up, with the server "demo (no server)", sync status and recent uploads, Sync diagnostics with
  types and counts, a few background wakes, notices, settings, and a recovery kit with a made-up code marked "Demo";
- uses synthetic data only, fixed in the app and held in memory; a banner on every screen says "Demo mode";
- makes no network request, creates no Keychain item or key, and never writes to Health;
- offers Health's read-access sheet under Settings, so the permission flow and the list of types can be seen; nothing
  read is uploaded;
- ends with "Leave demo", which returns to the first screen and keeps nothing. While the demo is open, no real setup
  can start.

Real use needs a VitalStream server, self-hosted or one the person was invited to. The person creates their account on
the server's web page with a passkey, and the page then shows a setup QR code that the app scans. The iPhone then
creates the account's keys, which stay on it, and shows a recovery kit to keep. The app then asks for read access to
Health and syncs in the background.
