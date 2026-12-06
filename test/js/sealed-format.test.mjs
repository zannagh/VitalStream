// The browser's data page columns against the shared fixture, whose reference is the server's pages (ValueColumnTests).
import assert from "node:assert/strict";
import fs from "node:fs";
import { test } from "node:test";
import { contentText, timeText, valueText } from "../../src/VitalStream.Web/wwwroot/js/sealed/format.js";
import { formatNumber, JsonNumber, whole } from "../../src/VitalStream.Web/wwwroot/js/sealed/numbers.js";
import { typeName } from "../../src/VitalStream.Web/wwwroot/js/sealed/typeNames.js";

const fixture = JSON.parse(fs.readFileSync(new URL("../vectors/value-column.json", import.meta.url), "utf8"));

test("every payload shows the published value and content", () => {
  for (const entry of fixture.payloads) {
    assert.equal(valueText(entry.payload), entry.value, entry.name);
    assert.equal(contentText(entry.payload), entry.content, entry.name);
  }
});

test("every time and every type name is the published one", () => {
  for (const entry of fixture.times) assert.equal(timeText(Number(entry.us)), entry.text, entry.us);
  for (const entry of fixture.names) assert.equal(typeName(entry.type), entry.name, entry.type);
});

test("numbers: rounding carries into the whole part, and a browser without number source text still takes whole numbers", () => {
  assert.equal(formatNumber(9.9999996), "10");
  assert.equal(formatNumber(-0.0000015), "-0.000002");
  assert.equal(whole(new JsonNumber(3, undefined)), 3);
  assert.equal(whole(new JsonNumber(3, "3.0")), null);
  assert.equal(whole(new JsonNumber(3.5, undefined)), null);
});
