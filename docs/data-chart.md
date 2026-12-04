# The interactive chart of the data page

`/data` draws a chart on the server from the newest 200 samples of the chosen type and days, and lists them in a table.
With JavaScript, the chart is replaced by an interactive one that covers **every** sample starting in the range or running into it. Without
it, or if the first load fails, the page stays as the server drew it.

## Using it

| Do | Result |
| --- | --- |
| Drag inside the chart | Selects a time range and loads it |
| Drag along the time axis | Scales time around the point grabbed (forward zooms in), then loads the new range |
| Drag along the value axis | Scales values (up zooms in); nothing is loaded |
| Point at, or tap, the chart | Shows the nearest value and its time |
| Double click the chart or the time axis, or "Reset" | Back to the range of the form, both scales fitted |
| Double click the value axis | Fits the value scale again |
| "Show this range in the table" | Posts the form with the exact range, so the table and the page follow it |

With the chart focused: left and right read the samples one by one, Shift with them moves in time, `+` and `-` zoom
time, up and down zoom values, Enter at two samples selects the range between them, Escape drops a mark, `0` resets. The
buttons do the zooming and moving without keys or dragging. On touch screens a vertical swipe on the chart still scrolls
the page; the value axis takes vertical drags itself.

Times are UTC. The chart holds the samples that **start** in its range and those that started earlier and still run into
it, such as a night's sleep seen from midnight; the latter are said below the chart. The table lists only the samples
that start in the range. The line breaks where samples are missing for far
longer than usual. Category types (such as sleep) are drawn as bars from start to end at their code; sleep codes are
named. The table, which holds the newest 200 samples of the range, remains the accessible form of the data.

Above 3,000 numbers, the server sums them up in at most 600 steps of time, drawn as the mean with a band from minimum
to maximum (categories: a bar over the codes). Zooming in far enough gives the single samples again.

The chart never shows a partial range without saying so. Below it stand how many samples read carry no number, are in
another unit than the newest, could not be read or are too large, whether values lie outside a hand-scaled value axis,
and whether a limit ended the read early. In that case the part not read is shaded.

When the server answers that the session ended or is locked, the chart, its values and the page's tables are emptied.
The same happens when the page is left (the way from here to locking or signing out) and if it comes back from the
browser's back/forward cache.

A lock or sign-out in another tab empties them at once: every page that comes up locked or without a session says so to
the browser's other tabs of this instance (`js/lock.js`, over a `BroadcastChannel`; the message carries nothing else).
A session that ends without any page loading, such as after idling or by a lock from another browser, is still noticed
at the next load, as is every lock in a browser without `BroadcastChannel`.

## The endpoint

`POST /account/data/series`, for the page's own script. It authenticates with the session cookie, so it requires the
instance's `Origin`, the page's antiforgery token in `X-CSRF-TOKEN`, and an unlocked session. It is not part of the
REST API.

```json
{ "type": "HKQuantityTypeIdentifierStepCount", "fromUs": 0, "beforeUs": 86400000000 }
```

`fromUs` (included) and `beforeUs` (excluded) are microseconds since the Unix epoch, UTC; either may be left out. The
series holds the samples that start in the range and those that started before `fromUs` and still run at it (a night's
sleep seen from midnight); `startedBefore` counts the latter, each of which appears once, in buckets as at `fromUs`. The
answer holds `mode` (`raw` with `points`, or `buckets` with `buckets` and `bucketUs`), `unit`, `category`, `rows` (samples
read), `omitted` (counts by reason), and `limit` (`rows`, `bytes`, `time` or null) with `coveredFromUs`. The read goes
newest first, the samples running into the range last, so when a limit ends it, samples older than `coveredFromUs`, and
possibly some at that time, are missing; `coveredFromUs` equal to `fromUs` means only samples running into the range are.

| Bound | Value | Past it |
| --- | --- | --- |
| Body | 1 KiB | 413 (400 when sent without a length) |
| Samples read | 100,000 | answers with what was read, `limit: "rows"` |
| Ciphertext opened | 32 MiB | `limit: "bytes"` |
| Reading time | 8 s | `limit: "time"` |
| Whole request, and each query | 15 s, 5 s | 503 |
| One sample's ciphertext | 8 KiB | counted as too large, never loaded |
| One sample's payload | 4,096 characters | counted as too large |
| Reads at once | 2 per account, 3 in all | 429, 503 |
| Requests | 60 per minute per client and per account, counted apart from sign-in, unlock and lock | 429 |

Other refusals: 401 without a session, 400 for a missing token or a bad body, 403 when locked (also if the session is
locked during the read). Refusals are bare statuses. A request the browser abandons stops the read.

## What stays private

Type and range travel in the body, never in an address, and are not logged. Responses are `no-store`. Samples are opened
the same way as for the page's table, held only while the answer is built, and no plaintext or summary is stored.

## The script

`wwwroot/js/chart` is plain ES modules, loaded from the instance itself under the unchanged Content-Security-Policy; no
library and no build step. The chart gets its data from a *source*, a function `(range, signal) => answer`
(`source.js` asks the server). Decryption in the browser would be another source with the same answers. `test/js` tests its
pure parts, and the wiring of loading, dragging and keys against a stand-in page. Layout, looks and touch behaviour in a
real browser are not covered by automated tests.
