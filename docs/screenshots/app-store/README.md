# App Store screenshots (draft)

Demo screens rendered at native pixel size on simulators of the matching iPhone, light mode, no device frame, PNG in
sRGB without an alpha channel, status bar 9:41 with full battery. Made by `ios/scripts/demo-snapshots.sh` (see
`../demo/README.md`).

Sizes used (as given in the task; Apple's "Screenshot specifications" page was not checked from here, so confirm it
before uploading):

- `1320x2868/`: 6.9" display, from an iPhone 17 Pro Max.
- `1284x2778/`: 6.5" display, from an iPhone 14 Plus.

Same five files in each folder:

| File | Shows |
| --- | --- |
| `entry-own-light.png` | Server choice: own server `health.example.org` chosen, the default is one tap away |
| `demo-overview-light.png` | Sync status, recent uploads, last data from Health |
| `demo-diagnostics-light.png` | Sync diagnostics |
| `demo-settings-light.png` | Settings and Health access |
| `demo-kit-light.png` | Recovery kit |

The "Demo mode: synthetic data, no server" banner is visible in all but the first. There is no switch to hide it; we
can decide later whether the listing should show it. Its text currently overlaps the navigation title (see the demo
README).
