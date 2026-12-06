// Writes test/vectors/value-column.json: what the data page's columns show for made-up payloads, times and every type
// the server knows. The C# pages are the reference: their tests check every entry, and so do the browser's.
// Run from the repository root: node test/vectors/tools/value_column.mjs
import fs from "node:fs";
import { contentText, timeText, valueText } from "../../../src/VitalStream.Web/wwwroot/js/sealed/format.js";
import { typeName } from "../../../src/VitalStream.Web/wwwroot/js/sealed/typeNames.js";

const SYS = "HKQuantityTypeIdentifierBloodPressureSystolic";
const DIA = "HKQuantityTypeIdentifierBloodPressureDiastolic";
const json = (value) => JSON.stringify(value);
const payloads = [
  ["a number with a unit", '{"value":72,"unit":"count/min"}'],
  ["a fraction", '{"value":1.5}'],
  ["seven decimals", '{"value":0.1234567,"unit":"kg"}'],
  ["half at the seventh decimal", '{"value":1.0000005}'],
  ["half below a millionth", '{"value":0.0000005}'],
  ["a quarter of a millionth", '{"value":2.5e-7}'],
  ["a negative number that rounds to zero", '{"value":-0.0000004}'],
  ["minus zero", '{"value":-0.0}'],
  ["a negative fraction", '{"value":-12.25,"unit":"degC"}'],
  ["more than 15 digits", '{"value":12345678901234567}'],
  ["a large number", '{"value":1e21}'],
  ["an exponent", '{"value":6.02e23}'],
  ["999999.9999999", '{"value":999999.9999999}'],
  ["0.1 plus 0.2", '{"value":0.30000000000000004}'],
  ["a number too large for a double", '{"value":1e400}'],
  ["a number as text", '{"value":"72"}'],
  ["a unit of 33 characters", json({ value: 3, unit: "u".repeat(33) })],
  ["a unit that is not text", '{"value":3,"unit":5}'],
  ["not JSON", "hello"],
  ["an array", "[1,2]"],
  ["the number twice", '{"value":1,"value":2}'],
  ["blood pressure", json({ kind: "correlation", members: [{ type: SYS, value: 120, unit: "mmHg" }, { type: DIA, value: 80, unit: "mmHg" }] })],
  ["blood pressure without a unit", json({ kind: "correlation", members: [{ type: DIA, value: 79.5 }, { type: SYS, value: 121 }] })],
  ["food with left-out members", json({ kind: "correlation", members: [{ type: "a" }, { type: "b" }], membersOmitted: 1 })],
  ["one member", json({ kind: "correlation", members: [{ type: "a" }] })],
  ["left-out members as a fraction", '{"kind":"correlation","members":[{}],"membersOmitted":2.0}'],
  ["a correlation without members", json({ kind: "correlation", members: [] })],
  ["a heartbeat series", json({ kind: "series", series: { count: 120, chunks: 2 } })],
  ["one point in one chunk", json({ kind: "series", series: { count: 1, chunks: 1, omitted: 0 } })],
  ["a series with points left out", json({ kind: "series", series: { count: 10, chunks: 3, omitted: 4 } })],
  ["a count written as a fraction", '{"kind":"series","series":{"count":3.0,"chunks":1}}'],
  ["a negative count", json({ kind: "series", series: { count: -1, chunks: 1 } })],
  ["a chunk", json({ kind: "seriesChunk", chunk: { index: 0, points: [[1, 2], [3, 4]] } })],
  ["a chunk without points", json({ kind: "seriesChunk", chunk: { index: 4 } })],
  ["a number beside a series", json({ value: 5, kind: "series", series: { count: 1, chunks: 1 } })],
  ["long text", json({ note: "x".repeat(250) })],
  ["exactly 200 units", "y".repeat(200)],
  ["a pair across the cut", "z".repeat(199) + "😀" + "tail"],
  ["markup stays text", '{"value":1,"unit":"<b>"}'],
  ["a lone surrogate in the unit", '{"value":3,"unit":"\\ud800"}'],
  ["a lone surrogate in the kind", '{"kind":"\\udc00","series":{"count":1,"chunks":1}}'],
  ["a lone surrogate in a member's type", '{"kind":"correlation","members":[{"type":"\\ud800","value":1}]}'],
  ["a pair of surrogates in the unit", '{"value":3,"unit":"\\ud83d\\ude00"}'],
  ["nesting 64 deep", `{"value":4,"deep":${"[".repeat(63)}${"]".repeat(63)}}`],
  ["nesting 65 deep", `{"value":4,"deep":${"[".repeat(64)}${"]".repeat(64)}}`],
  ["a series nesting 65 deep", `{"kind":"series","series":{"count":1,"chunks":1},"deep":${"[".repeat(64)}${"]".repeat(64)}}`],
];
const times = ["0", "-1", "999999", "1796000000123456", "-62135596800000000", "-62135596800000001", "253402300799999999", "253402300800000000"];
const groups = JSON.parse(fs.readFileSync("src/VitalStream.Crypto/TypeGroups/vs1-type-groups.json", "utf8")).groups;
const types = [...new Set([...Object.values(groups).flat(), "HKWorkoutTypeIdentifier", "HKWorkoutRouteTypeIdentifier", "VitalStreamContextWifi", "SomethingNew", "HKQuantityTypeIdentifier"])].sort();

const value = {
  description: "What the data page's value and stored-content columns, its times and its type names show, so that the server's "
    + "pages (C#, the reference) and the browser's (wwwroot/js/sealed) agree. Written by test/vectors/tools/value_column.mjs.",
  payloads: payloads.map(([name, payload]) => ({ name, payload, value: valueText(payload), content: contentText(payload) })),
  times: times.map((us) => ({ us, text: timeText(Number(us)) })),
  names: types.map((type) => ({ type, name: typeName(type) })),
};
fs.writeFileSync("test/vectors/value-column.json", JSON.stringify(value, null, 1) + "\n");
console.log(`${value.payloads.length} payloads, ${value.times.length} times, ${value.names.length} names`);
