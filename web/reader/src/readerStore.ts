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

export interface ReaderStore {
  load(): Promise<StoredReader | null>;
  save(reader: StoredReader): Promise<void>;
  clear(): Promise<void>;
}

const DATABASE = "vs-reader";
const STORE = "reader";
const KEY = "this-browser";

/** The IndexedDB store, usable from the page and from the Worker alike. */
export class IndexedDbReaderStore implements ReaderStore {
  constructor(private readonly factory: IDBFactory) {}

  load(): Promise<StoredReader | null> {
    return this.#run("readonly", (store) => store.get(KEY)).then((value) => (value as StoredReader | undefined) ?? null);
  }

  save(reader: StoredReader): Promise<void> {
    return this.#run("readwrite", (store) => store.put(reader, KEY)).then(() => undefined);
  }

  clear(): Promise<void> {
    return this.#run("readwrite", (store) => store.delete(KEY)).then(() => undefined);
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
  #reader: StoredReader | null = null;

  load(): Promise<StoredReader | null> {
    return Promise.resolve(this.#reader);
  }

  save(reader: StoredReader): Promise<void> {
    this.#reader = reader;
    return Promise.resolve();
  }

  clear(): Promise<void> {
    this.#reader = null;
    return Promise.resolve();
  }
}
