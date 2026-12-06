// Writes test/vectors/context-lines.json: what the location page shows for made-up records and moments, in several time
// zones: DayZone (times, days), ContextEventText, ContextEventLine and ContextTimelineRows of the server's pages, the
// reference, and their port in wwwroot/js/sealed. Both test suites check every entry.
// Run from the repository root: node test/vectors/tools/context_lines.mjs
import fs from "node:fs";
import { timelineRows } from "../../../src/VitalStream.Web/wwwroot/js/sealed/context.js";
import { dayRange, zoneText } from "../../../src/VitalStream.Web/wwwroot/js/sealed/zones.js";

const ZONES = ["UTC", "Europe/Vienna", "Australia/Lord_Howe", "Pacific/Apia", "America/St_Johns"];
const at = (iso) => Date.parse(iso) * 1000;
const moments = ["2026-10-25T00:30:00Z", "2026-10-25T01:30:00Z", "2026-03-29T00:59:59Z", "2026-03-29T01:00:00Z", "2026-04-04T15:15:00Z",
  "2011-12-29T10:00:00Z", "2011-12-31T10:00:00Z", "2026-11-01T03:31:00Z", "2026-11-01T04:31:00Z"];
const days = ["2026-10-25", "2026-03-29", "2026-04-05", "2026-10-04", "2011-12-30", "2011-12-31", "2026-11-01", "0001-01-01", "9999-12-31"];

const location = (fields, micros) => JSON.stringify({ kind: "location", location: { ...fields, ...(micros === undefined ? {} : { timeMicros: micros }) } });
const device = (fields, micros) => JSON.stringify({ kind: "device", device: { ...fields, ...(micros === undefined ? {} : { timeMicros: micros }) } });
const T0 = at("2026-10-25T00:00:00Z");
const MIN = 60_000_000;
const track = (minute, activity, speed) => ({ payload: location({ latitude: 48.2 + minute / 1000, longitude: 16.37, source: "activity", activityKind: activity, speed }, T0 + minute * MIN), startUs: T0 + minute * MIN });

const days1 = [
  ["a visit, a device event and its network", [
    { payload: location({ latitude: 48.208176, longitude: 16.373819, accuracyMeters: 12.5, source: "visitArrival" }, T0 + 5 * MIN), startUs: T0 },
    { payload: device({ event: "wifiConnected", network: "Home, 5 GHz", networkIsName: true }, T0 + 6 * MIN), startUs: T0 },
    { payload: device({ event: "chargingStarted" }), startUs: T0 + 7 * MIN },
    { payload: device({ event: "wifiDisconnected", network: "a".repeat(70) }, T0 + 8 * MIN), startUs: T0 },
  ]],
  ["track sessions split by a gap, a device event inside one", [
    track(10, "walking", 1.25), track(12, "walking", 1.35), { payload: device({ event: "chargingStopped" }, T0 + 13 * MIN), startUs: T0 },
    track(14, "running", 3.05), track(30, null, null), track(31, "cycling", 5.55), track(32, "cycling", 0.05),
  ]],
  ["one track point stays a point; workouts and other sources", [
    track(40, "driving", 13.45),
    { payload: location({ latitude: -33.8688, longitude: 151.2093, source: "workoutStart" }, T0 + 50 * MIN), startUs: T0 },
    { payload: location({ latitude: -33.87, longitude: 151.21, source: "workoutEnd", accuracyMeters: 0.5 }, T0 + 51 * MIN), startUs: T0 },
    { payload: location({ latitude: 0.000005, longitude: -0.000005, source: "somethingNew", accuracyMeters: 3.5 }, T0 + 52 * MIN), startUs: T0 },
    { payload: location({ latitude: 91, longitude: 0, source: "regionExit" }, T0 + 53 * MIN), startUs: T0 },
    { payload: location({ latitude: 10, longitude: 10, source: "regionExit", accuracyMeters: 2000000 }, T0 + 54 * MIN), startUs: T0 },
  ]],
  ["unreadable records and times without an exact one", [
    { payload: "not json", startUs: T0 + 60 * MIN },
    { payload: '{"kind":"device","device":{"event":"rebooted"}}', startUs: T0 + 61 * MIN },
    { payload: '{"kind":"device","device":{"event":"\\ud800"}}', startUs: T0 + 62 * MIN },
    { payload: '{"kind":"location","location":{"latitude":1,"longitude":2,"source":"\\ud800"}}', startUs: T0 + 63 * MIN },
    { payload: '{"kind":"location","location":{"latitude":1,"longitude":2,"timeMicros":1.5}}', startUs: T0 + 64 * MIN },
    { payload: null, startUs: T0 + 65 * MIN },
  ]],
  ["Wi-Fi names: a lone surrogate, a pair cut at 64, markup", [
    { payload: '{"kind":"device","device":{"event":"wifiConnected","network":"Caf\\ud800","networkIsName":true}}', startUs: T0 + 70 * MIN },
    { payload: device({ event: "wifiConnected", network: `${"b".repeat(63)}\u{1F600}tail`, networkIsName: true }, T0 + 71 * MIN), startUs: T0 },
    { payload: device({ event: "wifiDisconnected", network: `${"c".repeat(62)}\u{1F600}` }, T0 + 72 * MIN), startUs: T0 },
    { payload: device({ event: "wifiConnected", network: '<script>alert("x")</script>&amp;<b>', networkIsName: true }, T0 + 73 * MIN), startUs: T0 },
  ]],
  ["the hour that comes twice", [
    { payload: location({ latitude: 48, longitude: 16, source: "significantChange" }, at("2026-10-25T00:30:00Z")), startUs: 0 },
    { payload: location({ latitude: 48, longitude: 16, source: "significantChange" }, at("2026-10-25T01:30:00Z")), startUs: 0 },
  ]],
];

const value = {
  description: "The location page's texts: DayZone.Text and TryRange per zone, and ContextTimelineRows.Of rows (time, title, "
    + "detail, style, place; detailUnits when the detail holds a lone surrogate) for records in time order. Written by test/vectors/tools/context_lines.mjs; the C# pages are "
    + "the reference.",
  times: ZONES.flatMap((zone) => moments.map((iso) => ({ zone, us: String(at(iso)), text: zoneText(at(iso), zone) }))),
  // Years 1 and 9999 only in UTC: elsewhere they fall in local mean time, whose offsets .NET rounds to whole minutes.
  days: ZONES.flatMap((zone) => days.filter((day) => zone === "UTC" || !/^(0001|9999)/.test(day)).map((day) => ({ zone, day, ...range(day, zone) }))),
  timelines: ZONES.slice(0, 3).flatMap((zone) => days1.map(([name, events]) => ({
    name, zone, events: events.map((e) => ({ payload: e.payload, startUs: String(e.startUs) })),
    rows: timelineRows(events, zone).map(({ time, title, detail, style, isPlace }) => ({ time, title, detail, style, isPlace,
      // A name cut inside a surrogate pair keeps half of it, which .NET's JSON reader cannot read back: its UTF-16 units too.
      ...(detail.isWellFormed() ? {} : { detailUnits: [...Array(detail.length).keys()].map((i) => detail.charCodeAt(i)) }) })),
  }))),
};

function range(day, zone) {
  const r = dayRange(day, zone);
  return r === null ? { fromUs: null, beforeUs: null } : { fromUs: String(r.fromUs), beforeUs: r.beforeUs === null ? "9223372036854775807" : String(r.beforeUs) };
}

fs.writeFileSync("test/vectors/context-lines.json", JSON.stringify(value, null, 1) + "\n");
console.log(`${value.times.length} times, ${value.days.length} days, ${value.timelines.length} timelines`);
