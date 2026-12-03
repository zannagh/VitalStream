// The search of the data page's type list.
import assert from "node:assert/strict";
import { test } from "node:test";
import { filter, matches } from "../../src/VitalStream.Web/wwwroot/js/picker.js";

const type = (name) => ({ hidden: false, querySelector: () => ({ textContent: name }) });
const group = (...names) => {
  const types = names.map(type);
  return { hidden: false, types, querySelectorAll: () => types };
};

test("a name matches any part of it, whatever the case and the spaces around", () => {
  assert.ok(matches("Heart rate", " RATE "));
  assert.ok(matches("Steps", ""));
  assert.ok(!matches("Steps", "heart"));
});

test("types that do not match and groups left empty are hidden, and come back", () => {
  const groups = [group("Steps", "Active energy"), group("Heart rate")];
  assert.equal(filter(groups, "step"), 1);
  assert.deepEqual(groups[0].types.map((t) => t.hidden), [false, true]);
  assert.equal(groups[1].hidden, true);
  assert.equal(filter(groups, ""), 3);
  assert.equal(groups[1].hidden, false);
});
