// The part of IndexedDB the reader store and the sealed cache use, keeping values by structured clone as a browser does,
// so a CryptoKey comes back as a CryptoKey with the same rights. Keys are strings or arrays, in IndexedDB's order.
type Done = (() => void) | null;
type Key = string | number | Key[];
type Row = { key: Key; value: unknown };

class FakeRequest {
  result: unknown;
  error: Error | null = null;
  onsuccess: Done = null;
  onerror: Done = null;
  onupgradeneeded: Done = null;
  onblocked: Done = null;
}

// Numbers sort before strings, strings before arrays; arrays by their parts.
function compare(a: Key, b: Key): number {
  const rank = (key: Key) => (Array.isArray(key) ? 2 : typeof key === "string" ? 1 : 0);
  if (rank(a) !== rank(b)) return rank(a) - rank(b);
  if (!Array.isArray(a) || !Array.isArray(b)) return a < b ? -1 : a > b ? 1 : 0;
  for (let i = 0; i < Math.min(a.length, b.length); i++) {
    const order = compare(a[i]!, b[i]!);
    if (order !== 0) return order;
  }
  return a.length - b.length;
}

/** What the sources ask IDBKeyRange for; put it on globalThis for them. */
export class FakeKeyRange {
  private constructor(
    private readonly lower: Key, private readonly upper: Key, private readonly lowerOpen: boolean, private readonly upperOpen: boolean,
  ) {}

  static bound(lower: Key, upper: Key, lowerOpen = false, upperOpen = false): FakeKeyRange {
    return new FakeKeyRange(lower, upper, lowerOpen, upperOpen);
  }

  includes(key: Key): boolean {
    const [low, high] = [compare(key, this.lower), compare(key, this.upper)];
    return (this.lowerOpen ? low > 0 : low >= 0) && (this.upperOpen ? high < 0 : high <= 0);
  }
}

type Loses = (key: CryptoKey) => boolean;

function holdsLost(value: unknown, loses: Loses): boolean {
  if (value instanceof CryptoKey) return loses(value);
  return typeof value === "object" && value !== null && !ArrayBuffer.isView(value) && Object.values(value).some((part) => holdsLost(part, loses));
}

class FakeStore {
  readonly rows = new Map<string, Row>();
  indexPath: string[] = [];

  constructor(private readonly loses: Loses) {}

  #clone(row: Row | undefined): unknown {
    return row && holdsLost(row.value, this.loses) ? null : structuredClone(row?.value);
  }

  createIndex(_name: string, path: string[]): void {
    this.indexPath = path;
  }

  get(key: Key): unknown {
    return this.#clone(this.rows.get(JSON.stringify(key)));
  }

  put(value: unknown, key: Key): Key {
    this.rows.set(JSON.stringify(key), { key, value: structuredClone(value) });
    return key;
  }

  delete(which: Key | FakeKeyRange): void {
    for (const [name, row] of this.rows) {
      if (which instanceof FakeKeyRange ? which.includes(row.key) : compare(row.key, which) === 0) this.rows.delete(name);
    }
  }

  getAll(range?: FakeKeyRange): unknown[] {
    if (!range) return [...this.rows.values()].map((row) => this.#clone(row));
    const indexed = (row: Row) => this.indexPath.map((part) => (row.value as Record<string, Key>)[part]!);
    return [...this.rows.values()].filter((row) => range.includes(indexed(row))).map((row) => this.#clone(row));
  }
}

export class FakeIndexedDb {
  readonly #stores = new Map<string, FakeStore>();

  /** Set to make every deletion fail. */
  refuseDeletion = false;

  /** Set while another connection is open: a deletion is told it is blocked, and waits for unblock(). */
  blockDeletion = false;
  #blocked: (() => void)[] = [];

  /** The keys whose whole record reads back as null though it was stored without an error, as in WebKit for X25519. */
  loses: Loses = () => false;

  /** Set to make every opening fail. */
  refuseOpening = false;

  unblock(): void {
    this.blockDeletion = false;
    for (const finish of this.#blocked.splice(0)) finish();
  }

  /** How many rows a store holds; 0 when the database or the store is gone. */
  count(name: string): number {
    return this.#stores.get(name)?.rows.size ?? 0;
  }

  deleteDatabase(): FakeRequest {
    const request = new FakeRequest();
    if (this.refuseDeletion) {
      queueMicrotask(() => request.onerror?.());
      return request;
    }
    const finish = () => {
      this.#stores.clear();
      queueMicrotask(() => request.onsuccess?.());
    };
    if (this.blockDeletion) {
      this.#blocked.push(finish);
      queueMicrotask(() => request.onblocked?.());
    } else finish();
    return request;
  }

  open(): FakeRequest {
    const request = new FakeRequest();
    if (this.refuseOpening) {
      queueMicrotask(() => request.onerror?.());
      return request;
    }
    const stores = this.#stores;
    request.result = {
      objectStoreNames: { contains: (name: string) => stores.has(name) },
      createObjectStore: (name: string) => {
        const store = new FakeStore((key) => this.loses(key));
        stores.set(name, store);
        return store;
      },
      close: () => undefined,
      transaction: () => this.#transaction(),
    };
    queueMicrotask(() => {
      if (stores.size === 0) request.onupgradeneeded?.();
      request.onsuccess?.();
    });
    return request;
  }

  #transaction() {
    let pending = 0;
    const run = (action: () => unknown) => {
      const request = new FakeRequest();
      request.result = action();
      pending++;
      queueMicrotask(() => {
        request.onsuccess?.();
        if (--pending === 0) transaction.oncomplete?.();
      });
      return request;
    };
    const objectStore = (name: string) => {
      const store = this.#stores.get(name);
      if (!store) throw new Error(`No store ${name}.`);
      return {
        get: (key: Key) => run(() => store.get(key)),
        put: (value: unknown, key: Key) => run(() => store.put(value, key)),
        delete: (which: Key | FakeKeyRange) => run(() => store.delete(which)),
        clear: () => run(() => store.rows.clear()),
        getAll: () => run(() => store.getAll()),
        count: () => run(() => store.rows.size),
        index: () => ({ getAll: (range: FakeKeyRange) => run(() => store.getAll(range)) }),
      };
    };
    const transaction = { oncomplete: null as Done, onerror: null as Done, onabort: null as Done, error: null, objectStore };
    return transaction;
  }
}
