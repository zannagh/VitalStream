// A day's workout routes, as the server's pages assemble them: RouteChunk (a chunk's points), DayRouteReader (Assemble,
// Thin, WithWorkout), WorkoutKinds, WorkoutRoute (window, path, label) and DayRoutes (which phone points a route holds
// back). The shared fixture test/vectors/context-routes.json keeps this and the C# code the same. A sample here is
// { uuid, startUs, endUs, payload } with the payload as text, null when it did not open.
import { finite, formatNumber, isObject, parseJson, text, whole } from "./numbers.js";
import { clampMs, timeOfDay } from "./zones.js";

export const ROUTE_TYPE = "HKWorkoutRouteTypeIdentifier";
export const WORKOUT_TYPE = "HKWorkoutTypeIdentifier";
export const MAX_SERIES = 8;
export const MAX_POINTS = 12_000;
/** Records listed per day, and workouts read for the labels, as the server's page (3 and 5 pages of 200). */
export const MAX_LISTED = 600;
export const MAX_WORKOUTS = 1000;
/** How long before the day a route that runs into it may have started. */
export const LEAD_US = 24 * 3600 * 1_000_000;
const MAX_SECONDS = 7 * 24 * 3600;
const MAX_LEAD_SECONDS = 10 * 60;
const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const KINDS = { 13: "Cycling", 24: "Hiking", 31: "Paddling", 35: "Rowing", 37: "Running", 38: "Sailing", 46: "Swimming", 52: "Walking",
  60: "Cross-country skiing", 61: "Downhill skiing", 70: "Wheelchair walk", 71: "Wheelchair run" };

// The root object of a payload whose "kind" is `kind`, or null. Throws where .NET's reading throws (a lone surrogate).
function rootOf(payload, kind) {
  if (payload === null) return null;
  const root = parseJson(payload);
  return isObject(root) && text(root.kind) === kind ? root : null;
}

// Whatever .NET's reading would throw on gives no answer, as the C# code catches it.
function attempt(read) {
  try {
    return read();
  } catch {
    return null;
  }
}

// A number as .NET's GetDouble reads it: a JSON number that is not finite cannot be read at all.
function double(value) {
  const number = finite(value);
  if (number === null) throw new RangeError("Not a double .NET reads.");
  return number;
}

function pointOf(row) {
  if (!Array.isArray(row) || row.length < 3 || row.slice(0, 3).some((v) => typeof v?.value !== "number")) return null;
  const [seconds, latitude, longitude] = row.slice(0, 3).map(double);
  return seconds >= -MAX_LEAD_SECONDS && seconds <= MAX_SECONDS && Math.abs(latitude) <= 90 && Math.abs(longitude) <= 180
    ? { seconds, latitude, longitude }
    : null;
}

/** RouteChunk.Read: { series, index, points, unreadable } of a "seriesChunk" payload, or null. */
export function chunkOf(payload) {
  return attempt(() => {
    const chunk = rootOf(payload, "seriesChunk")?.chunk;
    const series = isObject(chunk) ? text(chunk.series) : null;
    const index = series !== null && GUID.test(series) ? whole(chunk.index) : null;
    if (index === null || index < 0 || !Array.isArray(chunk.points)) return null;
    const points = chunk.points.map(pointOf);
    return { series: series.toLowerCase(), index, points: points.filter(Boolean), unreadable: points.filter((p) => p === null).length };
  });
}

/** RouteChunk.SummaryOf: { chunks, omitted } of a route's "series" summary, or null. */
export function summaryOf(payload) {
  return attempt(() => {
    const series = rootOf(payload, "series")?.series;
    const count = (value) => ((n) => (n !== null && n >= 0 ? n : null))(whole(value));
    const chunks = isObject(series) ? count(series.chunks) : null;
    return chunks === null ? null : { chunks, omitted: count(series.omitted) ?? 0 };
  });
}

/** WorkoutKinds.Read: the workout's kind as a fixed word, "Workout" for others, null for no workout. */
export function workoutKind(payload) {
  return attempt(() => {
    const root = rootOf(payload, "workout");
    if (root === null) return null;
    return KINDS[whole(root.workoutActivityType)] ?? "Workout";
  });
}

/** A route as WorkoutRoute holds it, with its first and last point's times. */
export function routeOf(startUs, endUs, points, activity = null, workoutSpan = null) {
  const at = (point) => startUs + Math.trunc(point.seconds * 1_000_000);
  const route = { startUs, endUs, points, activity, workoutSpan, firstUs: at(points[0]), lastUs: at(points.at(-1)) };
  route.window = workoutSpan ?? { startUs: route.firstUs, endUs: route.lastUs };
  return route;
}

const covers = (route, us) => us >= route.window.startUs && us <= route.window.endUs;

/** DayRouteReader.Assemble: the routes the samples hold, oldest first, and whether any of their points are missing. */
export function assemble(samples) {
  const summaries = samples.map((s) => ({ uuid: String(s.uuid).toLowerCase(), summary: summaryOf(s.payload) })).filter((s) => s.summary);
  const chunks = samples.map((sample) => ({ sample, chunk: chunkOf(sample.payload) }));
  let incomplete = chunks.filter((c) => c.chunk === null).length > summaries.length || summaries.some((s) => s.summary.omitted > 0);
  const bySeries = new Map();
  for (const c of chunks.filter((c) => c.chunk)) bySeries.set(c.chunk.series, [...(bySeries.get(c.chunk.series) ?? []), c]);
  const routes = [];
  for (const [series, all] of bySeries) {
    // A chunk index seen twice counts once; a gap in the indexes is a missing chunk.
    const parts = [...new Map(all.map((c) => [c.chunk.index, c])).values()].map((c) => all.find((first) => first.chunk.index === c.chunk.index))
      .sort((a, b) => a.chunk.index - b.chunk.index);
    const expected = summaries.find((s) => s.uuid === series)?.summary.chunks;
    const points = parts.flatMap((c) => c.chunk.points);
    incomplete ||= parts.some((c) => c.chunk.unreadable > 0) || (expected !== undefined && expected > parts.length)
      || parts.at(-1).chunk.index !== parts.length - 1;
    if (points.length > 0) routes.push(routeOf(parts[0].sample.startUs, Math.max(...parts.map((c) => c.sample.endUs)), points));
  }
  incomplete ||= summaries.some((s) => s.summary.chunks > 0 && !bySeries.has(s.uuid));
  return { routes: routes.sort((a, b) => a.startUs - b.startUs), incomplete };
}

/** DayRouteReader.Thin: within MAX_POINTS together, every route keeping an even share, first and last points kept. */
export function thin(routes) {
  const total = routes.reduce((sum, r) => sum + r.points.length, 0);
  if (total <= MAX_POINTS) return { routes, thinned: false };
  const stride = Math.floor((total + MAX_POINTS - 1) / MAX_POINTS);
  const keep = (r) => routeOf(r.startUs, r.endUs, r.points.filter((_, i) => i % stride === 0 || i === r.points.length - 1), r.activity, r.workoutSpan);
  return { routes: routes.map(keep), thinned: true };
}

/** DayRouteReader.WithWorkout: the route with the readable workout that overlaps it most; of equal ones the first. */
export function withWorkout(route, workouts) {
  let best = null;
  for (const w of workouts) {
    const kind = workoutKind(w.payload);
    const overlap = Math.min(w.endUs, route.endUs) - Math.max(w.startUs, route.startUs);
    if (kind !== null && overlap >= 0 && (best === null || overlap > best.overlap)) best = { w, kind, overlap };
  }
  return best === null ? route : routeOf(route.startUs, route.endUs, route.points, best.kind, { startUs: best.w.startUs, endUs: best.w.endUs });
}

/** WorkoutRoute.Path: "latitude,longitude" pairs separated by spaces, for the map's script. */
export const pathOf = (route) => route.points.map((p) => `${formatNumber(p.latitude)},${formatNumber(p.longitude)}`).join(" ");

/** WorkoutRoute.Label: the workout's kind and time, else "Workout route" and the route's own time, in the zone. */
export function labelOf(route, zone) {
  const { startUs, endUs } = route.workoutSpan ?? route;
  const clock = (us) => timeOfDay(clampMs(us), zone).slice(0, 5);
  return `${route.activity ?? "Workout route"}, ${clock(startUs)} to ${clock(endUs)}`;
}

/** DayRoutes: the routes of the day [fromUs, beforeUs) and whether some of their points are not here. */
export function dayRoutes(routes, incomplete, fromUs, beforeUs) {
  const covering = (us) => routes.findIndex((r) => covers(r, us));
  return {
    routes, incomplete, fromUs, beforeUs,
    inDay: (us) => us >= fromUs && us < beforeUs,
    /** The route that holds a phone point back, or -1; a workout's start or end point is never hidden. */
    holdingBack: (point) => (point.kind === "workoutStart" || point.kind === "workoutEnd" ? -1 : covering(point.atUs)),
  };
}

/** DayRoutes.Hidden: how many of the points each route's window hides. */
export function hiddenCounts(day, points) {
  const hidden = day.routes.map(() => 0);
  for (const at of points.map(day.holdingBack)) if (at >= 0) hidden[at]++;
  return hidden;
}

/**
 * DayRouteReader's choice of series: a route's summary and chunks all carry its start and end, so a series is the listed
 * records of one start and end. Those that end in the day or later, oldest first, at most MAX_SERIES; `more` past that.
 */
export function seriesOf(listed, fromUs) {
  const seen = new Map();
  for (const s of listed) {
    const key = `${s.startUs}/${s.endUs}`;
    if (s.endUs >= fromUs && !seen.has(key)) seen.set(key, { startUs: s.startUs, endUs: s.endUs });
  }
  const all = [...seen.values()].map((s, i) => [s, i]).sort(([a, i], [b, j]) => a.startUs - b.startUs || i - j).map(([s]) => s);
  return { series: all.slice(0, MAX_SERIES), more: all.length > MAX_SERIES };
}

/**
 * After reading, as the server's page did: each series assembled from its own records, the routes thinned and matched to
 * the workouts. `incomplete` says the listing or a series' reading left records out.
 */
export function buildDay({ series, samplesOf, workouts, fromUs, beforeUs, incomplete = false }) {
  const routes = [];
  for (const s of series) {
    const found = assemble(samplesOf(s).filter((sample) => sample.endUs === s.endUs));
    routes.push(...found.routes);
    incomplete ||= found.incomplete;
  }
  if (routes.length === 0) return dayRoutes([], incomplete, fromUs, beforeUs);
  const { routes: kept, thinned } = thin(routes);
  return dayRoutes(kept.map((r) => withWorkout(r, workouts)), incomplete || thinned, fromUs, beforeUs);
}
