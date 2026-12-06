// DayZone of the server's pages, in the browser: a page's days and times are in one IANA zone (the browser's own here),
// a time of day that comes twice when the clocks go back carries its offset, and a day runs from its first moment to the
// next day's. The shared fixture test/vectors/context-lines.json keeps this and the C# code the same.

const US_PER_MS = 1000;
const MS_PER_DAY = 86_400_000;
const EARLIEST_MS = -62135596800000;
const LATEST_MS = 253402300799999;

const formats = new Map();

function format(zone) {
  if (!formats.has(zone)) {
    formats.set(zone, new Intl.DateTimeFormat("en-US", {
      timeZone: zone, hourCycle: "h23", year: "numeric", month: "2-digit", day: "2-digit", hour: "2-digit", minute: "2-digit", second: "2-digit",
    }));
  }
  return formats.get(zone);
}

// Date.UTC, also for the years 0 to 99, which Date.UTC takes as 1900 to 1999.
function utc(year, month, day, hour, minute, second) {
  const date = new Date(0);
  date.setUTCFullYear(year, month - 1, day);
  date.setUTCHours(hour, minute, second, 0);
  return date.getTime();
}

/** The browser's zone, or UTC when it names none. */
export const browserZone = () => Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";

/** The wall clock of a moment (ms) in a zone, as numbers. */
export function wall(ms, zone) {
  const parts = Object.fromEntries(format(zone).formatToParts(new Date(ms)).filter((p) => p.type !== "literal").map((p) => [p.type, Number(p.value)]));
  return { year: parts.year, month: parts.month, day: parts.day, hour: parts.hour, minute: parts.minute, second: parts.second };
}

/** The zone's offset from UTC at a moment, in ms. */
export function offsetAt(ms, zone) {
  const w = wall(ms, zone);
  const asUtc = utc(w.year, w.month, w.day, w.hour, w.minute, w.second);
  return asUtc - (ms - (((ms % 1000) + 1000) % 1000));
}

const pad = (n, width = 2) => String(n).padStart(width, "0");
const wallKey = (w) => `${pad(w.year, 4)}-${pad(w.month)}-${pad(w.day)} ${pad(w.hour)}:${pad(w.minute)}:${pad(w.second)}`;

/** The offset written after a time of day that comes twice on its day (" +02:00"), else "". */
export function repeated(ms, zone) {
  const here = wallKey(wall(ms, zone));
  const own = offsetAt(ms, zone);
  for (const other of [offsetAt(ms - MS_PER_DAY / 2, zone), offsetAt(ms + MS_PER_DAY / 2, zone)]) {
    const shift = own - other;
    if (shift !== 0 && wallKey(wall(ms + shift, zone)) === here) return ` ${offsetText(own)}`;
  }
  return "";
}

function offsetText(ms) {
  const minutes = Math.round(Math.abs(ms) / 60000);
  return `${ms < 0 ? "-" : "+"}${pad(Math.floor(minutes / 60))}:${pad(minutes % 60)}`;
}

/** A time in µs as ms, clamped to the years .NET's DateTimeOffset holds. */
export const clampMs = (us) => Math.min(Math.max(Math.floor(Number(us) / US_PER_MS), EARLIEST_MS), LATEST_MS);

/** DayZone.Text: "yyyy-MM-dd HH:mm:ss", and the offset when the time comes twice. */
export function zoneText(us, zone) {
  const ms = clampMs(us);
  return wallKey(wall(ms, zone)) + repeated(ms, zone);
}

/** The time of day ("HH:mm" or "HH:mm:ss") with the offset when it comes twice. */
export function timeOfDay(ms, zone, seconds = false) {
  const w = wall(ms, zone);
  return `${pad(w.hour)}:${pad(w.minute)}${seconds ? `:${pad(w.second)}` : ""}${repeated(ms, zone)}`;
}

/** DayZone.Day: the day ("yyyy-MM-dd") a moment falls on in the zone. */
export function dayOf(us, zone) {
  return zoneText(us, zone).slice(0, 10);
}

/**
 * DayZone.TryRange: the day's first moment and the next day's, in µs (null for the open end of 9999-12-31); null when
 * the text is not a day. Where midnight
 * comes twice the day starts at the earlier one; where the clocks jump over it, at the moment of the jump.
 */
export function dayRange(day, zone) {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(day ?? "")) return null;
  const midnight = Date.parse(`${day}T00:00:00Z`);
  if (!Number.isFinite(midnight) || new Date(midnight).toISOString().slice(0, 10) !== day) return null;
  // The last day .NET holds has no next one: its end is open (null), as the server's long.MaxValue.
  const beforeUs = day === "9999-12-31" ? null : startOf(midnight + MS_PER_DAY, zone) * US_PER_MS;
  return { fromUs: startOf(midnight, zone) * US_PER_MS, beforeUs };
}

// As DayZone.StartOf: the offsets a day before and after are the only two midnight can have.
function startOf(midnight, zone) {
  const candidates = [midnight - offsetAt(midnight - MS_PER_DAY, zone), midnight - offsetAt(midnight + MS_PER_DAY, zone)]
    .map((c) => Math.min(Math.max(c, EARLIEST_MS), LATEST_MS));
  const local = (ms) => ((w) => utc(w.year, w.month, w.day, w.hour, w.minute, w.second))(wall(ms, zone));
  const real = candidates.filter((c) => local(c) === midnight);
  return real.length > 0 ? Math.min(...real) : candidates[0];
}
