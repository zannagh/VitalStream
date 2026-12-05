// The map as a whole against a stand-in page: drawing, stepping through points and tile requests after a pause.
import assert from "node:assert/strict";
import { test } from "node:test";
import { createMap } from "../../src/VitalStream.Web/wwwroot/js/map/map.js";

class Element {
  listeners = {};
  dataset = {};
  textContent = "";
  hidden = true;

  addEventListener(type, listener) { this.listeners[type] = listener; }

  fire(type, event = {}) { this.listeners[type]?.({ button: 0, pointerId: 1, preventDefault() {}, ...event }); }

  getBoundingClientRect() { return { left: 0, top: 0, width: 600, height: 400 }; }

  setPointerCapture() {}

  setAttribute(name, value) { this.attributes = { ...this.attributes, [name]: value }; }

  focus() { Element.focused = this; }
}

const requested = [];
const context = new Proxy({}, { get: () => () => {}, set: () => true });
globalThis.window = { devicePixelRatio: 2, matchMedia: () => ({ addEventListener() {} }) };
globalThis.ResizeObserver = class { observe() {} };
globalThis.getComputedStyle = () => ({ getPropertyValue: () => "#000" });
globalThis.Image = class { set src(url) { requested.push([url, this.referrerPolicy]); } };
globalThis.Path2D = class { constructor(path) { this.path = path; } };

function frame(tiles, count) {
  const parts = { canvas: Object.assign(new Element(), { getContext: () => context }), readout: new Element(), status: new Element() };
  parts.points = {
    children: Array.from({ length: count }, (_, i) => ({ dataset: { latitude: "0", longitude: String(-30 + i), accuracy: "20", kind: "wifiChange", time: `t${i} UTC` } })),
  };
  const button = Object.assign(new Element(), { dataset: { do: "zoom-in" } });
  if (tiles !== "") {
    parts.load = new Element();
    parts.retry = new Element();
    parts.consent = Object.assign(new Element(), { hidden: false });
  }

  const root = Object.assign(new Element(), { dataset: { tiles } });
  root.querySelector = (selector) => parts[selector.match(/data-part="(\w+)"/)[1]];
  root.querySelectorAll = () => [button];
  return { root, parts, button };
}

const rested = () => new Promise((resolve) => setTimeout(resolve, 250));

test("no tile is asked for before the viewer taps to load them, whatever they do with the map", async () => {
  const { root, parts, button } = frame("https://t.example/{z}/{x}/{y}.png", 2);
  createMap(root);
  button.fire("click");
  parts.canvas.fire("keydown", { key: "n" });
  parts.canvas.fire("wheel", { ctrlKey: true, deltaY: -100, deltaMode: 0, clientX: 5, clientY: 5 });
  await rested();
  assert.equal(requested.length, 0);
});

test("after the tap, tiles are asked for once the view rests, each with the origin referrer", async () => {
  const { root, parts, button } = frame("https://t.example/{z}/{x}/{y}.png", 2);
  const map = createMap(root);
  parts.load.fire("click");
  assert.equal(parts.consent.hidden, true);
  button.fire("click");
  button.fire("click");
  assert.equal(requested.length, 0);
  await rested();
  assert.ok(requested.length > 0 && requested.length <= 20);
  assert.ok(requested.every(([url, policy]) => url.startsWith(`https://t.example/${Math.round(map.view.zoom)}/`) && policy === "origin"));
  assert.match(parts.status.textContent, /^Loading map images/);
});

test("without a tile source nothing is requested, and keys step through the points in time", async () => {
  requested.length = 0;
  const { root, parts } = frame("", 3);
  const map = createMap(root);
  const key = (name) => parts.canvas.fire("keydown", { key: name });
  assert.match(parts.readout.textContent, /^3 points/);
  key("n");
  key("n");
  assert.match(parts.readout.textContent, /^Point 2 of 3: t1 UTC, Wi-Fi changed, within 20 m/);
  key("p");
  assert.match(parts.readout.textContent, /^Point 1 of 3/);
  key("+");
  parts.canvas.fire("pointerdown", { clientX: 10, clientY: 10 });
  parts.canvas.fire("pointermove", { clientX: 60, clientY: 10 });
  parts.canvas.fire("pointerup", { clientX: 60, clientY: 10 });
  parts.canvas.fire("wheel", { ctrlKey: true, deltaY: -100, deltaMode: 0, clientX: 5, clientY: 5 });
  await rested();
  assert.equal(requested.length, 0);
  assert.ok(Number.isFinite(map.view.x) && Number.isFinite(map.view.zoom));
});

test("a single point is described at once", () => {
  const { root, parts } = frame("", 1);
  createMap(root);
  assert.match(parts.readout.textContent, /^Point 1 of 1/);
});

test("the wheel moves the page and zooms the map only with Ctrl or Command", () => {
  const { root, parts } = frame("", 3);
  const map = createMap(root);
  let held = 0;
  const wheel = (keys) => parts.canvas.fire("wheel", { deltaY: -100, deltaMode: 0, clientX: 5, clientY: 5, preventDefault() { held++; }, ...keys });
  const before = map.view.zoom;
  wheel({});
  assert.deepEqual([map.view.zoom, held], [before, 0]);
  wheel({ ctrlKey: true });
  assert.ok(map.view.zoom > before);
  wheel({ metaKey: true });
  assert.equal(held, 2);
});

test("Try again stays in place, works only with failed images, and the pressed button never takes the focus with it", async () => {
  requested.length = 0;
  const images = [];
  const stub = globalThis.Image;
  globalThis.Image = class { constructor() { images.push(this); } set src(url) { requested.push([url]); } };
  const { root, parts } = frame("https://t.example/{z}/{x}/{y}.png", 2);
  createMap(root);
  assert.equal(parts.retry.hidden, true);
  parts.load.fire("click");
  assert.equal(Element.focused, parts.canvas);
  await rested();
  const first = requested.length;
  assert.deepEqual([parts.retry.hidden, parts.retry.attributes["aria-disabled"]], [false, "true"]);
  parts.retry.fire("click");
  await rested();
  assert.equal(requested.length, first);
  images.forEach((image) => image.onerror());
  assert.equal(parts.retry.attributes["aria-disabled"], "false");
  parts.retry.fire("click");
  await rested();
  globalThis.Image = stub;
  assert.equal(requested.length, 2 * first);
  assert.deepEqual([parts.retry.hidden, parts.retry.attributes["aria-disabled"]], [false, "true"]);
});

test("a day with only a workout route draws it, fits it, says its label, and stepping through points does nothing", async () => {
  const strokes = [];
  const recording = new Proxy({}, { get: (_, name) => (name === "stroke" ? (path) => strokes.push(path) : () => {}), set: () => true });
  const { root, parts } = frame("", 0);
  parts.canvas.getContext = () => recording;
  parts.routes = { children: [{ dataset: { label: "Walking, 09:00 to 09:30", path: "0.001,0.002 0.004,0.005 x,1" } }] };
  const map = createMap(root);
  assert.match(parts.readout.textContent, /1 workout route: Walking, 09:00 to 09:30\./);
  assert.equal(map.routes[0].points.length, 2);
  assert.ok(map.view.zoom > 10);
  assert.ok(strokes.some((path) => path?.path?.startsWith("M17 4")) && strokes.some((path) => path?.path?.startsWith("M15 4")));
  parts.canvas.fire("keydown", { key: "n" });
  assert.equal(map.selected, -1);
});

test("the phone's workout start and end points are drawn as the running and walking figures", () => {
  const strokes = [];
  const recording = new Proxy({}, { get: (_, name) => (name === "stroke" ? (path) => strokes.push(path) : () => {}), set: () => true });
  const { root, parts } = frame("", 0);
  parts.canvas.getContext = () => recording;
  parts.points = {
    children: ["workoutStart", "workoutEnd"].map((kind, i) => ({ dataset: { latitude: "0", longitude: String(0.001 * i), accuracy: "", kind, time: `t${i} UTC` } })),
  };
  createMap(root);
  assert.ok(strokes.some((path) => path?.path?.startsWith("M17 4")) && strokes.some((path) => path?.path?.startsWith("M15 4")));
  assert.match(parts.readout.textContent, /^2 points/);
});
