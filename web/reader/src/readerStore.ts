// What the browser keeps between visits, in IndexedDB: its key pair and signing key as CryptoKeys it cannot export, the
// request and grant it belongs to, and the identity key it pinned. No group key, record or plaintext is ever stored.

export interface StoredReader {
  userId: string;
  requestId: string;
  privateKey: CryptoKey;
  publicKey: Uint8Array;
  /** The HMAC key every sealed read is signed with. */
  authKey: CryptoKey;
  grantId?: string;
  /** The account's identity key, taken from the first manifest that listed this browser's grant. */
  identityPin?: Uint8Array;
}

/** One reader per account: two accounts signed in, one after the other, in one browser profile never share a key. */
export interface ReaderStore {
  load(userId: string): Promise<StoredReader | null>;
  save(reader: StoredReader): Promise<void>;
  clear(userId: string): Promise<void>;
  /** Forgets every account's reader: on sign-out and on the lock broadcast. */
  clearAll(): Promise<void>;
}

export const DATABASE = "vs-reader";
const STORE = "reader";

/** The IndexedDB store, usable from the page and from the Worker alike, keyed by account id. */
export class IndexedDbReaderStore implements ReaderStore {
  constructor(private readonly factory: IDBFactory) {}

  load(userId: string): Promise<StoredReader | null> {
    return this.#run("readonly", (store) => store.get(userId)).then((value) => {
      const reader = value as StoredReader | undefined;
      return reader?.userId === userId ? reader : null;
    });
  }

  save(reader: StoredReader): Promise<void> {
    return this.#run("readwrite", (store) => store.put(reader, reader.userId)).then(() => undefined);
  }

  clear(userId: string): Promise<void> {
    return this.#run("readwrite", (store) => store.delete(userId)).then(() => undefined);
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
    const database = await this.#open();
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

  #open(): Promise<IDBDatabase> {
    return new Promise((resolve, reject) => {
      const request = this.factory.open(DATABASE, 1);
      request.onupgradeneeded = () => request.result.createObjectStore(STORE);
      request.onsuccess = () => resolve(request.result);
      request.onerror = () => reject(request.error ?? new Error("The reader store did not open."));
    });
  }
}

/** For tests and for browsers that must not keep anything: lives as long as the page. */
export class MemoryReaderStore implements ReaderStore {
  readonly #readers = new Map<string, StoredReader>();

  load(userId: string): Promise<StoredReader | null> {
    return Promise.resolve(this.#readers.get(userId) ?? null);
  }

  save(reader: StoredReader): Promise<void> {
    this.#readers.set(reader.userId, reader);
    return Promise.resolve();
  }

  clear(userId: string): Promise<void> {
    this.#readers.delete(userId);
    return Promise.resolve();
  }

  clearAll(): Promise<void> {
    this.#readers.clear();
    return Promise.resolve();
  }
}
