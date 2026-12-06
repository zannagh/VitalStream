// One day of the location page, read through the browser reader: the location and device records of the types this
// browser may read, and the day's workout routes as the server's DayRouteReader reads them (a listing from a day before,
// each series whole when the listing was cut, the workouts for their labels). Records are opened in the reader's Worker;
// this keeps their text only for the page.
import { pointOf, timeOf } from "./context.js";
import { buildDay, dayRoutes, LEAD_US, MAX_LISTED, MAX_WORKOUTS, ROUTE_TYPE, seriesOf, withWorkout, WORKOUT_TYPE } from "./routes.js";

/** The location types, positions first, as the server's page reads them. */
export const LOCATION_TYPES = ["VitalStreamContextVisit", "VitalStreamContextWorkout", "VitalStreamContextLocation", "VitalStreamContextTrack"];
export const TYPES = [...LOCATION_TYPES, "VitalStreamContextWifi", "VitalStreamContextCharging"];
/** The most records of one type and day the page reads, as the server's map (10 pages of 200). */
export const MAX_RECORDS = 2000;
/** The records of one series read whole, as the server's SampleBrowser.MaxWholeRows. */
const MAX_WHOLE = 65;
/** The most route records listed before the newest MAX_LISTED are kept; far more than two days of routes hold. */
const MAX_LISTING = 5000;
const decoder = new TextDecoder("utf-8", { fatal: true });

/** One opened record as the texts take it: its payload as text (null when it did not open), times, type and uuid. */
export function eventOf(opened) {
  if (opened.status === "deleted" || !opened.record) return null;
  let payload = null;
  try {
    payload = opened.status === "opened" && opened.payload ? decoder.decode(opened.payload) : null;
  } catch {
    payload = null;
  }
  const record = opened.record;
  return { payload, startUs: record.startUs, endUs: record.endUs ?? record.startUs, type: record.type, uuid: String(record.uuid ?? "") };
}

async function readType(reader, type, fromUs, beforeUs, max) {
  const part = await reader.readAll(type, fromUs, beforeUs, max);
  return { events: part.records.map(eventOf).filter(Boolean), more: part.more };
}

/** The day's routes, or none when this browser may not read them. */
export async function readRoutes(reader, { fromUs, beforeUs }, readable) {
  if (!readable.includes(ROUTE_TYPE)) return dayRoutes([], false, fromUs, beforeUs);
  // The server lists newest first (then by uuid) and keeps MAX_LISTED; the sealed pages come oldest first, so the whole
  // listing is read, ordered and cut the same way.
  const read = await readType(reader, ROUTE_TYPE, fromUs - LEAD_US, beforeUs, MAX_LISTING);
  const newestFirst = read.events.sort((a, b) => b.startUs - a.startUs || (a.uuid < b.uuid ? -1 : a.uuid > b.uuid ? 1 : 0));
  const listing = { events: newestFirst.slice(0, MAX_LISTED), more: read.more || newestFirst.length > MAX_LISTED };
  const { series, more } = seriesOf(listing.events, fromUs);
  let incomplete = listing.more || more;
  const whole = new Map();
  if (listing.more) {
    // A cut listing may hold part of a series: each is read whole, as the server does.
    for (const s of series) {
      const part = await readType(reader, ROUTE_TYPE, s.startUs, s.startUs + 1, MAX_WHOLE);
      whole.set(s.startUs, part.events);
      incomplete ||= part.more;
    }
  }
  const samplesOf = (s) => whole.get(s.startUs) ?? listing.events.filter((e) => e.startUs === s.startUs);
  const day = buildDay({ series, samplesOf, workouts: [], fromUs, beforeUs, incomplete });
  if (day.routes.length === 0 || !readable.includes(WORKOUT_TYPE)) return day;
  const first = Math.min(...day.routes.map((r) => r.startUs));
  const workouts = (await readType(reader, WORKOUT_TYPE, first - LEAD_US, beforeUs, MAX_WORKOUTS)).events;
  return dayRoutes(day.routes.map((r) => withWorkout(r, workouts)), day.incomplete, fromUs, beforeUs);
}

/** The day's events in time order, their location points, how many could not be read, and the routes. */
export async function readDay(reader, range, readable) {
  const events = [];
  let more = false;
  for (const type of TYPES.filter((t) => readable.includes(t))) {
    const part = await readType(reader, type, range.fromUs, range.beforeUs, MAX_RECORDS);
    more ||= part.more;
    events.push(...part.events);
  }
  events.sort((a, b) => (timeOf(a.payload) ?? a.startUs) - (timeOf(b.payload) ?? b.startUs));
  const located = events.filter((e) => LOCATION_TYPES.includes(e.type));
  const points = located.map((e) => pointOf(e.payload, e.startUs)).filter(Boolean).sort((a, b) => a.atUs - b.atUs);
  const routes = await readRoutes(reader, range, readable);
  return { events, points, unreadable: located.length - points.length, more, routes };
}
