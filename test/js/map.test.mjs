// The location map's own tile viewer: its maths, which tiles it asks for and how. No tile is fetched. Run with:
// node --test "test/js/*.test.mjs". Positions are made up.
import assert from "node:assert/strict";
import { test } from "node:test";
import { keyAction } from "../../src/VitalStream.Web/wwwroot/js/map/input.js";
import { createLayer } from "../../src/VitalStream.Web/wwwroot/js/map/layer.js";
import { describe, hit, isTrackLeg, readPoints } from "../../src/VitalStream.Web/wwwroot/js/map/points.js";
import { describeRoute, readRoutes } from "../../src/VitalStream.Web/wwwroot/js/map/routes.js";
import {
  fit, latitudeOf, metresPerPixel, pan, project, projectAll, scaleBar, tileUrl, toScreen, toWorld, visibleTiles, zoomAt,
} from "../../src/VitalStream.Web/wwwroot/js/map/tiles.js";

const close = (actual, expected, within = 1e-9) => assert.ok(Math.abs(actual - expected) <= within, `${actual} is not ${expected}`);
const point = (latitude, longitude, accuracy = null) => ({ latitude, longitude, accuracy });

test("projection puts the middle in the middle and inverts", () => {
  assert.deepEqual(project(0, 0), [0.5, 0.5]);
  close(latitudeOf(project(40, 10)[1]), 40);
  close(project(90, 180)[1], 0, 1e-6);
});

test("screen and world positions invert, and zooming keeps the point under the pointer", () => {
  const view = { x: 0.4, y: 0.4, zoom: 5 };
  const size = [800, 400];
  const world = toWorld(view, size, [100, 50]);
  toScreen(view, size, world).forEach((value, i) => close(value, [100, 50][i], 1e-6));
  const zoomed = zoomAt(view, size, [100, 50], 2);
  assert.equal(zoomed.zoom, 7);
  toScreen(zoomed, size, world).forEach((value, i) => close(value, [100, 50][i], 1e-6));
  assert.equal(zoomAt(view, size, [0, 0], 99).zoom, 19);
  assert.equal(zoomAt(view, size, [0, 0], -99).zoom, 1);
  assert.ok(pan(view, 100, 0).x < view.x);
});

test("fitting shows every point; one point is shown at street level, none as the world", () => {
  const size = [800, 400];
  const points = [point(0, -30), point(1, -29)];
  const view = fit(points, size);
  for (const world of projectAll(points)) {
    const [x, y] = toScreen(view, size, world);
    assert.ok(x >= 0 && x <= 800 && y >= 0 && y <= 400);
  }

  assert.equal(fit([point(0, -30)], size).zoom, 16);
  assert.ok(fit([point(0, -30, 3000)], size).zoom < 14);
  assert.deepEqual(fit([], size), { x: 0.5, y: 0.5, zoom: 1 });
});

test("a day across the date line stays together", () => {
  const [east, west] = projectAll([point(0, 179.9), point(0, -179.9)]);
  assert.ok(Math.abs(east[0] - west[0]) < 0.01);
});

test("only the tiles on screen are named, wrapped sideways and cut at the poles", () => {
  const tiles = visibleTiles({ x: 0, y: 0, zoom: 2 }, [512, 512]);
  assert.deepEqual(tiles.map((t) => `${t.x}/${t.y}`), ["3/0", "0/0"]);
  const near = visibleTiles({ x: 0.3, y: 0.3, zoom: 10.4 }, [800, 400]);
  assert.ok(near.length <= 20 && near.every((t) => t.z === 10));
  assert.equal(tileUrl("https://t.example/{z}/{x}/{y}.png", { z: 3, x: 1, y: 2 }), "https://t.example/3/1/2.png");
});

test("a tile is asked for once, only when wanted, with the origin as its referrer set first", () => {
  const made = [];
  const orders = [];
  const image = () => {
    const created = {};
    const order = [];
    made.push(created);
    orders.push(order);
    return new Proxy(created, { set: (target, key, value) => (order.push(key), (target[key] = value), true) });
  };
  const layer = createLayer("https://t.example/{z}/{x}/{y}", tileUrl, () => {}, image);
  const tile = { z: 1, x: 0, y: 0 };
  assert.equal(layer.get(tile, false), null);
  assert.equal(made.length, 0);
  layer.get(tile, true);
  layer.get(tile, true);
  assert.equal(made.length, 1);
  assert.equal(made[0].referrerPolicy, "origin");
  assert.ok(orders[0].indexOf("referrerPolicy") < orders[0].indexOf("src"));
  made[0].onload();
  assert.notEqual(layer.get(tile, false), null);
});

const layerOf = (template = "https://t.example/{z}/{x}/{y}") => {
  const made = [];
  const timers = [];
  const layer = createLayer(template, tileUrl, () => {}, () => (made.push({}), made.at(-1)), (f) => timers.push(f));
  return { layer, made, timers };
};

test("an image that never answers counts as failed after a while, and a late answer still counts", () => {
  const { layer, made, timers } = layerOf();
  layer.get({ z: 1, x: 0, y: 0 }, true);
  assert.deepEqual([layer.waiting(), layer.failed()], [1, 0]);
  timers[0]();
  assert.deepEqual([layer.waiting(), layer.failed()], [0, 1]);
  made[0].onload();
  assert.deepEqual([layer.loaded(), layer.failed()], [1, 0]);
  timers[0]();
  assert.equal(layer.loaded(), 1);
});

test("failed images are asked for again only after a retry, and an answer to the old request is ignored", () => {
  const { layer, made } = layerOf();
  const tile = { z: 1, x: 0, y: 0 };
  layer.get(tile, true);
  made[0].onerror();
  layer.get(tile, true);
  assert.equal(made.length, 1);
  layer.retry();
  assert.equal(layer.failed(), 0);
  layer.get(tile, true);
  assert.equal(made.length, 2);
  made[0].onload();
  assert.deepEqual([layer.waiting(), layer.loaded()], [1, 0]);
});

test("distances and the scale bar are plausible", () => {
  close(metresPerPixel(0, 0), 156543.03, 0.01);
  const bar = scaleBar(0, 16);
  assert.equal(bar.text, "200 m");
  assert.ok(bar.pixels <= 120);
});

test("points are read from the page's list and described; the topmost near one is hit", () => {
  const points = readPoints([{ dataset: { latitude: "1.5", longitude: "-30", accuracy: "", kind: "visitDeparture", time: "1970-01-01 00:00:01 UTC" } }]);
  assert.deepEqual(points[0].latitude, 1.5);
  assert.equal(describe(points, 0), "Point 1 of 1: 1970-01-01 00:00:01 UTC, left, accuracy unknown.");
  assert.equal(hit([[0, 0], [5, 0], [100, 100]], [3, 0]), 1);
  assert.equal(hit([[0, 0]], [30, 30]), -1);
});

test("track points and region exits are described, and only legs between two track points are track legs", () => {
  const points = ["significantChange", "activity", "activity", "regionExit"].map((kind) => ({ kind, accuracy: 5, time: "t" }));
  assert.equal(describe(points, 1), "Point 2 of 4: t, track point, within 5 m.");
  assert.equal(describe(points, 3), "Point 4 of 4: t, left the area, within 5 m.");
  assert.deepEqual([0, 1, 2].map((i) => isTrackLeg(points, i)), [false, true, false]);
});

test("browser shortcuts are left alone", () => {
  assert.equal(keyAction({ key: "+", metaKey: true }), null);
  assert.equal(keyAction({ key: "Tab" }), null);
  assert.notEqual(keyAction({ key: "n" }), null);
});

test("a route's path reads as positions in order, skipping unusable pairs, and a route without any is left out", () => {
  const routes = readRoutes([
    { dataset: { label: "Running, 07:00 to 07:30", path: "0.001,-0.002 bad 0.003,0.004" } },
    { dataset: { label: "Workout route, 08:00 to 08:10", path: "" } },
  ]);
  assert.equal(routes.length, 1);
  assert.deepEqual(routes[0].points.map((p) => [p.latitude, p.longitude]), [[0.001, -0.002], [0.003, 0.004]]);
  assert.match(describeRoute(routes[0]), /^Workout route: Running, 07:00 to 07:30, 2 points\./);
});
