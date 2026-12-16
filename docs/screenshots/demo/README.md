# Demo mode and server choice screenshots

Real screens of the iOS app, on made-up data, in light and dark. iPhone 17 Pro, 1206x2622 px, status bar 9:41.
Regenerate with `ios/scripts/demo-snapshots.sh build` and `ios/scripts/demo-snapshots.sh shoot <repo root>`.

How they are made: a small snapshot app is built from the app's own views and run on a simulator that is booted with
`simctl` only (no Simulator window). It uses in-memory stand-ins, so no Keychain, Health or network is touched. The
script makes its own simulators and deletes them afterwards.

The "Demo mode" banner is visible in all demo screens.

| File (`-light` / `-dark`) | Shows |
| --- | --- |
| `entry-default-*.png` | First screen, top: the default server selected, with "Use my own server", scan and create-account buttons |
| `entry-bottom-*.png` | The same screen scrolled to its end, showing "Try with sample data" and the recovery option |
| `entry-typing-*.png` | The server field with the self-chosen host `health.example.org` typed in, next to Save and Cancel |
| `entry-own-*.png` | `health.example.org` chosen as the server, with "Use my own server" and the way back to the default server |
| `demo-overview-*.png` | Demo home: sync status, recent uploads, last data received from Health, with freshness chips |
| `demo-diagnostics-*.png` | Sync diagnostics: background wake log and per-type counts |
| `demo-settings-*.png` | Settings: server, pinned key, Health access per type group |
| `demo-kit-*.png` | Recovery kit with a made-up code |

Notes:

- The overview, with its uploads section, is one screen; `DemoUploadsSection` has no shot of its own.
- Each screen shows its top; long lists continue below the fold.
- The banner currently overlaps the navigation bar's title text in these renders (both on the overview and on pushed screens).
