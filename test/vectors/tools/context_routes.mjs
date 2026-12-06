// Writes test/vectors/context-routes.json: a day's workout routes as the location page shows them, for made-up route
// records, workouts and phone events: DayRouteReader (series, Assemble, Thin, WithWorkout), WorkoutRoute (label, path),
// DayRoutes.Hidden and WorkoutTimelineRows of the server's pages, the reference, and their port in wwwroot/js/sealed.
// Both test suites check every entry. Run from the repository root: node test/vectors/tools/context_routes.mjs
import { createHash } from "node:crypto";
import fs from "node:fs";
import { pointOf } from "../../../src/VitalStream.Web/wwwroot/js/sealed/context.js";
import { buildDay, hiddenCounts, labelOf, pathOf, seriesOf } from "../../../src/VitalStream.Web/wwwroot/js/sealed/routes.js";
import { workoutRows } from "../../../src/VitalStream.Web/wwwroot/js/sealed/workouts.js";

const at = (iso) => Date.parse(iso) * 1000;
const MIN = 60_000_000;
const T0 = at("2026-10-25T00:00:00Z");
const DAY = { fromUs: at("2026-10-24T22:00:00Z"), beforeUs: at("2026-10-25T23:00:00Z") };
const uuid = (n) => `00000000-0000-4000-8000-${String(n).padStart(12, "0")}`;
const summary = (chunks, omitted) => JSON.stringify({ kind: "series", series: { chunks, ...(omitted === undefined ? {} : { omitted }) } });
const chunk = (series, index, points) => JSON.stringify({ kind: "seriesChunk", chunk: { series, index, points } });
const walk = (from, count, step = 30) => Array.from({ length: count }, (_, i) => [from + i * step, 48.2 + i / 10_000, 16.37 + i / 20_000, 180, 5]);
// Compact rows for many points: one second apart, on whole degrees.
const still = (count) => Array.from({ length: count }, (_, i) => [i, 48 + (i % 2), 16]);
const workout = (type, startUs, endUs) => ({ payload: JSON.stringify({ kind: "workout", ...(type === undefined ? {} : { workoutActivityType: type }) }), startUs, endUs });
const location = (source, minute, extra = {}) => ({
  payload: JSON.stringify({ kind: "location", location: { latitude: 48.21, longitude: 16.37, source, timeMicros: T0 + minute * MIN, ...extra } }), startUs: T0 + minute * MIN,
});
const wifi = (minute) => ({ payload: JSON.stringify({ kind: "device", device: { event: "wifiConnected", timeMicros: T0 + minute * MIN } }), startUs: T0 + minute * MIN });

// A route of `chunks` chunks (point rows each) starting at `minute` and lasting `length` minutes, its summary first.
function route(n, minute, length, chunks, { summaryChunks = chunks.length, omitted, series = uuid(n) } = {}) {
  const [startUs, endUs] = [T0 + minute * MIN, T0 + (minute + length) * MIN];
  return [{ uuid: uuid(n), startUs, endUs, payload: summary(summaryChunks, omitted) },
    ...chunks.map((rows, i) => ({ uuid: uuid(n * 100 + i + 1), startUs, endUs, payload: rows === null ? null : chunk(series, i, rows) }))];
}

const cases = [
  ["a run with its workout: phone points held back, its own start and end events", "Europe/Vienna",
    route(1, 60, 30, [walk(0, 20), walk(600, 41)]), [workout(37, T0 + 59 * MIN, T0 + 91 * MIN)],
    [location("workoutStart", 59.5), location("activity", 70, { activityKind: "running" }), wifi(75), location("activity", 80), location("workoutEnd", 90.5),
      location("significantChange", 120)]],
  ["no workout: the route's own window and label; a duplicate chunk, a gap and an unreadable row", "UTC",
    [...route(2, 200, 20, [walk(0, 5), walk(150, 5), [[0, 95, 16, 0, 1], ...walk(300, 3)]], { summaryChunks: 4 }),
      { uuid: uuid(299), startUs: T0 + 200 * MIN, endUs: T0 + 220 * MIN, payload: chunk(uuid(2), 1, walk(999, 2)) }],
    [], [location("visitArrival", 205), location("significantChange", 230)]],
  ["back to back: each phone start and end event goes to the nearest route", "UTC",
    [...route(3, 300, 30, [walk(0, 61)]), ...route(4, 330, 30, [walk(0, 61)])],
    [workout(52, T0 + 300 * MIN, T0 + 330 * MIN), workout(13, T0 + 330 * MIN, T0 + 360 * MIN)],
    [location("workoutEnd", 330), location("workoutStart", 330.25), location("workoutEnd", 360)]],
  ["a route that began the day before: no start row, its end row in the day", "Europe/Vienna",
    route(5, -150, 60, [walk(0, 121)]), [workout(24, T0 - 151 * MIN, T0 - 89 * MIN)], [location("activity", -100)]],
  ["workout kinds: the most overlap wins, the first of equals; unknown and fractional kinds are Workout", "Australia/Lord_Howe",
    [...route(6, 400, 10, [walk(0, 3)]), ...route(7, 420, 10, [walk(0, 3)]), ...route(8, 440, 10, [walk(0, 3)])],
    [workout(37, T0 + 398 * MIN, T0 + 405 * MIN), workout(13, T0 + 405 * MIN, T0 + 412 * MIN), workout(3000, T0 + 420 * MIN, T0 + 430 * MIN),
      { payload: '{"kind":"workout","workoutActivityType":"\\ud800"}', startUs: T0 + 419 * MIN, endUs: T0 + 431 * MIN },
      { payload: '{"kind":"workout","workoutActivityType":37.0}', startUs: T0 + 440 * MIN, endUs: T0 + 450 * MIN }, { payload: '{"kind":"other"}', startUs: T0 + 439 * MIN, endUs: T0 + 451 * MIN }],
    []],
  ["odd chunks: no summary, a summary without chunks, a null payload, bad numbers, an upper-case series, a negative index", "UTC",
    [...route(9, 500, 10, [walk(0, 4)], { summaryChunks: 0 }).slice(1),
      { uuid: uuid(10), startUs: T0 + 520 * MIN, endUs: T0 + 530 * MIN, payload: summary(2, 3) },
      ...route(11, 540, 10, [walk(0, 4), null], { series: uuid(11).toUpperCase() }),
      { uuid: uuid(1103), startUs: T0 + 540 * MIN, endUs: T0 + 550 * MIN, payload: '{"kind":"seriesChunk","chunk":{"series":"' + uuid(11) + '","index":2,"points":[[1e400,1,1]]}}' },
      { uuid: uuid(1104), startUs: T0 + 540 * MIN, endUs: T0 + 550 * MIN, payload: chunk(uuid(11), -1, walk(0, 2)) },
      { uuid: uuid(1105), startUs: T0 + 540 * MIN, endUs: T0 + 550 * MIN, payload: chunk("not-a-guid", 0, walk(0, 2)) },
      { uuid: uuid(1106), startUs: T0 + 540 * MIN, endUs: T0 + 550 * MIN, payload: chunk(`{${uuid(11)}}`, 3, walk(0, 2)) }],
    [], []],
  ["thinned: two routes over 12,000 points together keep an even share", "UTC",
    [...route(12, 600, 120, [still(7000)]), ...route(13, 800, 120, [still(6001)])], [], []],
  ["more than eight series: the oldest eight, incomplete", "UTC",
    Array.from({ length: 9 }, (_, i) => route(20 + i, 900 + i * 5, 4, [walk(0, 2)])).reverse().flat(), [], []],
];

const value = {
  description: "The location page's workout routes: DayRouteReader's series of a listing, Assemble per series, Thin and "
    + "WithWorkout; each route's span, workout, label and path (pathSha256, the hex SHA-256 of the path's UTF-8, when longer "
    + "than 200 characters), DayRoutes.Hidden of the events' points and WorkoutTimelineRows.Of rows. The day is "
    + `[${DAY.fromUs}, ${DAY.beforeUs}). Written by test/vectors/tools/context_routes.mjs; the C# pages are the reference.`,
  fromUs: String(DAY.fromUs),
  beforeUs: String(DAY.beforeUs),
  cases: cases.map(([name, zone, listed, workouts, events]) => entry(name, zone, listed, workouts, events)),
};

function entry(name, zone, listed, workouts, events) {
  const { series, more } = seriesOf(listed, DAY.fromUs);
  const day = buildDay({ series, samplesOf: (s) => listed.filter((r) => r.startUs === s.startUs), workouts, ...DAY, incomplete: more });
  const points = events.map((e) => pointOf(e.payload, e.startUs)).filter(Boolean);
  return {
    name, zone,
    listed: listed.map((r) => ({ uuid: r.uuid, startUs: String(r.startUs), endUs: String(r.endUs), payload: r.payload })),
    workouts: workouts.map((w) => ({ startUs: String(w.startUs), endUs: String(w.endUs), payload: w.payload })),
    events: events.map((e) => ({ startUs: String(e.startUs), payload: e.payload })),
    incomplete: day.incomplete,
    routes: day.routes.map((r) => ({
      startUs: String(r.startUs), endUs: String(r.endUs), points: r.points.length, firstUs: String(r.firstUs), lastUs: String(r.lastUs),
      activity: r.activity, workoutSpan: r.workoutSpan && [String(r.workoutSpan.startUs), String(r.workoutSpan.endUs)], label: labelOf(r, zone),
      ...((path) => (path.length <= 200 ? { path } : { pathSha256: createHash("sha256").update(path).digest("hex") }))(pathOf(r)),
    })),
    hidden: hiddenCounts(day, points),
    rows: workoutRows(events, day, points, zone).map(({ time, title, detail, style, isPlace }) => ({ time, title, detail, style, isPlace })),
  };
}

fs.writeFileSync("test/vectors/context-routes.json", JSON.stringify(value, null, 1) + "\n");
console.log(`${value.cases.length} cases, ${fs.statSync("test/vectors/context-routes.json").size} bytes`);
