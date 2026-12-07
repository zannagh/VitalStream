import assert from "node:assert/strict";
import fs from "node:fs";
import { test } from "node:test";
import { toBase64 } from "../../../clients/typescript/src/crypto/bytes.js";
import { BrowserReader, MAX_SUMMARY_RECORDS, type WorkerLike } from "../src/browserReader.js";
import type { FromWorker, ToWorker } from "../src/protocol.js";
import { MemoryReaderStore } from "../src/readerStore.js";
import { buildSummarySeries, DAY_US, HOUR_US, mergeParts, readSummary, summaryType, summaryWidth } from "../src/summary.js";
import { WorkerHost } from "../src/workerHost.js";
import { account, NOW, page, subtle, USER } from "./fixtures.js";

const vector = JSON.parse(fs.readFileSync(new URL("../../../test/vectors/vs1/hourly-summary.json", import.meta.url), "utf8")) as {
  written: { name: string; recordType: string; startUs: string; endUs: string; type: string; unit: string; hours: [string, number, number, number, number][]; payload: string }[];
  refused: { name: string; recordType: string; startUs: string; endUs: string; payload: string }[];
};

test("the shared fixture: what the phone writes is read as written; what it must not write is refused as a whole", () => {
  for (const entry of vector.written) {
    const read = readSummary(entry.payload, entry.recordType, Number(entry.startUs), Number(entry.endUs));
    assert.deepEqual(read, {
      type: entry.type, unit: entry.unit,
      hours: entry.hours.map(([at, count, min, max, mean]) => ({ startUs: Number(at), count, min, max, mean })),
    }, entry.name);
  }
  for (const entry of vector.refused) assert.equal(readSummary(entry.payload, entry.recordType, Number(entry.startUs), Number(entry.endUs)), null, entry.name);
});

test("summary types: one per group, for quantity types only", () => {
  assert.equal(summaryType("HKQuantityTypeIdentifierHeartRate"), "VitalStreamSummaryVitals");
  assert.equal(summaryType("HKQuantityTypeIdentifierStepCount"), "VitalStreamSummaryActivity");
  assert.equal(summaryType("HKCategoryTypeIdentifierSleepAnalysis"), null);
  assert.equal(summaryType("HKQuantityTypeIdentifierSomethingNew"), null);
});

test("merging: whole-hour widths, at most 600 buckets, the mean weighed by count", () => {
  assert.equal(summaryWidth(0, 365 * DAY_US), 15 * HOUR_US);
  assert.equal(summaryWidth(0, 40 * DAY_US), 2 * HOUR_US);
  const buckets = mergeParts([
    { startUs: 0, count: 3, min: 10, max: 30, mean: 20 },
    { startUs: HOUR_US, count: 1, min: 40, max: 40, mean: 40 },
    { startUs: 2 * HOUR_US, count: 1, min: 5, max: 5, mean: 5 },
  ], 2 * HOUR_US, 0);
  assert.deepEqual(buckets, [{ startUs: 0, count: 4, min: 10, max: 40, mean: 25 }, { startUs: 2 * HOUR_US, count: 1, min: 5, max: 5, mean: 5 }]);
});

test("a long range: summaries before the cut, samples from it on, one unit, others counted", () => {
  const query = { type: "HKQuantityTypeIdentifierHeartRate", fromUs: 0, beforeUs: 60 * DAY_US };
  const cut = 29 * DAY_US;
  const answer = buildSummarySeries([
    { kind: "summary", startUs: 0, uuid: "b", unit: "count/min", hours: [{ startUs: 0, count: 2, min: 50, max: 70, mean: 60 }, { startUs: cut, count: 9, min: 1, max: 1, mean: 1 }] },
    // A second summary of the same day, with a higher uuid: counted, not drawn.
    { kind: "summary", startUs: 0, uuid: "c", unit: "count/min", hours: [{ startUs: 0, count: 5, min: 1, max: 1, mean: 1 }] },
    { kind: "summary", startUs: DAY_US, uuid: "a", unit: "bpm", hours: [{ startUs: DAY_US, count: 4, min: 1, max: 1, mean: 1 }] },
    { kind: "point", startUs: cut + HOUR_US, endUs: cut + HOUR_US, uuid: "a", number: 80, unit: "count/min" },
    { kind: "unreadable", startUs: cut, endUs: cut, uuid: "b", number: 0, unit: "" },
  ], query, cut);
  assert.equal(answer.mode, "buckets");
  assert.equal(answer.summaryBeforeUs, cut);
  assert.equal(answer.unit, "count/min");
  assert.deepEqual(answer.buckets.map((b) => [b.startUs, b.count, b.mean]), [[0, 2, 60], [cut, 1, 80]]);
  assert.deepEqual(answer.omitted, { unreadable: 1, tooLarge: 0, noNumber: 0, otherUnit: 0, duplicate: 5, summaryUnit: 4 });
  assert.equal(answer.rows, 2 + 4 + 2);
});

function worker(store: MemoryReaderStore): WorkerLike {
  const fake: WorkerLike = { onmessage: null, terminate: () => undefined, postMessage: (message: ToWorker) => void host.handle(message) };
  const host = new WorkerHost({
    subtle, store, now: () => NOW, post: (m: FromWorker) => fake.onmessage?.({ data: m }),
    setTimer: () => 0, clearTimer: () => undefined, close: () => undefined,
  });
  return fake;
}

const summaryText = (type: string, hours: number[][]) => JSON.stringify({ hourlySummary: { hours, type, unit: "count" }, kind: "hourlySummary" });

test("a 60-day step chart: the newest 31 days as samples from a whole hour, the days before from the activity summaries", async () => {
  const a = await account();
  const store = new MemoryReaderStore();
  await store.save(a.stored);
  const STEPS = "HKQuantityTypeIdentifierStepCount";
  const cut = 29 * DAY_US;
  const asked: string[] = [];
  const fetch = (async (target: string) => {
    if (target.startsWith("/account/sealed/grant")) return Response.json({ grant: toBase64(a.grant), manifest: toBase64(a.manifest) });
    const q = new URLSearchParams(target.split("?")[1]);
    asked.push(`${q.get("type")} ${Number(q.get("fromUs")) / DAY_US} ${Number(q.get("toUs")) / DAY_US}`);
    const body = q.get("type") === STEPS
      ? page(a, "activity", ['{"value":80,"unit":"count"}'], undefined, undefined, { startUs: cut + HOUR_US, endUs: cut + HOUR_US })
      : page(a, "activity", [summaryText(STEPS, [[2 * DAY_US + HOUR_US, 3, 10, 30, 20]]), summaryText("HKQuantityTypeIdentifierFlightsClimbed", [[2 * DAY_US, 1, 5, 5, 5]])],
        undefined, undefined, { type: "VitalStreamSummaryActivity", startUs: 2 * DAY_US, endUs: 3 * DAY_US });
    return Response.json({ ...body, nextCursor: null });
  }) as typeof globalThis.fetch;
  const reader = await BrowserReader.start({ subtle, store, origin: "https://vs.example", now: () => NOW, makeWorker: () => worker(store), fetch }, USER);
  const answer = await reader!.series({ type: STEPS, fromUs: 0, beforeUs: 60 * DAY_US });

  assert.deepEqual(asked, [`${STEPS} 29 60`, "VitalStreamSummaryActivity 0 29"]);
  assert.equal(answer.summaryBeforeUs, cut);
  assert.deepEqual(answer.buckets.map((b) => [b.startUs / HOUR_US, b.count, b.mean]), [[48, 3, 20], [29 * 24, 1, 80]]);
  assert.equal(answer.bucketUs, 3 * HOUR_US);

  await assert.rejects(reader!.series({ type: "HKCategoryTypeIdentifierSleepAnalysis", fromUs: 0, beforeUs: 60 * DAY_US }), RangeError);
});

test("a long chart reads at most 20,000 summary records: past that it asks for a shorter range", async () => {
  const a = await account();
  const store = new MemoryReaderStore();
  await store.save(a.stored);
  const fetch = (async (target: string) => {
    if (target.startsWith("/account/sealed/grant")) return Response.json({ grant: toBase64(a.grant), manifest: toBase64(a.manifest) });
    const summaries = target.includes("type=VitalStreamSummary");
    const records = summaries ? Array.from({ length: MAX_SUMMARY_RECORDS + 1 }, () => ({ change: "deleted", uuid: "x", seq: 1 })) : [];
    return Response.json({ keys: page(a, "activity", []).keys, records, nextCursor: null });
  }) as typeof globalThis.fetch;
  const reader = await BrowserReader.start({ subtle, store, origin: "https://vs.example", now: () => NOW, makeWorker: () => worker(store), fetch }, USER);
  await assert.rejects(reader!.series({ type: "HKQuantityTypeIdentifierStepCount", fromUs: 0, beforeUs: 60 * DAY_US }), (e: Error) => e.name === "SeriesTooLargeError");
});
