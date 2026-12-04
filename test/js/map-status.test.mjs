// What the map says while images load and when they do not, and when the map itself cannot start.
import assert from "node:assert/strict";
import { test } from "node:test";
import { imageStatus, startMap } from "../../src/VitalStream.Web/wwwroot/js/map/status.js";

const layer = (waiting, loaded, failed) => ({ waiting: () => waiting, loaded: () => loaded, failed: () => failed });

test("off and on are told apart; a server without a map keeps the page's own words", () => {
  assert.equal(imageStatus(null, ""), null);
  assert.match(imageStatus(null, "t.example"), /^Background images are off/);
  assert.match(imageStatus(layer(0, 4, 0), "t.example"), /^Background images are on/);
});

test("loading, some missing and all missing are told apart", () => {
  assert.match(imageStatus(layer(3, 0, 0), "t.example"), /^Loading map images/);
  assert.match(imageStatus(layer(0, 3, 1), "t.example"), /^Some map images/);
  assert.match(imageStatus(layer(0, 0, 4), "t.example"), /^No map images could be loaded/);
});

test("every status is short enough for two lines on a phone", () => {
  for (const state of [null, layer(1, 0, 0), layer(0, 1, 0), layer(0, 1, 1), layer(0, 0, 1)]) {
    assert.ok(imageStatus(state, "a-very-long-host-name.tiles.example.org").length <= 66);
  }
});

test("a map that cannot start leaves its message and says why; one that starts removes it", () => {
  const parts = { fallback: { hidden: false, textContent: "The map could not start." }, body: { hidden: true } };
  const root = { querySelector: (selector) => parts[selector.match(/data-part="(\w+)"/)[1]] };
  startMap(root, () => { throw new Error("made up"); });
  assert.equal(parts.fallback.hidden, false);
  assert.equal(parts.body.hidden, true);
  assert.match(parts.fallback.textContent, /made up/);

  startMap(root, () => assert.equal(parts.body.hidden, false));
  assert.equal(parts.fallback.hidden, true);
});
