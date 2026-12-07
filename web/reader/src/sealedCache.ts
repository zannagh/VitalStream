// The sealed cache's rules (docs/web-reading.md, W7). A range is served from the cache only once it was read whole from
// the server; the change feed then keeps it fresh: a deletion leaves the cache, a stored record replaces its copy when it
// falls in a range held and leaves it otherwise (its start may have moved). Context data (location, device) is never
// cached, nor its group wraps: the owner's context switch must stay in force. A page from the cache has the server's
// shape, so the Worker opens it as any other. Any store error (a full quota, a failed write) drops the whole cache and
// throws CacheFailedError, and the reader goes to the server; once the reader closed, nothing is written any more.
import type { SealedGroupKey, SealedRecord, SealedRecordKey } from "../../../clients/typescript/src/records/types.js";
import type { CacheEntry, CacheState, CacheStore } from "./cacheStore.js";

/** A sealed page as the server answers it. */
export interface SealedPage {
  keys?: {
    userId?: string | undefined;
    credentialId?: string | undefined;
    keyEpoch?: number | undefined;
    groups?: SealedGroupKey[] | undefined;
    dataKeys?: SealedRecordKey[] | undefined;
  } | undefined;
  records?: SealedRecord[] | undefined;
}

/** Groups never cached: the owner can switch context data off, and a cache must not keep showing it then. */
const UNCACHED_GROUPS = new Set(["location", "device"]);
const UNCACHED_TYPES = /^VitalStreamContext/;

export const cacheable = (type: string): boolean => !UNCACHED_TYPES.test(type);

/** The cache could not be read or written; it was dropped, and reads go to the server. */
export class CacheFailedError extends Error {
  override name = "CacheFailedError";
}

function merge(ranges: [number, number][], from: number, to: number): [number, number][] {
  const all = [...ranges, [from, to] as [number, number]].sort((a, b) => a[0] - b[0]);
  const merged: [number, number][] = [];
  for (const [start, end] of all) {
    const last = merged.at(-1);
    if (last && start <= last[1]) last[1] = Math.max(last[1], end);
    else merged.push([start, end]);
  }
  return merged;
}

export class SealedCache {
  #closed = false;
  #failed = false;

  private constructor(private readonly store: CacheStore, private state: CacheState) {}

  /** The account's cache for this grant; one of another grant is dropped first. Throws CacheFailedError. */
  static async open(store: CacheStore, userId: string, grantId: string): Promise<SealedCache> {
    const fresh: CacheState = { userId, grantId, keyEpoch: null, cursor: null, ranges: {}, groups: [] };
    const cache = new SealedCache(store, fresh);
    await cache.#use(async () => {
      const state = await store.state(userId);
      if (state?.grantId === grantId) {
        cache.state = { ...state, groups: state.groups.filter((g) => !UNCACHED_GROUPS.has(g.group)) };
        return;
      }
      await store.drop(userId);
      await store.saveState(fresh);
    });
    return cache;
  }

  /** Whether the cache failed and was dropped; the reader stops using it. */
  get failed(): boolean {
    return this.#failed;
  }

  /** The reader closed (the lock, leaving the page): nothing is written from now on. */
  close(): void {
    this.#closed = true;
  }

  get cursor(): string | null {
    return this.state.cursor;
  }

  async setCursor(cursor: string): Promise<void> {
    this.state = { ...this.state, cursor };
    await this.#use(() => this.store.saveState(this.state));
  }

  /** Forgets every record and range, keeping only which grant this is: the feed starts again. */
  async reset(): Promise<void> {
    this.state = { ...this.state, keyEpoch: null, cursor: null, ranges: {}, groups: [] };
    await this.#use(async () => {
      await this.store.drop(this.state.userId);
      await this.store.saveState(this.state);
    });
  }

  covered(type: string, fromUs: number, toUs: number): boolean {
    if (this.#closed || this.#failed) return false;
    return (this.state.ranges[type] ?? []).some(([from, to]) => from <= fromUs && to >= toUs);
  }

  /** Before a range is read from the server: what the cache holds of it is not trusted, as it was not read whole. */
  async forget(type: string, fromUs: number, toUs: number): Promise<void> {
    await this.#use(async () => {
      const held = await this.store.range(this.state.userId, type, fromUs, toUs);
      await this.store.remove(this.state.userId, held.map((e) => e.uuid));
    });
  }

  /** Keeps a page's records of cacheable groups, with their data keys and the page's group wraps. */
  async put(page: SealedPage): Promise<void> {
    if (!(await this.#keys(page))) return;
    const dataKeys = new Map((page.keys?.dataKeys ?? []).map((k) => [k.id, k]));
    const entries = (page.records ?? []).filter((r) => r.change === "stored" && this.#keeps(r)).map((record) => this.#entry(record, dataKeys));
    await this.#use(() => this.store.put(entries));
  }

  /** After a range was read whole: it is served from the cache from now on. */
  async cover(type: string, fromUs: number, toUs: number): Promise<void> {
    this.state = { ...this.state, ranges: { ...this.state.ranges, [type]: merge(this.state.ranges[type] ?? [], fromUs, toUs) } };
    await this.#use(() => this.store.saveState(this.state));
  }

  /**
   * A page of the change feed: deletions leave; a stored record replaces its copy when its (perhaps new) start is in a
   * range held, and leaves the cache otherwise, so a record whose start moved out of a range is not served at its old one.
   */
  async apply(page: SealedPage): Promise<void> {
    const records = page.records ?? [];
    const kept = (await this.#keys(page)) ? records.filter((r) => r.change === "stored" && this.#keeps(r) && this.#held(r)) : [];
    const gone = records.filter((r) => !kept.includes(r)).map((r) => String(r.uuid));
    const dataKeys = new Map((page.keys?.dataKeys ?? []).map((k) => [k.id, k]));
    await this.#use(async () => {
      await this.store.remove(this.state.userId, gone);
      await this.store.put(kept.map((record) => this.#entry(record, dataKeys)));
    });
  }

  /** The range from the cache as a page of the server's shape, in the server's order (start, then change). */
  async page(type: string, fromUs: number, toUs: number): Promise<{ keys: NonNullable<SealedPage["keys"]>; records: SealedRecord[] }> {
    let entries: CacheEntry[] = [];
    await this.#use(async () => {
      entries = (await this.store.range(this.state.userId, type, fromUs, toUs)).sort((a, b) => a.startUs - b.startUs || a.seq - b.seq);
    });
    const dataKeys = [...new Map(entries.filter((e) => e.dataKey).map((e) => [e.dataKey!.id, e.dataKey!])).values()];
    return {
      keys: { userId: this.state.userId, credentialId: this.state.grantId, keyEpoch: this.state.keyEpoch ?? 0, groups: this.state.groups, dataKeys },
      records: entries.map((e) => e.record),
    };
  }

  // Takes the page's group wraps, never those of location or device. A new key epoch makes every cached record's wraps
  // stale: the cache starts again.
  async #keys(page: SealedPage): Promise<boolean> {
    const keys = page.keys;
    if (!keys || keys.credentialId !== this.state.grantId || typeof keys.keyEpoch !== "number") return false;
    if (this.state.keyEpoch !== null && keys.keyEpoch !== this.state.keyEpoch) await this.reset();
    const groups = new Map(this.state.groups.map((g) => [g.wrapId, g]));
    for (const group of keys.groups ?? []) if (!UNCACHED_GROUPS.has(group.group)) groups.set(group.wrapId, group);
    this.state = { ...this.state, keyEpoch: keys.keyEpoch, groups: [...groups.values()] };
    await this.#use(() => this.store.saveState(this.state));
    return true;
  }

  // Runs a store step: nothing once closed or failed; an error drops the whole cache and throws CacheFailedError.
  async #use(step: () => Promise<void>): Promise<void> {
    if (this.#closed || this.#failed) return;
    try {
      await step();
    } catch {
      this.#failed = true;
      await this.store.drop(this.state.userId).catch(() => undefined);
      throw new CacheFailedError("The cache failed and was dropped.");
    }
  }

  #keeps(record: SealedRecord): boolean {
    return typeof record.type === "string" && cacheable(record.type) && !UNCACHED_GROUPS.has(String(record.group))
      && Number.isSafeInteger(Number(record.startUs)) && Number.isSafeInteger(Number(record.seq));
  }

  #held(record: SealedRecord): boolean {
    const at = Number(record.startUs);
    return this.covered(String(record.type), at, at + 1);
  }

  #entry(record: SealedRecord, dataKeys: Map<string, SealedRecordKey>): CacheEntry {
    return {
      userId: this.state.userId, uuid: String(record.uuid), type: String(record.type), startUs: Number(record.startUs), seq: Number(record.seq),
      record, dataKey: dataKeys.get(String(record.dataKeyId)) ?? null,
    };
  }
}
