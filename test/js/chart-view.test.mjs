// Scales, ticks, keys, loading and the server source of the chart. All numbers are made up.
import assert from "node:assert/strict";
import { test } from "node:test";
import { keyAction } from "../../src/VitalStream.Web/wwwroot/js/chart/keys.js";
import { createLoader } from "../../src/VitalStream.Web/wwwroot/js/chart/loader.js";
import { bounded, boundedTime, dragFactor, fromPixel, selection, shift, toPixel, zoomAround } from "../../src/VitalStream.Web/wwwroot/js/chart/scale.js";
import { errorText, rangeOf, serverSource } from "../../src/VitalStream.Web/wwwroot/js/chart/source.js";
import { spanText, timeText, timeTicks, valueText, valueTicks } from "../../src/VitalStream.Web/wwwroot/js/chart/ticks.js";

test("pixels and values invert each other, and zooming keeps the anchor", () => {
  assert.equal(toPixel([10, 20], 100, 15), 50);
  assert.equal(fromPixel([10, 20], 100, 50), 15);
  assert.deepEqual(zoomAround([0, 100], 25, 0.5), [12.5, 62.5]);
  assert.deepEqual(shift([0, 100], -0.5), [-50, 50]);
  assert.equal(dragFactor(0), 1);
  assert.ok(dragFactor(100) < 1 && dragFactor(-100) > 1);
});

test("domains stay finite and not too narrow", () => {
  assert.deepEqual(boundedTime([5000, 5000]), [4500, 5500]);
  assert.equal(bounded([0, Infinity], 1, 10), null);
  assert.equal(bounded([2, 1], 1, 10), null);
  assert.deepEqual(bounded([0, 100], 1, 10), [45, 55]);
});

test("a selection works in either direction and stays inside the plot", () => {
  assert.deepEqual(selection([0, 1e6], 100, 75, 25), [250000, 750000]);
  assert.deepEqual(selection([0, 1e6], 100, -40, 500), [0, 1e6]);
});

test("value ticks are round", () => {
  assert.deepEqual(valueTicks([0, 10], 5), [0, 2, 4, 6, 8, 10]);
  assert.deepEqual(valueTicks([3, 3], 5), []);
});

test("time ticks fall on round UTC times at every scale", () => {
  const at = (text) => Date.parse(text) * 1000;
  const hours = timeTicks([at("2026-03-01T22:10:00Z"), at("2026-03-02T02:10:00Z")], 4);
  assert.deepEqual(hours.map((t) => t.label), ["23:00", "2 Mar", "01:00", "02:00"]);
  const months = timeTicks([at("2025-11-15T00:00:00Z"), at("2026-04-15T00:00:00Z")], 6);
  assert.deepEqual(months.map((t) => t.label), ["Dec 2025", "Jan 2026", "Feb 2026", "Mar 2026", "Apr 2026"]);
  assert.deepEqual(timeTicks([0, 3000], 3).map((t) => t.label), ["1 Jan", "00:00:00.001", "00:00:00.002", "00:00:00.003"]);
  assert.ok(timeTicks([-(2 ** 53), 2 ** 53], 5).length <= 100);
});

test("times, values and spans read plainly", () => {
  assert.equal(timeText(Date.parse("2026-01-31T08:05:09.5Z") * 1000), "2026-01-31 08:05:09");
  assert.equal(valueText(1.23456789), "1.234568");
  assert.equal(valueText(1e20), "1.000e+20");
  assert.equal(spanText(90e6), "1.5 min");
});

test("keys act on the chart, and shortcuts of the browser are left alone", () => {
  const calls = [];
  const chart = {
    time: () => [0, 100000], showTime: (domain) => calls.push(domain), step: (by) => calls.push(by),
  };
  keyAction({ key: "ArrowRight" })(chart);
  keyAction({ key: "ArrowRight", shiftKey: true })(chart);
  keyAction({ key: "+" })(chart);
  assert.deepEqual(calls, [1, [50000, 150000], [25000, 75000]]);
  assert.equal(keyAction({ key: "+", ctrlKey: true }), null);
  assert.equal(keyAction({ key: "Tab" }), null);
});

test("a newer wish cancels the older, and only the newest is answered", async () => {
  const waiting = [];
  const answers = [];
  const load = (range, signal) => new Promise((resolve) => waiting.push({ range, signal, resolve }));
  const timers = { setTimeout: (run) => run(), clearTimeout: () => {} };
  const loader = createLoader(load, { done: (answer) => answers.push(answer), failed: assert.fail }, timers);
  loader.request("first");
  loader.request("second");
  waiting[1].resolve("two");
  waiting[0].resolve("one");
  await new Promise((resolve) => setImmediate(resolve));
  assert.equal(waiting[0].signal.aborted, true);
  assert.deepEqual(answers, ["two"]);
});

test("type and range go in the body of a POST with the page's token", async () => {
  let sent;
  const fetch = async (url, request) => {
    sent = { url, request };
    return { ok: true, json: async () => ({ mode: "raw" }) };
  };
  const source = serverSource({ url: "/account/data/series", type: "made-up", token: "t", fetch });
  await source(rangeOf([10.4, 20.2]));
  assert.equal(sent.url, "/account/data/series");
  assert.equal(sent.request.method, "POST");
  assert.equal(sent.request.headers["X-CSRF-TOKEN"], "t");
  assert.deepEqual(JSON.parse(sent.request.body), { type: "made-up", fromUs: 10, beforeUs: 21 });
});

test("a refusal carries its status, and each has words", async () => {
  const source = serverSource({ url: "/x", type: "t", token: "t", fetch: async () => ({ ok: false, status: 403 }) });
  await assert.rejects(source({ fromUs: null, beforeUs: null }), (error) => error.status === 403);
  assert.match(errorText(403), /cannot open your data/);
  assert.match(errorText(undefined), /did not work/);
});
