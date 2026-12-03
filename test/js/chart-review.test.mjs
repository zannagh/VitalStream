// Review findings of the data page's chart: forgetting on refusals and on leaving, samples that run into a range, gaps
// with doubled timestamps, retrying, and errors that must stay on screen. All numbers are made up.
import assert from "node:assert/strict";
import { test } from "node:test";
import { createExplorer } from "../../src/VitalStream.Web/wwwroot/js/chart/explorer.js";
import { notes } from "../../src/VitalStream.Web/wwwroot/js/chart/notes.js";
import { nearest, overlaps, runs, toSeries, valueDomain } from "../../src/VitalStream.Web/wwwroot/js/chart/series.js";
import { SourceError } from "../../src/VitalStream.Web/wwwroot/js/chart/source.js";
import { fakeFrame, installDom } from "./fake-dom.mjs";

installDom();

const settled = () => new Promise((resolve) => setTimeout(resolve, 5));
// Zooming by button or key waits a moment before it loads.
const paused = () => new Promise((resolve) => setTimeout(resolve, 450));

const answer = (more = {}) => ({
  mode: "raw", fromUs: 0, beforeUs: 2000e6, unit: "count", category: false, rows: 2,
  points: [500e6, 1000e6].map((startUs) => ({ startUs, endUs: startUs, value: 7 })),
  buckets: [], bucketUs: 0, omitted: { unreadable: 0, tooLarge: 0, noNumber: 0, otherUnit: 0 }, limit: null, coveredFromUs: null,
  startedBefore: 0, ...more,
});

// A source that answers each call with the next step: an object, or a status to refuse with.
function steps(...list) {
  let call = 0;
  return async () => {
    const step = list[Math.min(call++, list.length - 1)];
    if (typeof step === "number") {
      throw new SourceError(step);
    }

    return step;
  };
}

async function started(source, options = {}) {
  const frame = fakeFrame();
  const explorer = createExplorer(frame.root, source, { type: "made-up", range: { fromUs: 0, beforeUs: 2000e6 }, ...options });
  await settled();
  return { ...frame, explorer };
}

const summed = answer({ mode: "buckets", points: [], bucketUs: 1e6, buckets: [{ startUs: 500e6, count: 2, min: 7, max: 7, mean: 7 }] });

for (const status of [401, 403]) {
  test(`a ${status} takes the chart, its readout and its memory away`, async () => {
    let wiped = 0;
    const { parts, buttons, explorer } = await started(steps(summed, status), { refused: () => wiped++ });
    parts.plot.fire("pointermove", { clientX: 250 });
    assert.notEqual(parts.readout.textContent, "");
    buttons[0].fire("click");
    await paused();
    assert.equal(explorer.series, null);
    assert.deepEqual([parts.plot, parts.xAxis, parts.yAxis, parts.notes].map((part) => part.children.length), [0, 0, 0, 0]);
    assert.deepEqual([parts.readout.textContent, parts.shown.textContent, parts.table.value], ["", "", ""]);
    assert.equal(parts.chart.hidden, true);
    assert.equal(wiped, 1);
  });
}

test("leaving the page, and coming back from the back cache, leave nothing", async () => {
  const { guard } = await import("../../src/VitalStream.Web/wwwroot/js/chart/privacy.js");
  const { parts, explorer } = await started(steps(answer()));
  const listeners = {};
  let emptied = 0;
  const page = { querySelectorAll: () => [{ replaceChildren: () => emptied++ }] };
  guard({ addEventListener: (type, listener) => (listeners[type] = listener) }, page, explorer);
  listeners.pagehide({});
  assert.equal(explorer.series, null);
  assert.equal(parts.plot.children.length, 0);
  assert.equal(emptied, 1);
  listeners.pageshow({ persisted: false });
  assert.equal(parts.status.textContent, "");
  listeners.pageshow({ persisted: true });
  assert.match(parts.status.textContent, /Reload/);
});

const running = toSeries(answer({ fromUs: 100, beforeUs: 1000, startedBefore: 1, points: [{ startUs: 0, endUs: 500, value: 42 }, { startUs: 900, endUs: 900, value: 1 }] }));

test("a sample that runs into the range is drawn from its start, and said", () => {
  assert.equal(overlaps(running, running.items[0], [100, 1000]), true);
  assert.equal(overlaps(running, running.items[0], [500, 1000]), false);
  assert.ok(valueDomain(running, [100, 800])[1] >= 42);
  assert.equal(nearest(running, 120), 0);
  assert.match(notes(running).join(" "), /1 sample started before the loaded range and lasts into it/);
});

test("a limit reached only by samples running in is said so", () => {
  const series = toSeries(answer({ limit: "rows", coveredFromUs: 0 }));
  assert.match(notes(series)[0], /^Incomplete: not all samples that started before this range and last into it were read/);
});

test("a limit says that samples at the cut may be missing too", () => {
  const series = toSeries(answer({ limit: "rows", coveredFromUs: 500e6 }));
  assert.match(notes(series)[0], /some that start at that very time may be missing too/);
});

test("two sources with the same timestamps still show a gap", () => {
  const points = [0, 0, 100, 100, 200, 200, 5000, 5000].map((startUs) => ({ startUs, endUs: startUs, value: 1 }));
  assert.deepEqual(runs(toSeries(answer({ points }))).map((run) => run.length), [6, 2]);
});

test("reset tries again after a first load that failed", async () => {
  const { parts, buttons } = await started(steps(503, answer()));
  assert.equal(parts.chart.hidden, true);
  buttons[4].fire("click");
  await settled();
  assert.equal(parts.chart.hidden, false);
  assert.equal(parts.status.textContent, "");
  assert.ok(parts.plot.children.length > 0);
});

test("marking a selection keeps a load error on screen", async () => {
  const { parts, buttons } = await started(steps(summed, 429));
  buttons[0].fire("click");
  await paused();
  assert.match(parts.status.textContent, /Too many requests/);
  const key = (name) => parts.plot.fire("keydown", { key: name });
  key("ArrowRight");
  key("Enter");
  assert.match(parts.status.textContent, /Too many requests.*Start of the range marked/);
  key("Enter");
  assert.match(parts.status.textContent, /Too many requests/);
  key("Escape");
  assert.match(parts.status.textContent, /Too many requests/);
});
