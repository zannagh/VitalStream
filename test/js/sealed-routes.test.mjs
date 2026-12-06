// The browser's port of the server's workout routes, checked against the shared fixture the C# pages are checked by.
import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import fs from "node:fs";
import { test } from "node:test";
import { readRoutes } from "../../src/VitalStream.Web/wwwroot/js/sealed/context.day.js";
import { pointOf } from "../../src/VitalStream.Web/wwwroot/js/sealed/context.js";
import { buildDay, hiddenCounts, labelOf, MAX_SERIES, pathOf, seriesOf } from "../../src/VitalStream.Web/wwwroot/js/sealed/routes.js";
import { workoutRows } from "../../src/VitalStream.Web/wwwroot/js/sealed/workouts.js";

const vector = JSON.parse(fs.readFileSync(new URL("../vectors/context-routes.json", import.meta.url), "utf8"));
const numbers = (list) => list.map((r) => ({ ...r, startUs: Number(r.startUs), endUs: Number(r.endUs ?? r.startUs) }));

test("the shared fixture: series, routes, labels, paths, hidden points and rows as the server's pages", () => {
  const [fromUs, beforeUs] = [Number(vector.fromUs), Number(vector.beforeUs)];
  for (const entry of vector.cases) {
    const listed = numbers(entry.listed);
    const { series, more } = seriesOf(listed, fromUs);
    const day = buildDay({ series, samplesOf: (s) => listed.filter((r) => r.startUs === s.startUs), workouts: numbers(entry.workouts), fromUs, beforeUs, incomplete: more });
    const events = numbers(entry.events);
    const points = events.map((e) => pointOf(e.payload, e.startUs)).filter(Boolean);
    assert.equal(day.incomplete, entry.incomplete, entry.name);
    assert.deepEqual(day.routes.map((r) => {
      const path = pathOf(r);
      return [String(r.startUs), String(r.endUs), r.points.length, String(r.firstUs), String(r.lastUs), r.activity, labelOf(r, entry.zone),
        path.length <= 200 ? path : createHash("sha256").update(path).digest("hex")];
    }), entry.routes.map((r) => [r.startUs, r.endUs, r.points, r.firstUs, r.lastUs, r.activity, r.label, r.path ?? r.pathSha256]), entry.name);
    assert.deepEqual(hiddenCounts(day, points), entry.hidden, entry.name);
    assert.deepEqual(workoutRows(events, day, points, entry.zone).map(({ time, title, detail, style, isPlace }) => ({ time, title, detail, style, isPlace })),
      entry.rows, entry.name);
  }
});

test("a cut listing: each series is read whole, the routes are marked incomplete; more than eight series are left out", async () => {
  const series = "00000000-0000-4000-8000-000000000001";
  const record = (startUs, endUs, payload, uuid) => ({ status: "opened", payload: new TextEncoder().encode(payload), record: { type: "x", startUs, endUs, uuid } });
  const summary = record(10, 20, '{"kind":"series","series":{"chunks":1}}', series);
  const chunk = record(10, 20, `{"kind":"seriesChunk","chunk":{"series":"${series}","index":0,"points":[[0,1,2]]}}`, "00000000-0000-4000-8000-000000000002");
  const asked = [];
  const reader = {
    async readAll(type, fromUs, toUs, max) {
      asked.push([type, fromUs, toUs, max]);
      return toUs === 11 ? { records: [summary, chunk], more: false } : { records: [summary], more: true };
    },
  };
  const day = await readRoutes(reader, { fromUs: 0, beforeUs: 100 }, ["HKWorkoutRouteTypeIdentifier"]);
  assert.deepEqual(asked.map(([, from, to, max]) => [from, to, max]), [[-86_400_000_000, 100, 5000], [10, 11, 65]]);
  assert.deepEqual([day.routes.length, day.routes[0].points.length, day.incomplete], [1, 1, true]);
  assert.equal(seriesOf(Array.from({ length: MAX_SERIES + 1 }, (_, i) => ({ startUs: i, endUs: 50 })), 0).more, true);
  assert.equal((await readRoutes(reader, { fromUs: 0, beforeUs: 100 }, [])).routes.length, 0);
});

test("the listing is kept newest first, as the server lists it: past 600 records the oldest is left out", async () => {
  const chunk = (n, startUs) => ({ status: "opened", record: { type: "x", startUs, endUs: startUs + 5, uuid: `00000000-0000-4000-8000-${String(n).padStart(12, "0")}` },
    payload: new TextEncoder().encode(`{"kind":"seriesChunk","chunk":{"series":"00000000-0000-4000-8000-${String(n).padStart(12, "0")}","index":0,"points":[[0,1,2]]}}`) });
  // 601 one-record series, oldest first as the sealed pages give them: the newest 600 are kept, so the oldest (at 0) is
  // left out, and of those the oldest eight series are read, as the server does.
  const records = Array.from({ length: 601 }, (_, i) => chunk(i + 1, i * 10));
  const reader = { readAll: async (_, fromUs, toUs) => ({ records: toUs - fromUs === 1 ? records.filter((r) => r.record.startUs === fromUs) : records, more: false }) };
  const day = await readRoutes(reader, { fromUs: 0, beforeUs: 10_000 }, ["HKWorkoutRouteTypeIdentifier"]);
  assert.deepEqual(day.routes.map((r) => r.startUs), [10, 20, 30, 40, 50, 60, 70, 80]);
  assert.equal(day.incomplete, true);
});
