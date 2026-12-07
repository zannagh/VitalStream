// A chart's series from opened records, as the server's /account/data/series answers for passphrase accounts
// (SeriesCollector, SeriesBucketing, SeriesView): every number as a point up to 3,000, else at most 600 buckets of
// minimum, maximum and mean. It runs in the Worker, so the page gets buckets rather than every value of a long range.
import type { OpenedRecord } from "../../../clients/typescript/src/records/types.js";
// @ts-expect-error The data page's value reader is plain JavaScript, checked against test/vectors/value-column.json.
import { sampleNumber } from "../../../src/VitalStream.Web/wwwroot/js/sealed/format.js";

export const MAX_RAW_POINTS = 3000;
export const BUCKETS = 600;
const CATEGORY_PREFIX = "HKCategoryTypeIdentifier";

export interface SeriesQuery {
  type: string;
  fromUs: number;
  beforeUs: number;
}

interface Point { startUs: number; endUs: number; value: number }
interface Bucket { startUs: number; count: number; min: number; max: number; mean: number }

export interface SeriesAnswer {
  mode: "raw" | "buckets";
  fromUs: number;
  beforeUs: number;
  unit: string;
  category: boolean;
  rows: number;
  points: Point[];
  buckets: Bucket[];
  bucketUs: number;
  /** Raw samples left out by reason; with summaries also duplicate days and hours summed up in another unit. */
  omitted: { unreadable: number; tooLarge: number; noNumber: number; otherUnit: number; duplicate?: number; summaryUnit?: number };
  limit: null;
  coveredFromUs: null;
  startedBefore: number;
  /** Where the phone's hourly summaries end and raw samples begin, for a range longer than 31 days (summary.ts). */
  summaryBeforeUs?: number;
}

const decoder = new TextDecoder("utf-8", { fatal: true });

/** What a series keeps of one record: its place in the server's order and its number, or why it has none. */
export interface SeriesEntry {
  startUs: number;
  endUs: number;
  uuid: string;
  kind: "point" | "unreadable" | "tooLarge" | "noNumber";
  number: number;
  unit: string;
}

/** The entry of one opened record; null for a deletion. The Worker keeps these, not the records, while pages come in. */
export function entryOf(opened: OpenedRecord): SeriesEntry | null {
  const record = opened.record;
  if (opened.status === "deleted" || !record) return null;
  const base = { startUs: record.startUs ?? 0, endUs: record.endUs ?? 0, uuid: String(record.uuid ?? ""), number: 0, unit: "" };
  if (opened.status === "unavailable") return { ...base, kind: "tooLarge" };
  const value = numberOf(opened);
  if (value === "unreadable") return { ...base, kind: "unreadable" };
  return value === null ? { ...base, kind: "noNumber" } : { ...base, kind: "point", number: value.number, unit: value.unit };
}

/**
 * The series of `entries` (any order), read in the server's order: newest start first, then by uuid. The newest number's
 * unit is the series' unit; others are counted, not mixed.
 */
export function buildSeries(entries: SeriesEntry[], query: SeriesQuery): SeriesAnswer {
  const omitted = { unreadable: 0, tooLarge: 0, noNumber: 0, otherUnit: 0 };
  const ordered = [...entries].sort((a, b) => b.startUs - a.startUs || (a.uuid < b.uuid ? -1 : a.uuid > b.uuid ? 1 : 0));
  let unit: string | null = null;
  const newestFirst: Point[] = [];
  for (const entry of ordered) {
    if (entry.kind !== "point") omitted[entry.kind]++;
    else if (unit !== null && unit !== entry.unit) omitted.otherUnit++;
    else {
      unit = entry.unit;
      newestFirst.push({ startUs: entry.startUs, endUs: entry.endUs, value: entry.number });
    }
  }
  const points = newestFirst.reverse();
  const bucketed = points.length > MAX_RAW_POINTS;
  const width = bucketed ? bucketWidth(points, query.fromUs) : 0;
  return {
    mode: bucketed ? "buckets" : "raw", fromUs: query.fromUs, beforeUs: query.beforeUs, unit: unit ?? "",
    category: query.type.startsWith(CATEGORY_PREFIX), rows: ordered.length,
    points: bucketed ? [] : points, buckets: bucketed ? bucketsOf(points, width, query.fromUs) : [], bucketUs: width,
    omitted, limit: null, coveredFromUs: null, startedBefore: points.filter((p) => p.startUs < query.fromUs).length,
  };
}

function numberOf(opened: OpenedRecord): { number: number; unit: string } | null | "unreadable" {
  if (opened.status !== "opened" || !opened.payload) return "unreadable";
  let text: string;
  try {
    text = decoder.decode(opened.payload);
  } catch {
    return "unreadable";
  }
  return sampleNumber(text) as { number: number; unit: string } | null;
}

/** SeriesBucketing.Width: spreads the points (oldest first) over at most 600 buckets; earlier starts count as at the floor. */
export function bucketWidth(points: Point[], floorUs: number): number {
  const first = Math.max(points[0]?.startUs ?? 0, floorUs);
  const last = Math.max(points.at(-1)?.startUs ?? 0, floorUs);
  return Math.floor((last - first + 1 + BUCKETS - 1) / BUCKETS);
}

/** SeriesBucketing.Of: each point in exactly one bucket; the mean stays finite however far apart the numbers are. */
export function bucketsOf(points: Point[], width: number, floorUs: number): Bucket[] {
  const buckets: Bucket[] = [];
  const first = Math.max(points[0]?.startUs ?? 0, floorUs);
  for (const point of points) {
    const start = first + Math.floor((Math.max(point.startUs, floorUs) - first) / width) * width;
    const last = buckets.at(-1);
    if (!last || last.startUs !== start) {
      buckets.push({ startUs: start, count: 1, min: point.value, max: point.value, mean: point.value });
      continue;
    }
    const count = last.count + 1;
    Object.assign(last, { count, min: Math.min(last.min, point.value), max: Math.max(last.max, point.value), mean: last.mean * (last.count / count) + point.value / count });
  }
  return buckets;
}
