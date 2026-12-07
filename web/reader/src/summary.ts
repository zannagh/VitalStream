// Hourly summaries the phone seals for long chart ranges (docs/web-reading.md, W8). One record per quantity type and
// UTC day, of its group's type VitalStreamSummary<Group>, starting at that day's midnight and ending at the next; its
// payload is
//   {"hourlySummary":{"hours":[[hourStartUs,count,min,max,mean],…],"type":"HKQuantityTypeIdentifier…","unit":"…"},
//    "kind":"hourlySummary"}
// with one entry per UTC hour in which samples start (a sample counts in the hour it starts), in time order. The phone
// writes a day once it is 48 hours old and never again, so data that reached it later is not in it. Should two records
// hold the same type and day, the one with the lowest uuid is drawn and the other counted. The shared fixture test/vectors/vs1/hourly-summary.json holds the
// exact texts the phone writes and the reading rules below; anything off makes the whole record unreadable.
import type { OpenedRecord } from "../../../clients/typescript/src/records/types.js";
import { TYPE_GROUPS } from "../../../clients/typescript/src/generated/typeGroups.js";
import { BUCKETS, type SeriesAnswer, type SeriesEntry, type SeriesQuery } from "./series.js";

export const HOUR_US = 3_600_000_000;
export const DAY_US = 24 * HOUR_US;
const QUANTITY_PREFIX = "HKQuantityTypeIdentifier";
const decoder = new TextDecoder("utf-8", { fatal: true });

/** One hour of a summary, or one raw sample as an hour of one: a weighted part of a bucket. */
export interface HourPart { startUs: number; count: number; min: number; max: number; mean: number }

/** What a summary record gave for the charted type: its hours, or that it could not be read. */
export interface SummaryEntry { kind: "summary"; startUs: number; uuid: string; unit: string; hours: HourPart[] }

/** The summary type that holds a quantity type's hours (its group's); null for any other type. */
export function summaryType(type: string): string | null {
  const group = type.startsWith(QUANTITY_PREFIX) ? TYPE_GROUPS[type] : undefined;
  return group === undefined ? null : `VitalStreamSummary${group[0]!.toUpperCase()}${group.slice(1)}`;
}

const isHour = (n: unknown): n is number => Number.isSafeInteger(n) && (n as number) % HOUR_US === 0;

/**
 * The hours of a summary payload, as text, for a record of `recordType` spanning [startUs, endUs); null when it is not a
 * readable summary: a record that does not start at midnight UTC or does not last exactly a day, an inner type that is
 * not a quantity type of the record's group, anything other than the published shape, an hour outside the record or out
 * of order, a count below 1, or min, mean and max not finite and in that order.
 */
export function readSummary(text: string, recordType: string, startUs: number, endUs: number): { type: string; unit: string; hours: HourPart[] } | null {
  if (!Number.isSafeInteger(startUs) || ((startUs % DAY_US) + DAY_US) % DAY_US !== 0 || endUs - startUs !== DAY_US) return null;
  let root: unknown;
  try {
    root = JSON.parse(text);
  } catch {
    return null;
  }
  const body = (root as { kind?: unknown; hourlySummary?: unknown } | null)?.kind === "hourlySummary" ? (root as { hourlySummary: unknown }).hourlySummary : null;
  const { type, unit, hours } = (typeof body === "object" && body !== null ? body : {}) as { type?: unknown; unit?: unknown; hours?: unknown };
  if (typeof type !== "string" || typeof unit !== "string" || !Array.isArray(hours)) return null;
  if (summaryType(type) !== recordType) return null;
  const parts: HourPart[] = [];
  for (const hour of hours) {
    if (!Array.isArray(hour) || hour.length !== 5 || !hour.every((n) => typeof n === "number" && Number.isFinite(n))) return null;
    const [at, count, min, max, mean] = hour as number[] as [number, number, number, number, number];
    const after = parts.at(-1)?.startUs ?? startUs - HOUR_US;
    if (!isHour(at) || at < startUs || at >= endUs || at <= after || !Number.isSafeInteger(count) || count < 1 || !(min <= mean && mean <= max)) return null;
    parts.push({ startUs: at, count, min, max, mean });
  }
  return { type, unit, hours: parts };
}

/** The entry of one opened summary record for the charted type; null for a deletion or another type's summary. */
export function summaryEntryOf(opened: OpenedRecord, type: string): SummaryEntry | SeriesEntry | null {
  const record = opened.record;
  if (opened.status === "deleted" || !record) return null;
  const base = { startUs: record.startUs ?? 0, endUs: record.endUs ?? 0, uuid: String(record.uuid ?? ""), number: 0, unit: "" };
  if (opened.status !== "opened" || !opened.payload) return { ...base, kind: opened.status === "unavailable" ? "tooLarge" : "unreadable" };
  let read: ReturnType<typeof readSummary> = null;
  try {
    read = readSummary(decoder.decode(opened.payload), String(record.type ?? ""), base.startUs, base.endUs);
  } catch {
    read = null;
  }
  if (read === null) return { ...base, kind: "unreadable" };
  return read.type === type ? { kind: "summary", startUs: base.startUs, uuid: base.uuid, unit: read.unit, hours: read.hours } : null;
}

/** The bucket width for [fromUs, beforeUs): at most BUCKETS buckets, whole hours, at least one. */
export function summaryWidth(fromUs: number, beforeUs: number): number {
  return Math.max(1, Math.ceil((beforeUs - fromUs) / BUCKETS / HOUR_US)) * HOUR_US;
}

/** Hours and raw samples in buckets of `width` from the hour of `fromUs`; the mean weighs each part by its count. */
export function mergeParts(parts: HourPart[], width: number, fromUs: number): SeriesAnswer["buckets"] {
  const floor = Math.floor(fromUs / HOUR_US) * HOUR_US;
  const buckets: SeriesAnswer["buckets"] = [];
  for (const part of [...parts].sort((a, b) => a.startUs - b.startUs)) {
    const start = floor + Math.floor((Math.max(part.startUs, floor) - floor) / width) * width;
    const last = buckets.at(-1);
    if (!last || last.startUs !== start) {
      buckets.push({ startUs: start, count: part.count, min: part.min, max: part.max, mean: part.mean });
      continue;
    }
    const count = last.count + part.count;
    Object.assign(last, { count, min: Math.min(last.min, part.min), max: Math.max(last.max, part.max), mean: last.mean * (last.count / count) + part.mean * (part.count / count) });
  }
  return buckets;
}

// One summary per day: of two for the same type and day, the one with the lowest uuid; the others' samples counted.
function oneEachDay(summaries: SummaryEntry[], omitted: { duplicate: number }): SummaryEntry[] {
  const kept = new Map<number, SummaryEntry>();
  for (const day of [...summaries].sort((a, b) => (a.uuid < b.uuid ? -1 : a.uuid > b.uuid ? 1 : 0))) {
    if (!kept.has(day.startUs)) kept.set(day.startUs, day);
    else omitted.duplicate += day.hours.reduce((sum, h) => sum + h.count, 0);
  }
  return [...kept.values()].sort((a, b) => b.startUs - a.startUs);
}

/**
 * A long range's series: summary hours before `summaryBeforeUs`, raw samples from it on, in one unit (the newest raw
 * sample's, else the newest summary's). Raw samples in another unit count as otherUnit; summary hours in another unit
 * as summaryUnit, so the chart can say the unit changed over the year.
 */
export function buildSummarySeries(entries: (SeriesEntry | SummaryEntry)[], query: SeriesQuery, summaryBeforeUs: number): SeriesAnswer {
  const omitted = { unreadable: 0, tooLarge: 0, noNumber: 0, otherUnit: 0, duplicate: 0, summaryUnit: 0 };
  const raw = entries.filter((e): e is SeriesEntry => e.kind !== "summary").sort((a, b) => b.startUs - a.startUs);
  const days = oneEachDay(entries.filter((e): e is SummaryEntry => e.kind === "summary"), omitted);
  const unit = raw.find((e) => e.kind === "point")?.unit ?? days[0]?.unit ?? "";
  const parts: HourPart[] = [];
  let rows = 0;
  for (const entry of raw) {
    rows++;
    if (entry.kind !== "point") omitted[entry.kind]++;
    else if (entry.unit !== unit) omitted.otherUnit++;
    else if (entry.startUs >= summaryBeforeUs && entry.startUs < query.beforeUs) parts.push({ startUs: entry.startUs, count: 1, min: entry.number, max: entry.number, mean: entry.number });
  }
  for (const day of days) {
    for (const hour of day.hours.filter((h) => h.startUs >= Math.floor(query.fromUs / HOUR_US) * HOUR_US && h.startUs < summaryBeforeUs)) {
      rows += hour.count;
      if (day.unit === unit) parts.push(hour);
      else omitted.summaryUnit += hour.count;
    }
  }
  const width = summaryWidth(query.fromUs, query.beforeUs);
  return {
    mode: "buckets", fromUs: query.fromUs, beforeUs: query.beforeUs, unit, category: false, rows, points: [],
    buckets: mergeParts(parts, width, query.fromUs), bucketUs: width, omitted, limit: null, coveredFromUs: null, startedBefore: 0,
    summaryBeforeUs,
  };
}
