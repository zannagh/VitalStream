// The location page's texts, as the server's pages write them: ContextEventText (one line, the exact time and the
// position of a record), ContextEventLine (a timeline row) and ContextTimelineRows (track points of one session as one
// row). The shared fixture test/vectors/context-lines.json keeps this and the C# code the same. Text only, for textContent.
import { finite, formatFixed, isObject, JsonNumber, parseJson, roundHalfEven, text } from "./numbers.js";
import { clampMs, timeOfDay } from "./zones.js";

export const UNREADABLE = "Not readable";
const MAX_NAME = 64;
const KINDS = ["significantChange", "visitArrival", "visitDeparture", "wifiChange", "activity", "regionExit", "workoutStart", "workoutEnd"];
const SOURCES = {
  significantChange: "significant change", visitArrival: "arrived", visitDeparture: "left", wifiChange: "Wi-Fi changed",
  activity: "track point", regionExit: "left the area", workoutStart: "workout started", workoutEnd: "workout ended",
};
const TITLES = {
  significantChange: "Moved", visitArrival: "Arrived", visitDeparture: "Left", wifiChange: "Location at a Wi-Fi change",
  activity: "Track point", regionExit: "Left the area", workoutStart: "Workout started", workoutEnd: "Workout ended",
};
const DEVICE = { wifiConnected: "Wi-Fi connected", wifiDisconnected: "Wi-Fi disconnected", chargingStarted: "Charging started", chargingStopped: "Charging stopped" };
const STYLES = { workoutStart: "workout-start", workoutEnd: "workout-end" };
const SESSION_GAP_MS = 10 * 60_000;

// A summary that meets a string .NET cannot read gives up, as the C# code does since it catches that error.
function attempt(read, fallback) {
  try {
    return read();
  } catch {
    return fallback;
  }
}

// Text of a field, cut to 64 UTF-16 units and an ellipsis; null when it is not a string.
function name(element, field) {
  const value = text(element[field]);
  return value === null ? null : value.length <= MAX_NAME ? value : `${value.slice(0, MAX_NAME)}…`;
}

const objectAt = (root, key) => (isObject(root) && isObject(root[key]) ? root[key] : null);

// A whole number as .NET's TryGetInt64 takes it, also beyond 2^53 (then rounded, as times are clamped anyway).
function int64(value) {
  if (!(value instanceof JsonNumber) || !Number.isInteger(value.value)) return null;
  if (value.source === undefined) return Math.abs(value.value) < 2 ** 63 ? value.value : null;
  return /^-?\d+$/.test(value.source) && BigInt(value.source) >= -(2n ** 63n) && BigInt(value.source) < 2n ** 63n ? value.value : null;
}

/** ContextEventText.TimeOf: the exact time sealed in the record, in µs, or null. */
export function timeOf(payload) {
  if (payload === null) return null;
  const root = parseJson(payload);
  for (const key of ["location", "device"]) {
    const micros = int64(objectAt(root, key)?.timeMicros);
    if (micros !== null) return micros;
  }
  return null;
}

function position(location) {
  const [latitude, longitude] = [finite(location.latitude), finite(location.longitude)];
  return latitude !== null && longitude !== null && Math.abs(latitude) <= 90 && Math.abs(longitude) <= 180 ? { latitude, longitude } : null;
}

const accuracyOf = (location) => ((m) => (m !== null && m >= 0 && m < 1_000_000 ? m : null))(finite(location.accuracyMeters));
const speedOf = (location) => ((s) => (s !== null && s >= 0 && s < 1000 ? s : null))(finite(location.speed));
const activityOf = (location) => ((k) => (["walking", "running", "cycling", "driving"].includes(k) ? k : null))(name(location, "activityKind"));

/** LocationPoint.Motion: ", walking" and ", 1.2 m/s", each when known. */
const motion = (activity, speed) => (activity ? `, ${activity}` : "") + (speed !== null ? `, ${formatFixed(speed, 1, true)} m/s` : "");

const within = (meters) => (meters === null ? "" : `, within ${roundHalfEven(meters)} m`);

/** ContextEventText.PointOf: the position a location record holds, or null. `startUs` is the record's start. */
export function pointOf(payload, startUs) {
  if (payload === null) return null;
  return attempt(() => {
    const location = objectAt(parseJson(payload), "location");
    const at = location && position(location);
    if (!at) return null;
    const source = name(location, "source");
    return {
      atUs: timeOf(payload) ?? startUs, ...at, accuracy: accuracyOf(location), kind: KINDS.includes(source) ? source : "other",
      activity: activityOf(location), speed: speedOf(location),
    };
  }, null);
}

/** ContextEventText.Read: one line for a location or device record. */
export function eventText(payload) {
  if (payload === null) return UNREADABLE;
  return attempt(() => {
    const root = parseJson(payload);
    const location = objectAt(root, "location");
    if (location) {
      const at = position(location);
      if (!at) return UNREADABLE;
      const source = SOURCES[name(location, "source")] ?? "other";
      return `Location ${formatFixed(at.latitude, 5, true)}, ${formatFixed(at.longitude, 5, true)}${within(accuracyOf(location))} (${source}${motion(activityOf(location), speedOf(location))})`;
    }
    const device = objectAt(root, "device");
    return device ? deviceText(device) : UNREADABLE;
  }, UNREADABLE);
}

function deviceText(device) {
  const event = DEVICE[name(device, "event")];
  if (!event) return UNREADABLE;
  const network = name(device, "network");
  if (network === null) return event;
  return `${event}, ${device.networkIsName === true ? "network" : "network id"} ${network}`;
}

/** ContextEventLine.Of: { atMs, atUs, time, title, detail, style, isPlace } of a record in `zone`; atUs orders rows. */
export function eventLine({ payload, startUs }, zone) {
  const us = timeOf(payload) ?? startUs;
  const atMs = clampMs(us);
  const atUs = atMs === Math.floor(us / 1000) ? us : atMs * 1000;
  const time = timeOfDay(atMs, zone);
  const point = pointOf(payload, startUs);
  if (point) {
    const place = `${formatFixed(point.latitude, 5, true)}, ${formatFixed(point.longitude, 5, true)}${within(point.accuracy)}${motion(point.activity, point.speed)}`;
    const style = STYLES[point.kind] ?? point.kind;
    return { atMs, atUs, time, title: TITLES[point.kind] ?? "Location", detail: place, style, isPlace: true, point };
  }
  const line = eventText(payload);
  const comma = line.indexOf(", ");
  return { atMs, atUs, time, title: comma < 0 ? line : line.slice(0, comma), detail: comma < 0 ? "" : line.slice(comma + 2), style: "device", isPlace: false };
}

/**
 * ContextTimelineRows.Of: one row per event, but track points at most 10 minutes apart become one row per session,
 * standing where its first point was; a device event between them keeps its own row. `events` are in time order.
 */
export function timelineRows(events, zone) {
  const rows = [];
  let session = [];
  let at = -1;
  const close = () => {
    if (session.length > 0) rows[at] = collapse(session, zone);
    session = [];
  };
  for (const event of events) {
    const line = eventLine(event, zone);
    const point = line.style === "activity" ? line.point : null;
    const device = !line.isPlace;
    if (session.length > 0 && !device && (point === null || line.atMs - session.at(-1).line.atMs > SESSION_GAP_MS)) close();
    if (point === null) {
      rows.push(line);
      continue;
    }
    if (session.length === 0) {
      at = rows.length;
      rows.push(line);
    }
    session.push({ line, activity: point.activity });
  }
  close();
  return rows;
}

function collapse(session, zone) {
  if (session.length === 1) return session[0].line;
  const [first, last] = [session[0].line, session.at(-1).line];
  const counts = new Map();
  for (const { activity } of session) if (activity) counts.set(activity, (counts.get(activity) ?? 0) + 1);
  let activity = null;
  for (const [kind, count] of counts) if (activity === null || count > counts.get(activity)) activity = kind;
  const title = activity === null ? `Track, ${session.length} points` : `${activity[0].toUpperCase()}${activity.slice(1)}, ${session.length} track points`;
  return { atMs: first.atMs, atUs: first.atUs, time: first.time, title, detail: `${first.time} to ${last.time}`, style: "track", isPlace: false };
}

export { timeOfDay };
export const exactTime = (atMs, zone) => timeOfDay(atMs, zone, true);
