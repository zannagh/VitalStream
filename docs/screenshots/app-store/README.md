# App Store screenshots (draft)

Screens rendered at native pixel size on simulators of the matching iPhone, no device frame, PNG in
sRGB without an alpha channel, status bar 9:41 with full battery. Made by `ios/scripts/demo-snapshots.sh` (see
`../demo/README.md`).

Sizes used (as given in the task; Apple's "Screenshot specifications" page was not checked from here, so confirm it
before uploading):

- `1320x2868/`: 6.9" display, from an iPhone 17 Pro Max.
- `1284x2778/`: 6.5" display, from an iPhone 14 Plus.

Same five files in each light-mode folder:

| File | Shows |
| --- | --- |
| `entry-own-light.png` | Server choice: own server `health.example.org` chosen, the default is one tap away |
| `demo-overview-light.png` | Sync status, recent uploads, last data from Health |
| `demo-diagnostics-light.png` | Sync diagnostics |
| `demo-settings-light.png` | Settings and Health access |
| `demo-kit-light.png` | Recovery kit |

The "Demo mode: synthetic data, no server" banner is visible in the four light-mode demo screens.

`dark-1206x2622/` contains the iPhone 17 Pro overview, diagnostics, recovery kit, and settings, rendered with fictional data and no demo banner via `ios/scripts/demo-snapshots.sh shoot-store .`.
