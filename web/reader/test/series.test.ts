import assert from "node:assert/strict";
import { test } from "node:test";
import type { OpenedRecord } from "../../../clients/typescript/src/records/types.js";
import { BUCKETS, bucketsOf, bucketWidth, buildSeries, MAX_RAW_POINTS } from "../src/series.js";

const QUERY = { type: "HKQuantityTypeIdentifierHeartRate", fromUs: 1000, beforeUs: 10_000_000 };
const rec = (startUs: number, payload: string | null, status: OpenedRecord["status"] = "opened"): OpenedRecord => ({
  status,
  payload: payload === null ? null : new TextEncoder().encode(payload),
  record: { startUs, endUs: startUs + 10 } as OpenedRecord["record"],
});

test("series: points oldest first, the newest unit wins, everything else counted", () => {
  const answer = buildSeries([
    rec(3000, '{"value":70,"unit":"count/min"}'),
    rec(2000, '{"value":1,"unit":"Hz"}'),
    rec(5000, '{"value":72,"unit":"count/min"}'),
    rec(500, '{"value":60,"unit":"count/min"}'),
    rec(4000, '{"note":"no number"}'),
    rec(4500, null, "refused"),
    rec(4600, null, "unavailable"),
    rec(4700, null, "deleted"),
  ], QUERY);
  assert.equal(answer.mode, "raw");
  assert.equal(answer.unit, "count/min");
  assert.deepEqual(answer.points.map((p) => p.value), [60, 70, 72]);
  assert.deepEqual(answer.omitted, { unreadable: 1, tooLarge: 1, noNumber: 1, otherUnit: 1 });
  assert.deepEqual([answer.rows, answer.startedBefore, answer.category], [7, 1, false]);
  assert.equal(buildSeries([], { ...QUERY, type: "HKCategoryTypeIdentifierSleepAnalysis" }).category, true);
});

test("series: above 3,000 points, at most 600 buckets of min, max and mean", () => {
  const records = Array.from({ length: MAX_RAW_POINTS + 1 }, (_, i) => rec(1000 + i * 1000, `{"value":${i % 10}}`));
  const answer = buildSeries(records, QUERY);
  assert.equal(answer.mode, "buckets");
  assert.ok(answer.buckets.length <= BUCKETS);
  assert.equal(answer.buckets.reduce((sum, b) => sum + b.count, 0), MAX_RAW_POINTS + 1);
  assert.deepEqual(answer.points, []);
  assert.deepEqual([answer.buckets[0]?.min, answer.buckets[0]?.max], [0, 5]);
});

test("bucketing: the width spreads the span, earlier starts count at the floor, the mean stays finite", () => {
  const points = [{ startUs: -50, endUs: 0, value: 1 }, { startUs: 0, endUs: 0, value: 3 }, { startUs: 599, endUs: 0, value: 5 }];
  assert.equal(bucketWidth(points, 0), 1);
  assert.deepEqual(bucketsOf(points, 1, 0).map((b) => [b.startUs, b.count, b.mean]), [[0, 2, 2], [599, 1, 5]]);
  const huge = [{ startUs: 0, endUs: 0, value: Number.MAX_VALUE }, { startUs: 0, endUs: 0, value: Number.MAX_VALUE }];
  assert.equal(bucketsOf(huge, 10, 0)[0]?.mean, Number.MAX_VALUE);
});
