// The location page of an account whose phone holds the keys, with a made-up reader instead of the bundle.
import assert from "node:assert/strict";
import { test } from "node:test";
import { CONTEXT_MESSAGES, firstDay, start, stepDay } from "../../src/VitalStream.Web/wwwroot/js/sealed/context.page.js";
import { ApprovalPanel } from "../../src/VitalStream.Web/wwwroot/js/sealed/approval-panel.js";
import { guard, MESSAGES } from "../../src/VitalStream.Web/wwwroot/js/sealed/data.js";
import { FakeElement, installDom } from "./fake-dom.mjs";

installDom();
const DAY_US = Date.parse("2026-10-24T10:00:00Z") * 1000;
const bytes = (text) => new TextEncoder().encode(text);
const opened = (type, payload, startUs = DAY_US, endUs = startUs, uuid = "") => ({ status: "opened", payload: bytes(payload), record: { type, startUs, endUs, uuid } });

function frame() {
  const parts = { fallback: new FakeElement("p"), body: new FakeElement("div"), points: new FakeElement("ol"), routes: new FakeElement("ol"), notes: [] };
  const help = Object.assign(new FakeElement("details"), { before: (node) => parts.notes.push(node) });
  const root = new FakeElement("section");
  root.querySelector = (selector) => (selector === "details" ? help : parts[selector.match(/data-part="(\w+)"/)?.[1]] ?? null);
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

function reader(records, types = [{ type: "VitalStreamContextLocation", latestStartUs: DAY_US }, { type: "VitalStreamContextWifi", latestStartUs: DAY_US + 1 }], groups = ["location", "device"]) {
  return {
    closed: 0, asked: [], groups,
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

const MIN = 60_000_000;
const ROUTE = "00000000-0000-4000-8000-000000000001";
const R0 = DAY_US + 5 * MIN;
const routeRecords = () => [
  opened("HKWorkoutRouteTypeIdentifier", JSON.stringify({ kind: "series", series: { chunks: 1 } }), R0, R0 + 30 * MIN, ROUTE),
  opened("HKWorkoutRouteTypeIdentifier", JSON.stringify({ kind: "seriesChunk", chunk: { series: ROUTE, index: 0, points: [[0, 48.2, 16.3], [1800, 48.3, 16.4]] } }),
    R0, R0 + 30 * MIN, "00000000-0000-4000-8000-000000000002"),
  opened("HKWorkoutTypeIdentifier", JSON.stringify({ kind: "workout", workoutActivityType: 37 }), R0, R0 + 30 * MIN),
];
const withRoutes = [{ type: "VitalStreamContextLocation", latestStartUs: DAY_US }, { type: "HKWorkoutRouteTypeIdentifier", latestStartUs: DAY_US },
  { type: "HKWorkoutTypeIdentifier", latestStartUs: DAY_US }];

test("a day's workout route: on the map with its label, its rows in the timeline, the phone's points inside it held back", async () => {
  const parts = ui();
  const track = JSON.stringify({ kind: "location", location: { latitude: 48.25, longitude: 16.35, source: "activity", timeMicros: DAY_US + 10 * MIN } });
  const r = reader([opened("VitalStreamContextLocation", location), opened("VitalStreamContextLocation", track, DAY_US + 10 * MIN), ...routeRecords()], withRoutes,
    ["location", "routes", "workouts"]);
  await start(parts, { start: async () => r }, document, "UTC");

  assert.deepEqual(r.asked.map(([type]) => type), ["VitalStreamContextLocation", "HKWorkoutRouteTypeIdentifier", "HKWorkoutTypeIdentifier"]);
  const map = parts.made[0].parts;
  assert.deepEqual({ ...map.routes.children[0].dataset }, { label: "Running, 10:05 to 10:35", path: "48.2,16.3 48.3,16.4" });
  assert.equal(map.points.children.length, 1);
  assert.deepEqual(map.notes.map((n) => n.textContent), [CONTEXT_MESSAGES.route, "1 phone point hidden during the workout: its route takes precedence there."]);
  const titles = parts.rows.children.map((li) => li.children[1].children.find((c) => c.name === "strong").textContent);
  assert.deepEqual(titles, ["Arrived", "Workout started", "Workout ended"]);
  assert.equal(parts.summary.textContent, "What happened 2 events, 1 workout, times in UTC");
});

test("a grant without location: said so, and its routes are still drawn; without routes too, only said so", async () => {
  const routesOnly = ui();
  const r = reader(routeRecords(), withRoutes.slice(1), ["routes"]);
  await start(routesOnly, { start: async () => r }, document, "UTC");
  assert.equal(routesOnly.note.textContent, CONTEXT_MESSAGES.notApproved);
  assert.equal(routesOnly.made[0].parts.routes.children.length, 1);

  const nothing = ui();
  const none = reader([], [], ["activity"]);
  await start(nothing, { start: async () => none }, document, "UTC");
  assert.equal(nothing.status.textContent, CONTEXT_MESSAGES.notApproved);
  assert.deepEqual(none.asked, []);
});

test("days asked for one after another: only the newest is shown, an older read's answer and error are dropped", async () => {
  const parts = ui();
  const r = reader([opened("VitalStreamContextLocation", location)]);
  const page = await start(parts, { start: async () => r }, document, "UTC");
  let release;
  const held = new Promise((resolve) => { release = resolve; });
  r.readAll = async function (type, fromUs) {
    if (fromUs === Date.parse("2026-10-20T00:00:00Z") * 1000) {
      await held;
      throw Object.assign(new Error(), { status: 503 });
    }
    return { records: [], more: false };
  };
  const older = page.show("2026-10-20");
  await page.show("2026-10-21");
  release();
  await older;
  assert.equal(parts.day.value, "2026-10-21");
  assert.equal(parts.status.textContent, CONTEXT_MESSAGES.nothing);
  assert.equal(r.closed, 0);
});

test("a device-only grant reads Wi-Fi and charging and says location is not approved; listed routes the grant does not open are not read", async () => {
  const parts = ui();
  const r = reader([opened("VitalStreamContextWifi", wifi), ...routeRecords()],
    [{ type: "VitalStreamContextWifi", latestStartUs: DAY_US }, ...withRoutes.slice(1)], ["device"]);
  await start(parts, { start: async () => r }, document, "UTC");
  assert.deepEqual(r.asked.map(([type]) => type), ["VitalStreamContextWifi"]);
  assert.equal(parts.note.textContent.startsWith(CONTEXT_MESSAGES.notApproved), true);
  assert.equal(parts.rows.children.length, 1);
});

test("a clear while a day is read: what the read brings afterwards is not shown", async () => {
  const parts = ui();
  const r = reader([opened("VitalStreamContextLocation", location)]);
  const page = await start(parts, { start: async () => r }, document, "UTC");
  let release;
  const held = new Promise((resolve) => { release = resolve; });
  const readAll = r.readAll.bind(r);
  r.readAll = async (...args) => { await held; return readAll(...args); };
  const reading = page.show("2026-10-24");
  page.clear();
  release();
  await reading;
  assert.deepEqual([parts.rows.children.length, parts.slot.children.length, parts.status.textContent], [0, 0, MESSAGES.closed]);
});

// The page as its script wires it: the approval panel opens it, and the lock broadcast reaches the panel.
function lockable(r) {
  const parts = ui();
  const panelParts = {};
  const panel = Object.assign(new FakeElement("div"), { querySelector: (selector) => (panelParts[selector] ??= new FakeElement("part")) });
  parts.root.querySelector = () => panel;
  const win = Object.assign(new FakeElement("window"), { clearTimeout() {} });
  const approval = new ApprovalPanel(parts.root, {}, (signal) => start(parts, { start: async () => r }, document, "UTC", signal), { win });
  parts.approval = approval;
  let channel;
  guard(approval, win, class { constructor() { channel = this; } });
  return { parts, approval, lock: () => channel.onmessage() };
}

for (const lookup of ["json", "readAll"]) {
  test(`a session that locks while the ${lookup} lookup is pending: nothing of its answer is shown`, async () => {
    const r = reader([opened("VitalStreamContextLocation", location)]);
    const answer = r[lookup].bind(r);
    let release;
    let reached;
    const held = new Promise((resolve) => { release = resolve; });
    const pending = new Promise((resolve) => { reached = resolve; });
    r[lookup] = async (...args) => { reached(); await held; return answer(...args); };
    const { parts, approval, lock } = lockable(r);
    const opening = approval.open();
    await pending;
    lock();
    release();
    await opening;

    assert.deepEqual([parts.rows.children.length, parts.slot.children.length, parts.made.length], [0, 0, 0]);
    assert.deepEqual([parts.events.hidden, parts.form.hidden, r.closed, parts.status.textContent], [true, true, 1, MESSAGES.closed]);
    if (lookup === "json") assert.deepEqual(r.asked, []);
  });
}
