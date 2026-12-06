// What the data page's columns show, as the server's page does it (Ui/Browsing in C#): PayloadSummary, SampleValue,
// CorrelationSummary, SeriesSummary, SampleTime and TypeNames. The shared fixture test/vectors/value-column.json keeps
// both the same. Every result is text, for textContent.
import { finite, formatNumber, isObject, JsonNumber, parseJson, text, whole } from "./numbers.js";

export const NO_NUMBER = "No number";
export const POINTS_HIDDEN = "Points are not shown here.";
export const SHOWN_CHARS = 200;
const MAX_UNIT_CHARS = 32;
const SYSTOLIC = "HKQuantityTypeIdentifierBloodPressureSystolic";
const DIASTOLIC = "HKQuantityTypeIdentifierBloodPressureDiastolic";

/** The value column: the number, else what a correlation or a series says, else "No number". */
export function valueText(payload) {
  const root = parseJson(payload);
  return attempt(sampleValue, root) ?? attempt(correlation, root) ?? attempt(series, root) ?? NO_NUMBER;
}

// Each summary gives up on a string .NET cannot read, as its C# twin does when GetString throws.
function attempt(summary, root) {
  try {
    return summary(root);
  } catch {
    return null;
  }
}

/** The stored-content column: hidden for points, else the text, shortened to 200 UTF-16 units without splitting a pair. */
export function contentText(payload) {
  const kind = attempt((root) => (isObject(root) ? text(root.kind) : null), parseJson(payload));
  if (kind === "series" || kind === "seriesChunk") return POINTS_HIDDEN;
  return payload.length > SHOWN_CHARS ? prefix(payload, SHOWN_CHARS) + " (shortened)" : payload;
}

export function prefix(text, length) {
  if (text.length <= length) return text;
  const high = text.charCodeAt(length - 1);
  const low = text.charCodeAt(length);
  const pair = length > 0 && high >= 0xd800 && high <= 0xdbff && low >= 0xdc00 && low <= 0xdfff;
  return text.slice(0, pair ? length - 1 : length);
}

/** SampleValue.Read: the payload's finite number and its unit ("" when missing or longer than 32), or null. */
export function sampleNumber(payload) {
  return attempt(numberOf, parseJson(payload));
}

function numberOf(root) {
  const number = isObject(root) ? finite(root.value) : null;
  if (number === null) return null;
  const unit = text(root.unit) ?? "";
  return { number, unit: unit.length <= MAX_UNIT_CHARS ? unit : "" };
}

function sampleValue(root) {
  const value = numberOf(root);
  return value === null ? null : formatNumber(value.number) + (value.unit ? ` ${value.unit}` : "");
}

function correlation(root) {
  if (!isObject(root) || text(root.kind) !== "correlation" || !Array.isArray(root.members) || root.members.length === 0) return null;
  const [systolic, diastolic] = [member(root.members, SYSTOLIC), member(root.members, DIASTOLIC)];
  if (systolic && diastolic) {
    const unit = systolic.unit.length === 0 || systolic.unit.length > MAX_UNIT_CHARS ? "" : ` ${systolic.unit}`;
    return `${formatNumber(systolic.number)}/${formatNumber(diastolic.number)}${unit}`;
  }
  const extra = whole(root.membersOmitted);
  const total = root.members.length + (extra !== null && extra > 0 && extra <= 2147483647 ? extra : 0);
  return `${total} ${total === 1 ? "member" : "members"}`;
}

function member(members, type) {
  for (const m of members) {
    const number = isObject(m) && text(m.type) === type ? finite(m.value) : null;
    if (number !== null) return { number, unit: text(m.unit) ?? "" };
  }
  return null;
}

function series(root) {
  if (!isObject(root)) return null;
  const kind = text(root.kind);
  if (kind === "series" && isObject(root.series)) {
    const [count, chunks, omitted] = ["count", "chunks", "omitted"].map((name) => nonNegative(root.series[name]));
    if (count === null || chunks === null) return null;
    const text = `${plural(count, "point")} in ${plural(chunks, "chunk")}`;
    return omitted !== null && omitted > 0 ? `${text}, ${omitted} left out` : text;
  }
  if (kind === "seriesChunk" && isObject(root.chunk)) {
    const index = nonNegative(root.chunk.index);
    if (index === null || !Array.isArray(root.chunk.points)) return null;
    return `chunk ${index + 1}: ${plural(root.chunk.points.length, "point")}`;
  }
  return null;
}

const nonNegative = (value) => {
  const number = whole(value);
  return number !== null && number >= 0 ? number : null;
};

const plural = (count, noun) => `${count} ${noun}${count === 1 ? "" : "s"}`;

// SampleTime.Text: UTC, clamped to years 1 to 9999 as .NET's DateTimeOffset is.
const EARLIEST_MS = -62135596800000;
const LATEST_MS = 253402300799999;

export function timeText(microseconds) {
  const ms = Math.min(Math.max(Math.floor(Number(microseconds) / 1000), EARLIEST_MS), LATEST_MS);
  const date = new Date(ms);
  const pad = (n, w = 2) => String(n).padStart(w, "0");
  return `${pad(date.getUTCFullYear(), 4)}-${pad(date.getUTCMonth() + 1)}-${pad(date.getUTCDate())} `
    + `${pad(date.getUTCHours())}:${pad(date.getUTCMinutes())}:${pad(date.getUTCSeconds())}`;
}

export { JsonNumber };
