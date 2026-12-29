// The part of IndexedDB the reader store uses, keeping values by structured clone as a browser does, so a CryptoKey
// comes back as a CryptoKey with the same rights.
type Done = (() => void) | null;

class FakeRequest {
  result: unknown;
  error: Error | null = null;
  onsuccess: Done = null;
  onerror: Done = null;
  onupgradeneeded: Done = null;
}

export class FakeIndexedDb {
  readonly #rows = new Map<string, unknown>();
  readonly #stores = new Set<string>();
  #created = false;

  deleteDatabase(): FakeRequest {
    const request = new FakeRequest();
    this.#rows.clear();
    this.#stores.clear();
    this.#created = false;
    queueMicrotask(() => request.onsuccess?.());
    return request;
  }

  open(): FakeRequest {
    const request = new FakeRequest();
    const rows = this.#rows;
    const stores = this.#stores;
    request.result = {
      objectStoreNames: { contains: (name: string) => stores.has(name) },
      createObjectStore: (name: string) => (stores.add(name), { createIndex: () => undefined }),
      close: () => undefined,
      transaction: () => {
        const transaction = { oncomplete: null as Done, onerror: null as Done, onabort: null as Done, error: null, objectStore: () => store };
        let pending = 0;
        const finish = (request: FakeRequest, value: unknown) => {
          request.result = value;
          pending++;
          queueMicrotask(() => {
            request.onsuccess?.();
            if (--pending === 0) transaction.oncomplete?.();
          });
          return request;
        };
        const store = {
          get: (key: string) => finish(new FakeRequest(), rows.has(key) ? structuredClone(rows.get(key)) : undefined),
          put: (value: unknown, key: string) => finish(new FakeRequest(), rows.set(key, structuredClone(value)) && key),
          delete: (key: string) => finish(new FakeRequest(), rows.delete(key) && undefined),
        };
        return transaction;
      },
    };
    queueMicrotask(() => {
      if (!this.#created) {
        this.#created = true;
        request.onupgradeneeded?.();
      }
      request.onsuccess?.();
    });
    return request;
  }
}
