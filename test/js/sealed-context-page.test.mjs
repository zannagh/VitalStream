// The location page of an account whose phone holds the keys, with a made-up reader instead of the bundle.
import assert from "node:assert/strict";
import { test } from "node:test";
import { CONTEXT_MESSAGES, firstDay, start, stepDay } from "../../src/VitalStream.Web/wwwroot/js/sealed/context.page.js";
import { MESSAGES } from "../../src/VitalStream.Web/wwwroot/js/sealed/data.js";
import { FakeElement, installDom } from "./fake-dom.mjs";

installDom();
const DAY_US = Date.parse("2026-10-24T10:00:00Z") * 1000;
const bytes = (text) => new TextEncoder().encode(text);
const opened = (type, payload, startUs = DAY_US) => ({ status: "opened", payload: bytes(payload), record: { type, startUs, endUs: startUs } });

function frame() {
  const parts = { fallback: new FakeElement("p"), body: new FakeElement("div"), points: new FakeElement("ol") };
  const root = new FakeElement("section");
  root.querySelector = (selector) => parts[selector.match(/data-part="(\w+)"/)?.[1]] ?? null;
  return { root, parts };
}

function ui() {
  const names = ["status", "form", "day", "zone", "note", "slot", "events", "summary", "rows"];
  const parts = Object.fromEntries(names.map((n) => [n, new FakeElement(n)]));
  const made = [];
  parts.template = { content: { firstElementChild: { cloneNode: () => { const f = frame(); made.push(f); return f.root; } } } };
  parts.steps = [Object.assign(new FakeElement("button"), { dataset: { step: "-1" } })];
  return { root: Object.assign(new FakeElement("section"), { dataset: { userId: "u1" } }), ...parts, made };
}

function reader(records, types = [{ type: "VitalStreamContextLocation", latestStartUs: DAY_US }, { type: "VitalStreamContextWifi", latestStartUs: DAY_US + 1 }]) {
  return {
    closed: 0, asked: [],
    json: async () => ({ types }),
    async readAll(type, fromUs, toUs) { this.asked.push([type, fromUs, toUs]); return { records: records.filter((r) => r.record.type === type), more: false }; },
    close() { this.closed++; },
  };
}

const location = JSON.stringify({ kind: "location", location: { latitude: 48.2, longitude: 16.37, accuracyMeters: 10, source: "visitArrival", timeMicros: DAY_US } });
const wifi = JSON.stringify({ kind: "device", device: { event: "wifiConnected", network: "<b>Home</b>", networkIsName: true, timeMicros: DAY_US + 60e6 } });

test("days: the newest position's day in the zone, a step either way", () => {
  assert.equal(firstDay([{ type: "VitalStreamContextWifi", latestStartUs: DAY_US + 86_400e6 }, { type: "VitalStreamContextLocation", latestStartUs: DAY_US }], "Europe/Vienna"), "2026-10-24");
  assert.equal(firstDay([{ type: "VitalStreamContextWifi", latestStartUs: DAY_US }], "UTC"), "2026-10-24");
  assert.equal(firstDay([], "UTC"), null);
  assert.deepEqual([stepDay("2026-10-25", 1), stepDay("2026-03-01", -1)], ["2026-10-26", "2026-02-28"]);
});

test("a day's timeline and its points on the map, as text; only the types the server listed are read", async () => {
  const parts = ui();
  const r = reader([opened("VitalStreamContextLocation", location), opened("VitalStreamContextWifi", wifi)]);
  await start(parts, { start: async () => r }, document, "Europe/Vienna");

  assert.deepEqual(r.asked.map(([type]) => type), ["VitalStreamContextLocation", "VitalStreamContextWifi"]);
  assert.equal(r.asked[0][1], Date.parse("2026-10-23T22:00:00Z") * 1000);
  assert.equal(parts.day.value, "2026-10-24");
  assert.equal(parts.rows.children.length, 2);
  const [arrived, connected] = parts.rows.children.map((li) => li.children[1].children);
  assert.deepEqual([arrived[0].textContent, connected[0].textContent, connected[1].textContent], ["Arrived", "Wi-Fi connected", "network <b>Home</b>"]);
  assert.equal(parts.summary.textContent, "What happened 2 events, times in Europe/Vienna");
  const point = parts.made[0].parts.points.children[0];
  assert.deepEqual([...point.attributes.entries()], [["data-latitude", "48.2"], ["data-longitude", "16.37"], ["data-accuracy", "10"],
    ["data-kind", "visitArrival"], ["data-time", "2026-10-24 12:00:00 Europe/Vienna"]]);
  assert.equal(parts.status.hidden, true);
});

test("context data off, nothing recorded, and the clears", async () => {
  const off = ui();
  await start(off, { start: async () => ({ ...reader([]), readAll: async () => { throw Object.assign(new Error(), { status: 423 }); } }) }, document, "UTC");
  assert.equal(off.status.textContent, CONTEXT_MESSAGES.off);

  const empty = ui();
  await start(empty, { start: async () => reader([], []) }, document, "UTC");
  assert.equal(empty.status.textContent, CONTEXT_MESSAGES.nothingYet);

  const parts = ui();
  const r = reader([opened("VitalStreamContextLocation", location)]);
  const page = await start(parts, { start: async () => r }, document, "UTC");
  page.clear();
  assert.deepEqual([parts.rows.children.length, parts.slot.children.length, parts.events.hidden, r.closed, parts.status.textContent],
    [0, 0, true, 1, MESSAGES.closed]);
});
