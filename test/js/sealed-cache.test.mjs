// The owner's setting for this browser's sealed cache, with a made-up reader.
import assert from "node:assert/strict";
import { test } from "node:test";
import { CACHE_MESSAGES, cacheSetting } from "../../src/VitalStream.Web/wwwroot/js/sealed/cache.js";
import { FakeElement } from "./fake-dom.mjs";

const parts = () => ({ cache: Object.assign(new FakeElement("details"), { hidden: true }), cacheOn: new FakeElement("input"), cacheStatus: new FakeElement("p") });

test("the setting shows the reader's state and saves a change; a refused change is put back and said why", async () => {
  const ui = parts();
  const answers = [204, 403, 500, 401];
  const asked = [];
  const reader = { cacheOn: false, async setCache(on) { asked.push(on); return answers.shift(); } };
  cacheSetting(ui, reader);
  assert.deepEqual([ui.cache.hidden, ui.cacheOn.checked, ui.cacheStatus.textContent], [false, false, CACHE_MESSAGES.off]);

  const change = async (checked) => {
    ui.cacheOn.checked = checked;
    await Promise.all(ui.cacheOn.listeners.change.map((listener) => listener()));
  };
  await change(true);
  assert.deepEqual([ui.cacheOn.checked, ui.cacheOn.disabled, ui.cacheStatus.textContent], [true, false, CACHE_MESSAGES.on]);
  await change(false);
  assert.deepEqual([ui.cacheOn.checked, ui.cacheStatus.textContent], [true, CACHE_MESSAGES.stale]);
  await change(false);
  assert.deepEqual([ui.cacheOn.checked, ui.cacheStatus.textContent], [true, CACHE_MESSAGES.failed]);
  await change(false);
  assert.deepEqual([ui.cacheOn.checked, ui.cacheStatus.textContent], [true, CACHE_MESSAGES.stale]);
  assert.deepEqual(asked, [true, false, false, false]);
});

test("a page without the setting's parts is left alone", () => {
  assert.doesNotThrow(() => cacheSetting({}, { cacheOn: true }));
});
