// The pure parts of the data page's chart. Run with: node --test "test/js/*.test.mjs". All numbers are made up.
import assert from "node:assert/strict";
import { test } from "node:test";
import { emptyText, describe, notes } from "../../src/VitalStream.Web/wwwroot/js/chart/notes.js";
import { clipped, holds, nearest, runs, timeDomain, toSeries, unloaded, valueDomain } from "../../src/VitalStream.Web/wwwroot/js/chart/series.js";

const SLEEP = "HKCategoryTypeIdentifierSleepAnalysis";
const none = { unreadable: 0, tooLarge: 0, noNumber: 0, otherUnit: 0 };

const answer = (starts, more = {}) => ({
  mode: "raw", fromUs: null, beforeUs: null, unit: "count", category: false, rows: starts.length,
  points: starts.map((startUs, i) => ({ startUs, endUs: startUs + 10, value: i })),
  buckets: [], bucketUs: 0, omitted: none, limit: null, coveredFromUs: null, ...more,
});

test("a gap far longer than the usual step starts a new run", () => {
  const series = toSeries(answer([0, 100, 200, 300, 5000, 5100]));
  assert.deepEqual(runs(series).map((run) => run.length), [4, 2]);
});

test("missing buckets break the line, neighbours do not", () => {
  const buckets = [0, 10, 20, 60].map((startUs) => ({ startUs, count: 2, min: 1, max: 3, mean: 2 }));
  const series = toSeries(answer([], { mode: "buckets", buckets, bucketUs: 10 }));
  assert.deepEqual(runs(series).map((run) => run.length), [3, 1]);
  assert.deepEqual(timeDomain(series)[1] > 70, true);
});

test("one point and no points still make a usable view", () => {
  const one = toSeries(answer([7e9]));
  const time = timeDomain(one);
  assert.ok(time[0] < 7e9 && time[1] > 7e9);
  assert.deepEqual(valueDomain(one, time), [-1, 1]);
  const empty = toSeries(answer([]));
  const open = timeDomain(empty);
  assert.ok(open[1] > open[0]);
  assert.deepEqual(valueDomain(empty, open), [0, 1]);
  assert.equal(emptyText(empty), "No samples start in this range.");
  assert.equal(emptyText(toSeries(answer([], { rows: 3 }))), "No numbers to chart in this range.");
  assert.deepEqual(timeDomain(toSeries(answer([], { fromUs: 100, beforeUs: 200 }))), [100, 200]);
});

test("the value scale fits what the time range shows", () => {
  const series = toSeries(answer([0, 100, 200, 300]));
  const [low, high] = valueDomain(series, [50, 250]);
  assert.ok(low < 1 && low > 0.9 && high > 2 && high < 2.1);
  assert.equal(clipped(series, [0, 300], [0, 2]), 1);
});

test("values at the edges of what a number holds stay finite", () => {
  const series = toSeries(answer([0, 1], { points: [{ startUs: 0, endUs: 0, value: -1.7e308 }, { startUs: 1, endUs: 1, value: 1.7e308 }] }));
  assert.ok(valueDomain(series, [0, 1]).every(Number.isFinite));
});

test("the nearest item is found from either side", () => {
  const series = toSeries(answer([0, 100, 1000]));
  assert.deepEqual([-5, 40, 60, 600, 9999].map((t) => nearest(series, t)), [0, 0, 1, 2, 2]);
  assert.equal(nearest(toSeries(answer([])), 1), -1);
});

test("pointing anywhere along a category's bar finds that sample", () => {
  const points = [{ startUs: 0, endUs: 1000, value: 3 }, { startUs: 1000, endUs: 1010, value: 4 }];
  const sleep = toSeries(answer([], { category: true, points }));
  assert.equal(nearest(sleep, 900), 0);
});

test("only a complete series of single samples saves a new read", () => {
  const inside = { fromUs: 10, beforeUs: 20 };
  assert.equal(holds(toSeries(answer([12], { fromUs: 0, beforeUs: 100 })), inside), true);
  assert.equal(holds(toSeries(answer([12])), inside), true);
  assert.equal(holds(toSeries(answer([12], { fromUs: 15 })), inside), false);
  assert.equal(holds(toSeries(answer([12], { limit: "rows", coveredFromUs: 12 })), inside), false);
  assert.equal(holds(toSeries(answer([], { mode: "buckets", bucketUs: 1 })), inside), false);
});

test("what was not loaded is shaded: outside the range and before a limit's cut", () => {
  const series = toSeries(answer([60], { fromUs: 0, beforeUs: 100, limit: "rows", coveredFromUs: 60 }));
  assert.deepEqual(unloaded(series, [-10, 120]), [[-10, 60], [100, 120]]);
  assert.deepEqual(unloaded(toSeries(answer([1])), [-10, 120]), []);
});

test("a limit and everything left out are said in words", () => {
  const series = toSeries(answer([0], {
    rows: 9, limit: "rows", coveredFromUs: 0, omitted: { unreadable: 1, tooLarge: 0, noNumber: 2, otherUnit: 3 },
  }));
  const [limit, left, outside] = notes(series, 1);
  assert.match(limit, /^Incomplete: only samples from 1970-01-01 00:00:00 UTC on were read/);
  assert.equal(left, "Not drawn, of 9 samples read: 1 could not be read, 2 carry no number, 3 are in another unit.");
  assert.match(outside, /outside the value scale/);
  assert.deepEqual(notes(toSeries(answer([0]))), []);
  assert.match(notes(toSeries(answer([], { limit: "time" })))[0], /No sample of this range was read, because reading took too long/);
});

test("a long range says where the phone's hourly summaries end and that late data is not in them", () => {
  const [summaries] = notes(toSeries(answer([0], { fromUs: 0, beforeUs: 100 * 86_400_000_000, summaryBeforeUs: 86_400_000_000 })));
  assert.match(summaries, /^Before 1970-01-02 00:00:00 UTC the chart is drawn from your phone's hourly summaries\. A day is summed up once it is two days old/);
  assert.deepEqual(notes(toSeries(answer([0], { fromUs: 5, summaryBeforeUs: 5 }))), []);
  const omitted = { unreadable: 0, tooLarge: 0, noNumber: 0, otherUnit: 0, summaryUnit: 40, duplicate: 3 };
  assert.equal(notes(toSeries(answer([0], { rows: 50, omitted })))[0],
    "Not drawn, of 50 samples read: 40 were summed up by your phone in another unit than the newest samples, as the unit "
    + "changed in this range, 3 were in a second summary of the same day and are drawn once.");
});

test("items read as value, unit and time; sleep codes by name", () => {
  const point = toSeries(answer([0]));
  assert.equal(describe(point, "HKQuantityTypeIdentifierStepCount", point.items[0]), "0 count; 1970-01-01 00:00:00 UTC");
  const sleep = toSeries(answer([], { unit: "", category: true, points: [{ startUs: 0, endUs: 60e6, value: 4 }] }));
  assert.equal(describe(sleep, SLEEP, sleep.items[0]), "Deep (code 4); 1970-01-01 00:00:00 to 1970-01-01 00:01:00 UTC");
  const summed = toSeries(answer([], { mode: "buckets", bucketUs: 60e6, buckets: [{ startUs: 0, count: 2, min: 1, max: 3, mean: 2 }] }));
  assert.match(describe(summed, "x", summed.items[0]), /^mean 2 count, min 1, max 3; 2 samples from /);
  assert.match(notes(summed)[0], /^Summed up in steps of 1 min/);
});
