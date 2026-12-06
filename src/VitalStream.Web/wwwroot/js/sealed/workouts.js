// A day's timeline with its workout routes, as WorkoutTimelineRows writes it: a "Workout started" row at each route's
// first point and a "Workout ended" row at its last, each on the day it falls in. Inside a route's window the route
// takes precedence: the phone's location points there leave the timeline, and the start row says how many of the day's
// points the map hides for it. A phone's own workout start or end event becomes its route's row. The shared fixture
// test/vectors/context-routes.json keeps this and the C# code the same.
import { pointOf, timelineRows } from "./context.js";
import { roundHalfEven } from "./numbers.js";
import { hiddenCounts, labelOf } from "./routes.js";
import { clampMs, timeOfDay } from "./zones.js";

export const START_STYLE = "workout-start";
export const END_STYLE = "workout-end";
/** Slack around a workout's window for its own start and end events, which are fixes of its route. */
const EVENT_SLACK_US = 60_000_000;

/**
 * WorkoutTimelineRows.Owner: the route a phone's workout start (or, with `end`, end) event at `us` belongs to: of the
 * routes whose window holds it, the one whose start (or end) is nearest; -1 for none.
 */
export function owner(routes, end, us) {
  let [best, gap] = [-1, Infinity];
  routes.forEach((route, i) => {
    const distance = Math.abs(us - (end ? route.lastUs : route.firstUs));
    const from = Math.min(route.window.startUs, route.firstUs) - EVENT_SLACK_US;
    const to = Math.max(route.window.endUs, route.lastUs) + EVENT_SLACK_US;
    if (us >= from && us <= to && distance < gap) [best, gap] = [i, distance];
  });
  return best;
}

function startDetail(route, zone, hidden) {
  const count = route.points.length;
  const text = `${labelOf(route, zone)}, ${count} route ${count === 1 ? "point" : "points"}`;
  return hidden === 0 ? text : `${text}; ${hidden} phone ${hidden === 1 ? "point" : "points"} hidden during the workout`;
}

function line(zone, us, title, detail, style) {
  const atMs = clampMs(us);
  return { atMs, atUs: us, time: timeOfDay(atMs, zone), title, detail, style, isPlace: false, fromRoute: true };
}

/** WorkoutTimelineRows.Of: the rows of `events` (in time order) with the routes of `day`; `points` are the day's. */
export function workoutRows(events, day, points, zone) {
  const routes = day.routes;
  const hidden = hiddenCounts(day, points);
  const kept = events.filter((e) => ((point) => point === null || day.holdingBack(point) < 0)(pointOf(e.payload, e.startUs)));
  const rows = timelineRows(kept, zone);
  const details = routes.map((r, i) => ({ start: startDetail(r, zone, hidden[i]), end: `after ${roundHalfEven((r.lastUs - r.firstUs) / 60_000_000)} min` }));
  rows.forEach((row, at) => {
    if (row.fromRoute || (row.style !== START_STYLE && row.style !== END_STYLE)) return;
    const i = owner(routes, row.style === END_STYLE, row.atMs * 1000);
    if (i >= 0) rows[at] = { ...row, detail: row.style === END_STYLE ? details[i].end : details[i].start, isPlace: false, fromRoute: true };
  });
  routes.forEach((route, i) => {
    const phoneHas = (kind) => points.some((p) => p.kind === kind && owner(routes, kind === "workoutEnd", p.atUs) === i);
    if (day.inDay(route.firstUs) && !phoneHas("workoutStart")) rows.push(line(zone, route.firstUs, "Workout started", details[i].start, START_STYLE));
    if (day.inDay(route.lastUs) && !phoneHas("workoutEnd")) rows.push(line(zone, route.lastUs, "Workout ended", details[i].end, END_STYLE));
  });
  // A stable sort: a row keeps its place among rows of the same time.
  return rows.map((row, i) => [row, i]).sort(([a, i], [b, j]) => a.atUs - b.atUs || i - j).map(([row]) => row);
}
