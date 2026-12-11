// The explorer as a whole against a stand-in page and a made-up source: loading, dragging, keys and refusals. It shows
// that the wiring runs; how the chart looks is not tested.
import assert from "node:assert/strict";
import { test } from "node:test";
import { createExplorer } from "../../src/VitalStream.Web/wwwroot/js/chart/explorer.js";
import { SourceError } from "../../src/VitalStream.Web/wwwroot/js/chart/source.js";
import { fakeFrame, installDom } from "./fake-dom.mjs";

installDom();

const settled = () => new Promise((resolve) => setTimeout(resolve, 5));

const answer = (range, more = {}) => ({
  mode: "raw", fromUs: range.fromUs, beforeUs: range.beforeUs, unit: "count", category: false, rows: 3,
  points: [0, 500e6, 1000e6].map((startUs) => ({ startUs, endUs: startUs, value: startUs / 1e6 })),
  buckets: [], bucketUs: 0, omitted: { unreadable: 0, tooLarge: 0, noNumber: 0, otherUnit: 0 }, limit: null, coveredFromUs: null,
  ...more,
});

async function started(source) {
  const frame = fakeFrame();
  const explorer = createExplorer(frame.root, source, { type: "made-up", range: { fromUs: 0, beforeUs: 2000e6 } });
  await settled();
  return { ...frame, explorer };
}

const drag = (surface, from, to) => {
  surface.fire("pointerdown", { clientX: from, clientY: from });
  surface.fire("pointermove", { clientX: to, clientY: to });
  surface.fire("pointerup", { clientX: to, clientY: to });
};

const drawn = (surface, name) => surface.children.filter((child) => child.attributes.get("class") === name).length;

test("the first load draws the series and fills the table button's range", async () => {
  const { root, parts } = await started(async (range) => answer(range));
  assert.equal(root.hidden, false);
  assert.equal(drawn(parts.plot, "chart-line"), 1);
  assert.ok(parts.xAxis.children.length > 1 && parts.yAxis.children.length > 1);
  assert.equal(parts.table.value, "0:2000000000");
  assert.match(parts.shown.textContent, /Values in count/);
});

test("a drag in the plot selects a range; complete raw data needs no new read", async () => {
  const asked = [];
  const { parts } = await started(async (range) => (asked.push(range), answer(range)));
  drag(parts.plot, 100, 600);
  await settled();
  assert.equal(parts.table.value, "200000000:1200000000");
  assert.equal(asked.length, 1);
});

test("a selection in summed data loads it, and a refusal is said while the old chart stays", async () => {
  const asked = [];
  const buckets = [{ startUs: 0, count: 9, min: 1, max: 5, mean: 3 }, { startUs: 1e6, count: 9, min: 1, max: 5, mean: 3 }];
  const { parts } = await started(async (range) => {
    asked.push(range);
    if (asked.length > 1) {
      throw new SourceError(429);
    }

    return answer(range, { mode: "buckets", points: [], buckets, bucketUs: 1e6 });
  });
  drag(parts.plot, 600, 100);
  await settled();
  assert.deepEqual(asked[1], { fromUs: 200000000, beforeUs: 1200000000 });
  assert.match(parts.status.textContent, /Too many requests.*still shows/);
  assert.equal(parts.chart.hidden, false);
});

test("a first load that fails says why and hides the empty chart", async () => {
  const { root, parts } = await started(async () => { throw new SourceError(403); });
  assert.equal(root.hidden, false);
  assert.equal(parts.chart.hidden, true);
  assert.match(parts.status.textContent, /cannot open your data/);
});

test("axis drags scale, a double click on the value axis fits again", async () => {
  const { parts, explorer } = await started(async (range) => answer(range));
  const fitted = explorer.value();
  drag(parts.yAxis, 150, 50);
  assert.ok(explorer.value()[1] - explorer.value()[0] < fitted[1] - fitted[0]);
  assert.match(parts.notes.children.map((line) => line.textContent).join(), /outside the value scale/);
  parts.yAxis.fire("dblclick");
  assert.deepEqual(explorer.value(), fitted);
  drag(parts.xAxis, 500, 700);
  assert.ok(explorer.time()[1] - explorer.time()[0] < 2000e6);
});

test("keys read samples and select between two of them, and reset returns", async () => {
  const { parts, explorer } = await started(async (range) => answer(range));
  const key = (name) => parts.plot.fire("keydown", { key: name });
  key("ArrowRight");
  assert.match(parts.readout.textContent, /^1000 count/);
  key("ArrowLeft");
  assert.match(parts.readout.textContent, /^500 count/);
  key("Enter");
  key("ArrowRight");
  key("Enter");
  assert.deepEqual(explorer.time(), [500e6, 1000e6 + 1]);
  key("0");
  await settled();
  assert.deepEqual(explorer.time(), [0, 2000e6]);
});

test("an empty range and a hover over it do not fail", async () => {
  const { parts, buttons } = await started(async (range) => answer(range, { points: [], rows: 0 }));
  parts.plot.fire("pointermove", { clientX: 10 });
  buttons[0].fire("click");
  await settled();
  assert.equal(parts.readout.textContent, "No samples start in this range.");
  assert.equal(drawn(parts.plot, "chart-empty"), 1);
});
