// The search of the data page's type list.
import assert from "node:assert/strict";
import { test } from "node:test";
import { filter, matches, start } from "../../src/VitalStream.Web/wwwroot/js/picker.js";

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

test("a press on a type shows it, moving to one with the arrow keys does not", () => {
  const listeners = {};
  const input = { addEventListener() {} };
  const parts = { ".picker-search": { querySelector: () => input }, '[data-part="none"]': {} };
  globalThis.document = { getElementById: (id) => id };
  const asked = [];
  const choice = { name: "Type", form: { requestSubmit: (button) => asked.push(button) } };
  start({ querySelector: (s) => parts[s], querySelectorAll: () => [], addEventListener: (type, f) => { listeners[type] = f; } });

  listeners.click({ target: choice, detail: 0 });
  listeners.click({ target: { name: "" }, detail: 1 });
  assert.deepEqual(asked, []);
  listeners.click({ target: choice, detail: 1 });
  assert.deepEqual(asked, ["show-button"]);
});
