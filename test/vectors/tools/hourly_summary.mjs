// Writes test/vectors/vs1/hourly-summary.json: the phone's sealed hourly summaries (docs/web-reading.md, W8). "written"
// holds exact payload texts the phone writes for given hours (sorted keys, numbers as Swift's JSONEncoder writes them)
// and what a reader takes from them; "refused" holds texts a reader must refuse as a whole, with the reason. The
// expectations are written out here by hand, not computed by a reader. The browser's reader (web/reader/src/summary.ts)
// checks both lists; the phone's writer checks "written".
// Run from the repository root: node test/vectors/tools/hourly_summary.mjs
import fs from "node:fs";

const H = 3_600_000_000;
const DAY = Date.parse("2026-10-25T00:00:00Z") * 1000;
const NEXT = DAY + 24 * H;
const HR = "HKQuantityTypeIdentifierHeartRate";
const VITALS = "VitalStreamSummaryVitals";
const RECORDS = { [HR]: VITALS, HKQuantityTypeIdentifierStepCount: "VitalStreamSummaryActivity", HKQuantityTypeIdentifierAppleSleepingWristTemperature: "VitalStreamSummarySleep" };
const text = (hours, type = HR, unit = "count/min") => `{"hourlySummary":{"hours":${JSON.stringify(hours)},"type":"${type}","unit":"${unit}"},"kind":"hourlySummary"}`;

const written = [
  ["two hours of heart rate", HR, "count/min", [[DAY, 12, 48, 96.5, 61.25], [DAY + 13 * H, 1, 70, 70, 70]]],
  ["steps, a large count and whole numbers", "HKQuantityTypeIdentifierStepCount", "count", [[DAY + 9 * H, 4321, 0, 812, 103]]],
  ["the last hour of the day, negative numbers, a fraction Swift writes in full", "HKQuantityTypeIdentifierAppleSleepingWristTemperature", "degC",
    [[DAY + 23 * H, 3, -0.5, 0.30000000000000004, 0.1]]],
  ["a day with no hours", HR, "count/min", []],
].map(([name, type, unit, hours]) => ({
  name, recordType: RECORDS[type], startUs: String(DAY), endUs: String(NEXT), type, unit,
  hours: hours.map(([at, ...rest]) => [String(at), ...rest]),
  payload: text(hours, type, unit),
}));

const one = (hour) => text([hour]);
const refused = [
  ["not JSON", "{"],
  ["another kind", '{"kind":"quantity","value":61}'],
  ["no body", '{"kind":"hourlySummary"}'],
  ["no type", `{"hourlySummary":{"hours":[],"unit":"count/min"},"kind":"hourlySummary"}`],
  ["an empty type", text([], "")],
  ["a unit that is not text", `{"hourlySummary":{"hours":[],"type":"${HR}","unit":1},"kind":"hourlySummary"}`],
  ["hours that are not a list", `{"hourlySummary":{"hours":{},"type":"${HR}","unit":"count/min"},"kind":"hourlySummary"}`],
  ["an hour of four numbers", one([DAY, 1, 60, 60])],
  ["an hour of six numbers", one([DAY, 1, 60, 60, 60, 0])],
  ["an hour not on a whole hour", one([DAY + 1, 1, 60, 60, 60])],
  ["an hour before the record's day", one([DAY - H, 1, 60, 60, 60])],
  ["an hour at the record's end", one([NEXT, 1, 60, 60, 60])],
  ["hours out of order", text([[DAY + H, 1, 60, 60, 60], [DAY, 1, 60, 60, 60]])],
  ["an hour twice", text([[DAY, 1, 60, 60, 60], [DAY, 1, 60, 60, 60]])],
  ["a count of 0", one([DAY, 0, 60, 60, 60])],
  ["a count with a fraction", one([DAY, 1.5, 60, 60, 60])],
  ["a minimum above the mean", one([DAY, 2, 61, 62, 60])],
  ["a mean above the maximum", one([DAY, 2, 50, 60, 61])],
  ["a number Swift wrote as text (inf)", `{"hourlySummary":{"hours":[[${DAY},1,"inf","inf","inf"]],"type":"${HR}","unit":"count/min"},"kind":"hourlySummary"}`],
  ["a record that does not start at midnight UTC", text([]), { startUs: DAY + H, endUs: NEXT + H }],
  ["a record shorter than a day", text([]), { endUs: NEXT - 1 }],
  ["a record longer than a day", text([]), { endUs: NEXT + H }],
  ["an inner type of another group (steps in the vitals record)", text([], "HKQuantityTypeIdentifierStepCount", "count")],
  ["an inner type the map does not know", text([], "HKQuantityTypeIdentifierNotInTheMap", "count")],
  ["an inner type that is not a quantity (a summary type)", text([], VITALS, "count")],
].map(([name, payload, at = {}]) => ({
  name, recordType: VITALS, startUs: String(at.startUs ?? DAY), endUs: String(at.endUs ?? NEXT), payload,
}));

const value = {
  description: "The phone's hourly summaries: records of type VitalStreamSummary<Group> (recordType) that start at "
    + "midnight UTC and end exactly a day later, each the hours of one quantity type of that group, each hour "
    + "[hourStartUs, count, min, max, mean] for a UTC hour in which samples start, in time order. Times as decimal strings "
    + "here, numbers in the payload. Written by test/vectors/tools/hourly_summary.mjs.",
  written,
  refused,
};

fs.writeFileSync("test/vectors/vs1/hourly-summary.json", JSON.stringify(value, null, 1) + "\n");
console.log(`${written.length} written, ${refused.length} refused`);
