// The page's side of a browser reader: signed reads go out, sealed answers go to the Worker, opened records come back.
// The page never holds a group key. close() ends the Worker; the lock broadcast and leaving the page call it. The code for a
// sealed cache (rangePages.ts) runs only with a store in ReaderEnv.cache; no page passes one yet (docs/web-reading.md).
import { fromBase64 } from "../../../clients/typescript/src/crypto/bytes.js";
import type { OpenedRecord } from "../../../clients/typescript/src/records/types.js";
import type { CacheStore } from "./cacheStore.js";
import type { FromWorker, ToWorker } from "./protocol.js";
import { rangePages, syncCache } from "./rangePages.js";
import { ReadFailedError } from "./readFailedError.js";
import { forgetGrant, type ReaderStore } from "./readerStore.js";
import { SealedCache } from "./sealedCache.js";
import type { SeriesAnswer, SeriesQuery } from "./series.js";
import { DAY_US, HOUR_US, summaryType } from "./summary.js";
import { type SignedFetchEnv, SignedFetcher } from "./signedFetch.js";

export { ReadFailedError } from "./readFailedError.js";

export interface WorkerLike {
  postMessage(message: ToWorker): void;
  onmessage: ((event: { data: FromWorker }) => void) | null;
  terminate(): void;
}

export interface ReaderEnv extends SignedFetchEnv {
  store: ReaderStore;
  makeWorker: () => WorkerLike;
  /** Where a sealed cache is kept; without one this browser never keeps one. */
  cache?: CacheStore;
}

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

/** The server could not be told to stop the reader; this browser forgot its key anyway. The devices page can stop it. */
export class ForgetFailedError extends Error {
  override name = "ForgetFailedError";
}

/** The grant is no longer in force, or the Worker dropped its keys: the page asks the owner to approve again. */
export class ReaderClosedError extends Error {
  override name = "ReaderClosedError";
}

type WorkerAnswer = Extract<FromWorker, { ok: true }>;

export class BrowserReader {
  #nextId = 1;
  #nextRead = 1;
  /** The groups the signed grant opens, as the Worker checked it (not as the server says). */
  groups: readonly string[] = [];
  identityWords: readonly string[] = [];
  /** Whether the owner lets this browser keep a sealed cache, as the server says. */
  cacheOn = false;
  #cache: SealedCache | null = null;
  #synced: Promise<void> | null = null;
  #worker: WorkerLike | null;
  readonly #waiting = new Map<number, { resolve: (message: WorkerAnswer) => void; reject: (error: Error) => void }>();

  private constructor(
    private readonly env: ReaderEnv, private readonly fetcher: SignedFetcher, readonly userId: string, readonly grantId: string, worker: WorkerLike,
  ) {
    this.#worker = worker;
    worker.onmessage = (event) => this.#receive(event.data);
  }

  /**
   * The reader this browser holds for the signed-in account, its grant opened in a new Worker; null when it holds none.
   * A grant the server marks to forget (no longer known, not in force, not this browser's) is forgotten here too, so the
   * page asks again.
   */
  static async start(env: ReaderEnv, userId: string): Promise<BrowserReader | null> {
    const stored = await env.store.load(userId);
    if (!stored?.grantId) return null;
    const reader = new BrowserReader(env, new SignedFetcher(env, stored.authKey, stored.grantId), userId, stored.grantId, env.makeWorker());
    try {
      const view = (await reader.json("/account/sealed/grant")) as { grant: string; manifest: string; cache?: unknown };
      const opened = await reader.#checkGrant(userId, fromBase64(view.grant), fromBase64(view.manifest));
      reader.groups = opened.groups ?? [];
      reader.identityWords = opened.identityWords ?? [];
      await reader.#useCache(view.cache === true);
      return reader;
    } catch (error) {
      reader.close();
      throw error;
    }
  }

  async #checkGrant(userId: string, grant: Uint8Array, manifest: Uint8Array): Promise<WorkerAnswer> {
    try {
      return await this.#call({ op: "open", userId, grant, manifest });
    } catch (error) {
      if (!(error instanceof ReaderClosedError)) throw error;
      const refused = new Error("The browser approval could not be verified.");
      refused.name = "GrantRejectedError";
      throw refused;
    }
  }

  /**
   * Every record of one type over [fromUs, toUs), page by page, opened in the Worker; `more` when there were more than
   * `max` and the rest was left out.
   */
  async readAll(type: string, fromUs: number, toUs: number, max: number): Promise<{ records: OpenedRecord[]; more: boolean }> {
    const records: OpenedRecord[] = [];
    for await (const page of rangePages((path) => this.json(path), await this.#ready(), type, fromUs, toUs)) {
      records.push(...(await this.#call({ op: "page", page })).records);
      if (records.length > max) return { records: records.slice(0, max), more: true };
    }
    return { records, more: false };
  }

  /** A sealed page (`/account/sealed/samples…`), opened in the Worker. */
  async read(path: string): Promise<OpenedRecord[]> {
    return (await this.#call({ op: "page", page: await this.json(path) })).records;
  }

  /**
   * A chart's series of one type over a range (at most 31 days, the server refuses longer): each page of samples, read
   * signed, goes to the Worker as it arrives, which keeps only its numbers and sums them up at the end. Throws
   * SeriesTooLargeError past MAX_SERIES_ROWS samples.
   */
  async series(query: SeriesQuery, signal?: AbortSignal): Promise<SeriesAnswer> {
    const read = this.#nextRead++;
    try {
      return await this.#series(read, query, signal);
    } finally {
      // Whatever ended the read, its pages leave the Worker; a finished read's are gone already.
      this.#worker?.postMessage({ op: "seriesDrop", read });
    }
  }

  // Up to 31 days: every sample. Longer, for a quantity type: the newest 31 days of the range as samples (from a whole
  // hour), and before that the phone's hourly summaries of the type's group, read 31 days at a time.
  async #series(read: number, query: SeriesQuery, signal?: AbortSignal): Promise<SeriesAnswer> {
    const json = (path: string) => this.json(path);
    const cache = await this.#ready();
    const summaries = summaryType(query.type);
    const long = query.beforeUs - query.fromUs > MAX_RANGE_US;
    if (long && summaries === null) throw new RangeError("Only quantity types are summed up past 31 days.");
    const cut = long ? Math.ceil((query.beforeUs - MAX_RANGE_US) / HOUR_US) * HOUR_US : query.fromUs;
    let rows = 0;
    signal?.throwIfAborted();
    for await (const page of rangePages(json, cache, query.type, cut, query.beforeUs)) {
      rows += page.records?.length ?? 0;
      if (rows > MAX_SERIES_ROWS) throw new SeriesTooLargeError("The range holds too many samples.");
      signal?.throwIfAborted();
      await this.#call({ op: "seriesPage", read, page });
      signal?.throwIfAborted();
    }
    if (long && summaries !== null) {
      let summaryRows = 0;
      for (let from = Math.floor(query.fromUs / DAY_US) * DAY_US; from < cut; from += MAX_RANGE_US) {
        for await (const page of rangePages(json, cache, summaries, from, Math.min(from + MAX_RANGE_US, cut))) {
          summaryRows += page.records?.length ?? 0;
          if (summaryRows > MAX_SUMMARY_RECORDS) throw new SeriesTooLargeError("The range holds too many summaries.");
          signal?.throwIfAborted();
          await this.#call({ op: "seriesPage", read, page, summaryOf: query.type });
        }
      }
      signal?.throwIfAborted();
    }
    const end = long ? { op: "seriesEnd" as const, read, query, summaryBeforeUs: cut } : { op: "seriesEnd" as const, read, query };
    const answer = (await this.#call(end)).series;
    if (!answer) throw new Error("The Worker gave no series.");
    return answer;
  }

  /**
   * The owner's setting for this browser's sealed cache (needs a fresh session). Off drops what the cache holds here at once;
   * on starts it at the next read. Returns the server's status.
   */
  async setCache(on: boolean): Promise<number> {
    const status = (await this.env.fetch(`/account/browser-readers/${encodeURIComponent(this.grantId)}/cache`, {
      method: "PUT", credentials: "same-origin", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ on }),
    })).status;
    if (status === 204) await this.#useCache(on);
    return status;
  }

  // Opens this account's cache when the owner lets this browser keep one, else drops whatever it holds here.
  async #useCache(on: boolean): Promise<void> {
    this.cacheOn = on;
    this.#synced = null;
    const store = this.env.cache;
    if (!store) return;
    try {
      this.#cache = on ? await SealedCache.open(store, this.userId, this.grantId) : null;
      if (!on) await store.drop(this.userId);
    } catch {
      this.#cache = null;
    }
  }

  // The cache, brought up to date once per page; null when there is none or it could not be (then reads go to the server).
  async #ready(): Promise<SealedCache | null> {
    const cache = this.#cache;
    if (!cache) return null;
    this.#synced ??= syncCache((path) => this.json(path), cache).catch(async (error: unknown) => {
      if (error instanceof ReaderClosedError) throw error;
      this.#cache = null;
      // The owner turned the cache off meanwhile: what it held goes.
      if (error instanceof ReadFailedError && error.status === 404) await this.env.cache?.drop(this.userId).catch(() => undefined);
    });
    await this.#synced;
    if (this.#cache?.failed) this.#cache = null;
    return this.#cache;
  }

  /**
   * A signed read whose answer needs no opening, such as the type list. When the server marks a refusal (a non-2xx answer)
   * with "X-VS-Reader: forget" (the grant is gone, not in force or not this browser's), the reader closes and forgets its key
   * for this account; any other error status, such as a 403 for a group the grant does not open, is a ReadFailedError.
   */
  async json(path: string): Promise<unknown> {
    if (!this.#worker) throw new ReaderClosedError("The reader was closed.");
    const response = await this.fetcher.get(path);
    if (!response.ok && response.headers.get("X-VS-Reader") === "forget") {
      this.close();
      await this.#forgetLocal();
      throw new ReaderClosedError(`The grant is not in force (${response.status}).`);
    }
    if (!this.#worker) throw new ReaderClosedError("The reader was closed.");
    if (!response.ok) throw new ReadFailedError(response.status);
    return response.json();
  }

  /** Ends the Worker, and with it every opened group key. */
  close(): void {
    // Nothing is written to the cache once the reader closed: the lock may be deleting it right now.
    this.#cache?.close();
    this.#worker?.postMessage({ op: "lock" });
    this.#worker?.terminate();
    this.#worker = null;
    for (const waiting of this.#waiting.values()) waiting.reject(new ReaderClosedError("The reader was closed."));
    this.#waiting.clear();
  }

  /**
   * "Forget this browser": the key goes from this browser whatever happens, and the server is asked to stop the reader.
   * Throws ForgetFailedError when the server did not confirm (204, or 404 for one already gone).
   */
  async forget(): Promise<void> {
    this.close();
    let status = 0;
    try {
      status = (await this.env.fetch(`/account/browser-readers/${encodeURIComponent(this.grantId)}`, { method: "DELETE", credentials: "same-origin" })).status;
    } finally {
      await this.#forgetLocal();
    }
    if (status !== 204 && status !== 404) throw new ForgetFailedError(`The server did not stop the reader (${status}).`);
  }

  async #forgetLocal(): Promise<void> {
    if (await forgetGrant(this.env.store, this.userId, this.grantId)) {
      await this.env.cache?.drop(this.userId).catch(() => undefined);
    }
  }

  #call(
    message: { op: "open"; userId: string; grant: Uint8Array; manifest: Uint8Array } | { op: "page"; page: unknown }
      | { op: "seriesPage"; read: number; page: unknown; summaryOf?: string }
      | { op: "seriesEnd"; read: number; query: SeriesQuery; summaryBeforeUs?: number },
  ): Promise<WorkerAnswer> {
    const worker = this.#worker;
    if (!worker) return Promise.reject(new ReaderClosedError("The reader was closed."));
    const id = this.#nextId++;
    return new Promise((resolve, reject) => {
      this.#waiting.set(id, { resolve, reject });
      worker.postMessage({ ...message, id });
    });
  }

  #receive(message: FromWorker): void {
    if ("op" in message) {
      this.close();
      return;
    }
    const waiting = this.#waiting.get(message.id);
    this.#waiting.delete(message.id);
    if (message.ok) waiting?.resolve(message);
    else if (message.error === "IdentityChangedError") {
      waiting?.reject(Object.assign(new Error("The account identity key changed."), {
        name: "IdentityChangedError", identityWords: message.identityWords ?? [],
      }));
    } else waiting?.reject(new ReaderClosedError(message.error));
  }
}
