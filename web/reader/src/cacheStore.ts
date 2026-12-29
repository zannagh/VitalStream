// Where a browser keeps its sealed cache (docs/web-reading.md, W7): records exactly as the server sent them, still sealed,
// with the data key each needs, and per account the cursor, the ranges held whole and the group wraps. Only when the owner
// turned the cache on for this browser. It lives in the reader's database, so an explicit sign-out deletes it with the key.
// Not connected yet (reader.ts): the faults to fix first are in docs/web-reading.md.
import type { SealedGroupKey, SealedRecord, SealedRecordKey } from "../../../clients/typescript/src/records/types.js";
import { openReaderDatabase } from "./readerStore.js";

/** One cached record: sealed as it came, with its data key. */
export interface CacheEntry {
  userId: string;
  uuid: string;
  type: string;
  startUs: number;
  seq: number;
  record: SealedRecord;
  dataKey: SealedRecordKey | null;
}

/** Per account: the grant and key epoch the cache belongs to, where the change feed stands, and what is held whole. */
export interface CacheState {
  userId: string;
  grantId: string;
  keyEpoch: number | null;
  cursor: string | null;
  /** Per type, the [fromUs, toUs) ranges held whole, merged. */
  ranges: Record<string, [number, number][]>;
  groups: SealedGroupKey[];
}

export interface CacheStore {
  state(userId: string): Promise<CacheState | null>;
  saveState(state: CacheState): Promise<void>;
  put(entries: CacheEntry[]): Promise<void>;
  remove(userId: string, uuids: string[]): Promise<void>;
  /** The entries of one type that start in [fromUs, toUs). */
  range(userId: string, type: string, fromUs: number, toUs: number): Promise<CacheEntry[]>;
  /** Forgets the account's cache: its state and every record. */
  drop(userId: string): Promise<void>;
}

export const RECORDS = "cache-records";
export const STATES = "cache-state";

/** The cache in IndexedDB, usable from the page. */
export class IndexedDbCacheStore implements CacheStore {
  constructor(private readonly factory: IDBFactory) {}

  async state(userId: string): Promise<CacheState | null> {
    const value = (await this.#run([STATES], "readonly", (t) => t.objectStore(STATES).get(userId))) as CacheState | undefined;
    return value?.userId === userId ? value : null;
  }

  async saveState(state: CacheState): Promise<void> {
    await this.#run([STATES], "readwrite", (t) => t.objectStore(STATES).put(state, state.userId));
  }

  async put(entries: CacheEntry[]): Promise<void> {
    if (entries.length === 0) return;
    await this.#run([RECORDS], "readwrite", (t) => {
      const store = t.objectStore(RECORDS);
      let last: IDBRequest = store.count();
      for (const entry of entries) last = store.put(entry, [entry.userId, entry.uuid]);
      return last;
    });
  }

  async remove(userId: string, uuids: string[]): Promise<void> {
    if (uuids.length === 0) return;
    await this.#run([RECORDS], "readwrite", (t) => {
      const store = t.objectStore(RECORDS);
      let last: IDBRequest = store.count();
      for (const uuid of uuids) last = store.delete([userId, uuid]);
      return last;
    });
  }

  async range(userId: string, type: string, fromUs: number, toUs: number): Promise<CacheEntry[]> {
    if (toUs <= fromUs) return [];
    const bounds = IDBKeyRange.bound([userId, type, fromUs], [userId, type, toUs], false, true);
    return (await this.#run([RECORDS], "readonly", (t) => t.objectStore(RECORDS).index("range").getAll(bounds))) as CacheEntry[];
  }

  async drop(userId: string): Promise<void> {
    const bounds = IDBKeyRange.bound([userId], [userId, []]);
    await this.#run([RECORDS, STATES], "readwrite", (t) => {
      t.objectStore(RECORDS).delete(bounds);
      return t.objectStore(STATES).delete(userId);
    });
  }

  async #run(stores: string[], mode: IDBTransactionMode, action: (transaction: IDBTransaction) => IDBRequest): Promise<unknown> {
    const database = await openReaderDatabase(this.factory);
    try {
      return await new Promise((resolve, reject) => {
        const transaction = database.transaction(stores, mode);
        const request = action(transaction);
        transaction.oncomplete = () => resolve(request.result);
        transaction.onerror = () => reject(transaction.error ?? new Error("The cache failed."));
        transaction.onabort = () => reject(transaction.error ?? new Error("The cache failed."));
      });
    } finally {
      database.close();
    }
  }
}

/** The cache in memory, for tests. */
export class MemoryCacheStore implements CacheStore {
  readonly states = new Map<string, CacheState>();
  readonly entries = new Map<string, CacheEntry>();

  async state(userId: string): Promise<CacheState | null> {
    return structuredClone(this.states.get(userId) ?? null);
  }

  async saveState(state: CacheState): Promise<void> {
    this.states.set(state.userId, structuredClone(state));
  }

  async put(entries: CacheEntry[]): Promise<void> {
    for (const entry of entries) this.entries.set(`${entry.userId}/${entry.uuid}`, structuredClone(entry));
  }

  async remove(userId: string, uuids: string[]): Promise<void> {
    for (const uuid of uuids) this.entries.delete(`${userId}/${uuid}`);
  }

  async range(userId: string, type: string, fromUs: number, toUs: number): Promise<CacheEntry[]> {
    return [...this.entries.values()].filter((e) => e.userId === userId && e.type === type && e.startUs >= fromUs && e.startUs < toUs)
      .map((e) => structuredClone(e));
  }

  async drop(userId: string): Promise<void> {
    this.states.delete(userId);
    for (const [key, entry] of this.entries) if (entry.userId === userId) this.entries.delete(key);
  }
}
