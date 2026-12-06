// The location page's texts in the browser against the shared fixtures, whose reference is the server's pages.
import assert from "node:assert/strict";
import fs from "node:fs";
import { test } from "node:test";
import { eventLine, eventText, timelineRows } from "../../src/VitalStream.Web/wwwroot/js/sealed/context.js";
import { dayRange, zoneText } from "../../src/VitalStream.Web/wwwroot/js/sealed/zones.js";

const load = (path) => JSON.parse(fs.readFileSync(new URL(`../vectors/${path}`, import.meta.url), "utf8"));
const lines = load("context-lines.json");

test("times and day ranges in every zone are the published ones", () => {
  for (const entry of lines.times) assert.equal(zoneText(Number(entry.us), entry.zone), entry.text, `${entry.zone} ${entry.us}`);
  for (const entry of lines.days) {
    const range = dayRange(entry.day, entry.zone);
    const before = range.beforeUs === null ? "9223372036854775807" : String(range.beforeUs);
    assert.deepEqual([String(range.fromUs), before], [entry.fromUs, entry.beforeUs], `${entry.zone} ${entry.day}`);
  }
  assert.equal(dayRange("2026-02-30", "UTC"), null);
  assert.equal(dayRange("26-02-01", "UTC"), null);
});

test("every timeline has the published rows", () => {
  for (const entry of lines.timelines) {
    const events = entry.events.map((e) => ({ payload: e.payload, startUs: Number(e.startUs) }));
    const rows = timelineRows(events, entry.zone).map(({ time, title, detail, style, isPlace }) => ({ time, title, detail, style, isPlace }));
    assert.deepEqual(rows, entry.rows.map(({ detailUnits, ...row }) => row), `${entry.zone} ${entry.name}`);
  }
});

test("the phone's location payloads (vs1/context-location.json) give the titles and texts the server shows", () => {
  for (const entry of load("vs1/context-location.json").cases) {
    assert.equal(eventText(entry.payload), entry.text, entry.name);
    assert.equal(eventLine({ payload: entry.payload, startUs: 0 }, "UTC").title, entry.title, entry.name);
  }
});
