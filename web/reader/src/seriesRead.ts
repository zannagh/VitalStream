// A chart's read of one type over a range: pages go to the Worker as they arrive, which sums them up at the end.
// Up to 31 days: every sample. Longer, for a quantity type: the newest 31 days of the range as samples (from a whole
// hour), and before that the phone's hourly summaries of the type's group, read 31 days at a time.
import type { FromWorker, ToWorker } from "./protocol.js";
import { rangePages } from "./rangePages.js";
import type { SealedCache } from "./sealedCache.js";
import type { SeriesAnswer, SeriesQuery } from "./series.js";
import { DAY_US, HOUR_US, summaryType } from "./summary.js";

/** A chart range holds more samples than the browser reads at once; a shorter range is asked for. */
export class SeriesTooLargeError extends Error {
  override name = "SeriesTooLargeError";
}

/** The most samples one chart range reads: about a month of heart rate. */
export const MAX_SERIES_ROWS = 50_000;
/** The most summary records one long chart reads: a year of 50 types of one group. */
export const MAX_SUMMARY_RECORDS = 20_000;
/** The longest range the server lets one sample read span, and the raw part of a longer chart: 31 days. */
export const MAX_RANGE_US = 31 * DAY_US;

type SeriesMessage = Extract<ToWorker, { op: "seriesPage" | "seriesEnd" }>;
type WithoutId<T> = T extends unknown ? Omit<T, "id"> : never;

/** What a series read needs of the reader. */
export interface SeriesSource {
  json: (path: string) => Promise<unknown>;
  ready: () => Promise<SealedCache | null>;
  call: (message: WithoutId<SeriesMessage>) => Promise<Extract<FromWorker, { ok: true }>>;
}

interface Read {
  source: SeriesSource;
  cache: SealedCache | null;
  read: number;
  query: SeriesQuery;
  /** Where the samples begin; summaries cover what is before. */
  cut: number;
  signal: AbortSignal | undefined;
}

export async function readSeries(source: SeriesSource, read: number, query: SeriesQuery, signal?: AbortSignal): Promise<SeriesAnswer> {
  const cache = await source.ready();
  const summaries = summaryType(query.type);
  const long = query.beforeUs - query.fromUs > MAX_RANGE_US;
  if (long && summaries === null) throw new RangeError("Only quantity types are summed up past 31 days.");
  const cut = long ? Math.ceil((query.beforeUs - MAX_RANGE_US) / HOUR_US) * HOUR_US : query.fromUs;
  const context: Read = { source, cache, read, query, cut, signal };
  await sendSamples(context);
  if (long && summaries !== null) await sendSummaries(context, summaries);
  const end = long ? { op: "seriesEnd" as const, read, query, summaryBeforeUs: cut } : { op: "seriesEnd" as const, read, query };
  const answer = (await source.call(end)).series;
  if (!answer) throw new Error("The Worker gave no series.");
  return answer;
}

async function sendSamples({ source, cache, read, query, cut, signal }: Read): Promise<void> {
  let rows = 0;
  signal?.throwIfAborted();
  for await (const page of rangePages(source.json, cache, query.type, cut, query.beforeUs)) {
    rows += page.records?.length ?? 0;
    if (rows > MAX_SERIES_ROWS) throw new SeriesTooLargeError("The range holds too many samples.");
    signal?.throwIfAborted();
    await source.call({ op: "seriesPage", read, page });
    signal?.throwIfAborted();
  }
}

async function sendSummaries({ source, cache, read, query, cut, signal }: Read, summaries: string): Promise<void> {
  let summaryRows = 0;
  for (let from = Math.floor(query.fromUs / DAY_US) * DAY_US; from < cut; from += MAX_RANGE_US) {
    for await (const page of rangePages(source.json, cache, summaries, from, Math.min(from + MAX_RANGE_US, cut))) {
      summaryRows += page.records?.length ?? 0;
      if (summaryRows > MAX_SUMMARY_RECORDS) throw new SeriesTooLargeError("The range holds too many summaries.");
      signal?.throwIfAborted();
      await source.call({ op: "seriesPage", read, page, summaryOf: query.type });
    }
  }
  signal?.throwIfAborted();
}
