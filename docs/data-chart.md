# The interactive chart of the data page

`/data` charts the chosen type and days in the browser: the [browser reader](web-reading.md) reads and opens the
samples, and the chart covers **every** sample starting in the range or running into it. Without JavaScript nothing is
shown, as the keys stay in the browser.

## Using it

| Do | Result |
| --- | --- |
| Drag inside the chart | Selects a time range and loads it |
| Drag along the time axis | Scales time around the point grabbed (forward zooms in), then loads the new range |
| Drag along the value axis | Scales values (up zooms in); nothing is loaded |
| Point at, or tap, the chart | Shows the nearest value and its time |
| Double click the chart or the time axis, or "Reset" | Back to the range of the form, both scales fitted |
| Double click the value axis | Fits the value scale again |

With the chart focused: left and right read the samples one by one, Shift with them moves in time, `+` and `-` zoom
time, up and down zoom values, Enter at two samples selects the range between them, Escape drops a mark, `0` resets. The
buttons do the zooming and moving without keys or dragging. On touch screens a vertical swipe on the chart still scrolls
the page; the value axis takes vertical drags itself.

Times are UTC. The chart holds the samples that **start** in its range and those that started earlier and still run into
it, such as a night's sleep seen from midnight; the latter are said below the chart. The table lists only the samples
that start in the range. The line breaks where samples are missing for far
longer than usual. Category types (such as sleep) are drawn as bars from start to end at their code; sleep codes are
named. The table below the chart, which holds the first 200 samples of the days, remains the accessible form of the data.

Above 3,000 numbers, the browser reader sums them up in at most 600 steps of time, drawn as the mean with a band from minimum
to maximum (categories: a bar over the codes). Zooming in far enough gives the single samples again.

The chart never shows a partial range without saying so. Below it stand how many samples read carry no number, are in
another unit than the newest, could not be read or are too large, whether values lie outside a hand-scaled value axis,
and whether a limit ended the read early. In that case the part not read is shaded.

When the read is refused because the session ended, the chart and its values are emptied. The page empties them too
when it is left and if it comes back from the browser's back/forward cache, and at once on a lock or sign-out in another
tab of this browser (`js/lock.js`, over a `BroadcastChannel`; the message carries nothing else).

## The script

`wwwroot/js/chart` is plain ES modules, loaded from the instance itself under the unchanged Content-Security-Policy; no
library and no build step. The chart gets its data from a *source*, a function `(range, signal) => answer`
(`sealedSource` in `source.js` asks the browser reader). `test/js` tests its
pure parts, and the wiring of loading, dragging and keys against a stand-in page. Layout, looks and touch behaviour in a
real browser are not covered by automated tests.
