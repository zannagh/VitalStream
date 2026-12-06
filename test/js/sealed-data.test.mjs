// The data page of an account whose phone holds the keys, with a made-up reader instead of the bundle.
import assert from "node:assert/strict";
import { test } from "node:test";
import { guard, MESSAGES, rowCells, samplesPath, start } from "../../src/VitalStream.Web/wwwroot/js/sealed/data.js";
import { FakeElement, installDom } from "./fake-dom.mjs";

installDom();
const STEPS = "HKQuantityTypeIdentifierStepCount";
const bytes = (text) => new TextEncoder().encode(text);

function ui() {
  const parts = Object.fromEntries(["status", "form", "type", "day", "days", "title", "more", "table", "rows"].map((n) => [n, new FakeElement(n)]));
  for (const name of ["form", "title", "table", "more"]) parts[name].hidden = true;
  return { root: Object.assign(new FakeElement("section"), { dataset: { userId: "u1" } }), ...parts };
}

function reader({ types = [{ type: STEPS, latestEndUs: 1796000000000000 }], records = [], fail = null } = {}) {
  const asked = [];
  return {
    asked, closed: 0,
    json: async (path) => { asked.push(path); if (fail) throw fail; return { types }; },
    read: async (path) => { asked.push(path); return records; },
    close() { this.closed++; },
  };
}

const opened = (text, startUs = 0) => ({ status: "opened", payload: bytes(text), record: { startUs, endUs: startUs + 1e6 } });

test("ranges: one to 31 days ending with the chosen day, in microseconds", () => {
  assert.equal(samplesPath(STEPS, "1970-01-02", 1), `/account/sealed/samples?type=${STEPS}&fromUs=86400000000&toUs=172800000000&limit=200`);
  assert.equal(samplesPath(STEPS, "1970-01-31", 31)?.includes("fromUs=0&toUs=2678400000000&"), true);
  assert.equal(samplesPath(STEPS, "1970-02-01", 32), null);
  assert.equal(samplesPath(STEPS, "not a day", 1), null);
  assert.equal(samplesPath("", "1970-01-02", 1), null);
});

test("rows: values and content as text, deleted ones left out, unreadable ones said so", () => {
  assert.deepEqual(rowCells(opened('{"value":72,"unit":"count/min"}')),
    ["1970-01-01 00:00:00", "1970-01-01 00:00:01", "72 count/min", '{"value":72,"unit":"count/min"}']);
  assert.equal(rowCells({ status: "deleted", record: {} }), null);
  assert.deepEqual(rowCells({ status: "refused", payload: null, record: { startUs: 0, endUs: 0 } }).at(-1), "This sample could not be read.");
  assert.deepEqual(rowCells({ status: "unavailable", payload: null, record: { startUs: 0, endUs: 0 } }).at(-1), "This sample is too large to show here.");
  assert.deepEqual(rowCells({ status: "opened", payload: new Uint8Array([0xff]), record: { startUs: 0, endUs: 0 } }).at(-1), "This sample could not be read.");
});

test("an approved browser shows the newest day of a common type; markup in a payload stays text", async () => {
  const parts = ui();
  const r = reader({ records: [opened('{"value":1,"unit":"<b>x</b>"}')] });
  await start(parts, { start: async (userId) => (assert.equal(userId, "u1"), r) }, document);

  assert.equal(parts.type.value, STEPS);
  assert.equal(parts.day.value, "2026-11-30");
  assert.equal(r.asked[1], samplesPath(STEPS, "2026-11-30", 1));
  assert.equal(parts.rows.children.length, 1);
  assert.equal(parts.rows.children[0].children[2].textContent, "1 <b>x</b>");
  assert.equal(parts.title.textContent, "Steps: 1 sample");
  assert.deepEqual([parts.form.hidden, parts.table.hidden, parts.more.hidden, parts.status.hidden], [false, false, true, true]);
});

test("no grant, an ended grant, or a failure says so and shows nothing", async () => {
  const none = ui();
  await start(none, { start: async () => null }, document);
  assert.equal(none.status.textContent, MESSAGES.notApproved);

  const ended = ui();
  await start(ended, { start: async () => { throw Object.assign(new Error(), { name: "ReaderClosedError" }); } }, document);
  assert.equal(ended.status.textContent, MESSAGES.ended);

  const later = ui();
  const r = reader({ fail: Object.assign(new Error(), { name: "ReaderClosedError" }) });
  await start(later, { start: async () => r }, document);
  assert.deepEqual([later.status.textContent, later.form.hidden, r.closed], [MESSAGES.ended, true, 1]);
});

test("the lock broadcast and a page restored from the back-forward cache clear what was shown", async () => {
  const parts = ui();
  const r = reader({ records: [opened('{"value":2}')] });
  const page = await start(parts, { start: async () => r }, document);
  const channels = [];
  const win = new FakeElement("window");
  guard(page, win, class { constructor() { channels.push(this); } });

  channels[0].onmessage();
  assert.deepEqual([parts.rows.children.length, parts.table.hidden, parts.title.textContent, r.closed], [0, true, "", 1]);
  assert.equal(parts.status.textContent, MESSAGES.closed);

  await page.show();
  win.fire("pageshow", { persisted: false });
  assert.equal(parts.rows.children.length, 1);
  win.fire("pageshow", { persisted: true });
  assert.equal(parts.rows.children.length, 0);
});
