// What the browser keeps between visits, in IndexedDB: its key pair and signing key as CryptoKeys it cannot export, the
// request and grant it belongs to, and the identity key it pinned. No group key or plaintext is ever stored; sealed records
// only in the cache (cacheStore.ts), when the owner turned it on for this browser.

import { equalConstantTime } from "../../../clients/typescript/src/crypto/bytes.js";

interface ReaderPin {
  userId: string;
  identityPin?: Uint8Array;
}

export interface StoredReader extends ReaderPin {
  requestId: string;
  privateKey: CryptoKey;
  publicKey: Uint8Array;
  /** The HMAC key every sealed read is signed with. */
  authKey: CryptoKey;
  grantId?: string;
  /** Server expiry of the pending request. The QR secret is never stored. */
  expiresAtMs?: number;
}

/** One reader per account: two accounts signed in, one after the other, in one browser profile never share a key. */
export interface ReaderStore {
  load(userId: string): Promise<StoredReader | null>;
  save(reader: StoredReader): Promise<void>;
  clear(userId: string): Promise<void>;
  replace(userId: string, expected: StoredReader | null, next: StoredReader | null): Promise<boolean>;
  /** Forgets every account's reader, pin and cache: on an explicit sign-out, or once an account is deleted. */
  clearAll(): Promise<void>;
}

type Entry = StoredReader | ReaderPin | undefined;

const active = (entry: Entry): StoredReader | null => entry && "requestId" in entry ? entry : null;

function matches(entry: Entry, expected: StoredReader | null): boolean {
  const reader = active(entry);
  const left = reader?.identityPin;
  const right = expected?.identityPin;
  return reader?.requestId === expected?.requestId && reader?.grantId === expected?.grantId
    && (left && right ? equalConstantTime(left, right) : left === right);
}

function replacement(userId: string, entry: Entry, next: StoredReader | null): Entry {
  const identityPin = entry?.identityPin ?? next?.identityPin;
  if (next) return identityPin ? { ...next, identityPin } : next;
  return identityPin ? { userId, identityPin } : undefined;
}

/** Erases only the revoked reader, even if a different approval is started in another tab. */
export async function forgetGrant(store: ReaderStore, userId: string, grantId: string): Promise<boolean> {
  for (let reader = await store.load(userId); reader?.grantId === grantId; reader = await store.load(userId)) {
    if (await store.replace(userId, reader, null)) return true;
  }
  return false;
}

export const DATABASE = "vs-reader";
const STORE = "reader";
/** Version 2 adds the sealed cache's stores; every opener asks for this version, so none meets a newer one. */
const VERSION = 2;

/** Opens the reader's database, creating whatever stores it lacks. */
export function openReaderDatabase(factory: IDBFactory): Promise<IDBDatabase> {
  return new Promise((resolve, reject) => {
    const request = factory.open(DATABASE, VERSION);
    request.onupgradeneeded = () => {
      const database = request.result;
      if (!database.objectStoreNames.contains(STORE)) database.createObjectStore(STORE);
      if (!database.objectStoreNames.contains("cache-records")) {
        database.createObjectStore("cache-records").createIndex("range", ["userId", "type", "startUs"]);
      }
      if (!database.objectStoreNames.contains("cache-state")) database.createObjectStore("cache-state");
    };
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error ?? new Error("The reader store did not open."));
  });
}

/** The IndexedDB store, usable from the page and from the Worker alike, keyed by account id. */
export class IndexedDbReaderStore implements ReaderStore {
  constructor(private readonly factory: IDBFactory) {}

  load(userId: string): Promise<StoredReader | null> {
    return this.#run("readonly", (store) => store.get(userId)).then((value) => {
      const reader = active(value as Entry);
      return reader?.userId === userId ? reader : null;
    });
  }

  save(reader: StoredReader): Promise<void> {
    return this.#run("readwrite", (store) => store.put(reader, reader.userId)).then(() => undefined);
  }

  clear(userId: string): Promise<void> {
    return this.#run("readwrite", (store) => store.delete(userId)).then(() => undefined);
  }

  /** Atomically changes the matching request or grant and retains the identity pin across approvals. */
  async replace(userId: string, expected: StoredReader | null, next: StoredReader | null): Promise<boolean> {
    const database = await openReaderDatabase(this.factory);
    try {
      return await new Promise((resolve, reject) => {
        const transaction = database.transaction(STORE, "readwrite");
        const store = transaction.objectStore(STORE);
        const request = store.get(userId);
        let replaced = false;
        request.onsuccess = () => {
          const entry = request.result as Entry;
          if (!matches(entry, expected)) return;
          const value = replacement(userId, entry, next);
          if (value) store.put(value, userId);
          else store.delete(userId);
          replaced = true;
        };
        transaction.oncomplete = () => resolve(replaced);
        transaction.onerror = () => reject(transaction.error);
        transaction.onabort = () => reject(transaction.error);
      });
    } finally {
      database.close();
    }
  }

  /** Deletes the whole database; it does not create one where none exists. */
  clearAll(): Promise<void> {
    return new Promise((resolve, reject) => {
      const request = this.factory.deleteDatabase(DATABASE);
      request.onsuccess = () => resolve();
      request.onerror = () => reject(request.error ?? new Error("The reader store was not deleted."));
      request.onblocked = () => resolve();
    });
  }

  async #run(mode: IDBTransactionMode, action: (store: IDBObjectStore) => IDBRequest): Promise<unknown> {
    const database = await openReaderDatabase(this.factory);
    try {
      return await new Promise((resolve, reject) => {
        const transaction = database.transaction(STORE, mode);
        const request = action(transaction.objectStore(STORE));
        transaction.oncomplete = () => resolve(request.result);
        transaction.onerror = () => reject(transaction.error ?? new Error("The reader store failed."));
        transaction.onabort = () => reject(transaction.error ?? new Error("The reader store failed."));
      });
    } finally {
      database.close();
    }
  }
}

/** For tests and for browsers that must not keep anything: lives as long as the page. */
export class MemoryReaderStore implements ReaderStore {
  readonly #readers = new Map<string, StoredReader | ReaderPin>();

  load(userId: string): Promise<StoredReader | null> {
    return Promise.resolve(active(this.#readers.get(userId)));
  }

  save(reader: StoredReader): Promise<void> {
    this.#readers.set(reader.userId, reader);
    return Promise.resolve();
  }

  clear(userId: string): Promise<void> {
    this.#readers.delete(userId);
    return Promise.resolve();
  }

  async replace(userId: string, expected: StoredReader | null, next: StoredReader | null): Promise<boolean> {
    const entry = this.#readers.get(userId);
    if (!matches(entry, expected)) return false;
    const value = replacement(userId, entry, next);
    if (value) this.#readers.set(userId, value);
    else this.#readers.delete(userId);
    return true;
  }

  clearAll(): Promise<void> {
    this.#readers.clear();
    return Promise.resolve();
  }
}
