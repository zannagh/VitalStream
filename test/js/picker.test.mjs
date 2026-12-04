// The search of the data page's type list.
import assert from "node:assert/strict";
import { test } from "node:test";
import { filter, matches, start } from "../../src/VitalStream.Web/wwwroot/js/picker.js";

const type = (name, checked = false) => {
  const parts = { input: { name: "Type", checked }, ".picker-name": { textContent: name } };
  return { hidden: false, input: parts.input, querySelector: (selector) => parts[selector] };
};
const group = (...types) => ({ hidden: false, open: false, types, querySelectorAll: () => types });

test("a name matches any part of it, whatever the case and the spaces around", () => {
  assert.ok(matches("Heart rate", " RATE "));
  assert.ok(matches("Steps", ""));
  assert.ok(!matches("Steps", "heart"));
});

test("a search opens the groups it finds and hides the rest, and clearing it closes them again", () => {
  const groups = [group(type("Steps"), type("Active energy")), group(type("Heart rate"))];
  assert.equal(filter(groups, "step"), 1);
  assert.deepEqual(groups[0].types.map((t) => t.hidden), [false, true]);
  assert.deepEqual(groups.map((g) => [g.hidden, g.open]), [[false, true], [true, false]]);
  assert.equal(filter(groups, ""), 3);
  assert.deepEqual(groups.map((g) => [g.hidden, g.open]), [[false, false], [false, false]]);
});

test("a choice the search hides is not submitted; one it still shows stays chosen", () => {
  const groups = [group(type("Steps", true)), group(type("Heart rate"))];
  filter(groups, "st");
  assert.equal(groups[0].types[0].input.checked, true);
  filter(groups, "heart");
  assert.equal(groups[0].types[0].input.checked, false);
});

test("clearing the search brings the hidden choice back, unless another was chosen meanwhile", () => {
  const groups = [group(type("Heart rate", true)), group(type("Steps"))];
  const [heart, steps] = groups.map((g) => g.types[0].input);
  filter(groups, "st");
  filter(groups, "ste");
  filter(groups, "");
  assert.deepEqual([heart.checked, steps.checked], [true, false]);
  assert.equal(groups[0].open, true);

  filter(groups, "st");
  steps.checked = true;
  filter(groups, "");
  assert.deepEqual([heart.checked, steps.checked], [false, true]);
});

test("pressing a type only says what is chosen; nothing is submitted without Show", () => {
  const listeners = {};
  const heart = { textContent: "Heart rate" };
  const choice = { closest: () => ({ querySelector: () => heart }) };
  const parts = {
    ".picker-search": { hidden: true, querySelector: () => ({ addEventListener() {} }) },
    '[data-part="chosen"]': { textContent: "" },
    'input[name="Type"]:checked': choice,
  };
  start({ querySelector: (s) => parts[s], querySelectorAll: () => [], addEventListener: (name, f) => { listeners[name] = f; } });

  assert.equal(listeners.click, undefined);
  listeners.change();
  assert.match(parts['[data-part="chosen"]'].textContent, /^Chosen: Heart rate\. Press Show/);
});
