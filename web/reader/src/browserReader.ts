// The page's side of a browser reader: signed reads go out, sealed answers go to the Worker, opened records come back.
// The page never holds a group key. close() ends the Worker; the lock broadcast and leaving the page call it.
import { fromBase64 } from "../../../clients/typescript/src/crypto/bytes.js";
import type { OpenedRecord } from "../../../clients/typescript/src/records/types.js";
import type { FromWorker, ToWorker } from "./protocol.js";
import type { ReaderStore } from "./readerStore.js";
import { type SignedFetchEnv, SignedFetcher } from "./signedFetch.js";

export interface WorkerLike {
  postMessage(message: ToWorker): void;
  onmessage: ((event: { data: FromWorker }) => void) | null;
  terminate(): void;
}

export interface ReaderEnv extends SignedFetchEnv {
  store: ReaderStore;
  makeWorker: () => WorkerLike;
}

/** The grant is no longer in force, or the Worker dropped its keys: the page asks the owner to approve again. */
export class ReaderClosedError extends Error {
  override name = "ReaderClosedError";
}

export class BrowserReader {
  #nextId = 1;
  #worker: WorkerLike | null;
  readonly #waiting = new Map<number, { resolve: (records: OpenedRecord[]) => void; reject: (error: Error) => void }>();

  private constructor(private readonly env: ReaderEnv, private readonly fetcher: SignedFetcher, readonly grantId: string, worker: WorkerLike) {
    this.#worker = worker;
    worker.onmessage = (event) => this.#receive(event.data);
  }

  /** The reader of this browser, its grant opened in a new Worker; null when the browser holds no grant. */
  static async start(env: ReaderEnv): Promise<BrowserReader | null> {
    const stored = await env.store.load();
    if (!stored?.grantId) return null;
    const reader = new BrowserReader(env, new SignedFetcher(env, stored.authKey, stored.grantId), stored.grantId, env.makeWorker());
    try {
      const view = (await reader.json("/account/sealed/grant")) as { grant: string; manifest: string };
      await reader.#call({ op: "open", grant: fromBase64(view.grant), manifest: fromBase64(view.manifest) });
      return reader;
    } catch (error) {
      reader.close();
      throw error;
    }
  }

  /** A sealed page (`/account/sealed/samples…`), opened in the Worker. */
  async read(path: string): Promise<OpenedRecord[]> {
    return this.#call({ op: "page", page: await this.json(path) });
  }

  /** A signed read whose answer needs no opening, such as the type list. */
  async json(path: string): Promise<unknown> {
    const response = await this.fetcher.get(path);
    if (response.status === 403 || response.status === 404) throw new ReaderClosedError(`The grant is not in force (${response.status}).`);
    if (!response.ok) throw new Error(`The sealed read failed (${response.status}).`);
    return response.json();
  }

  /** Ends the Worker, and with it every opened group key. */
  close(): void {
    this.#worker?.postMessage({ op: "lock" });
    this.#worker?.terminate();
    this.#worker = null;
    for (const waiting of this.#waiting.values()) waiting.reject(new ReaderClosedError("The reader was closed."));
    this.#waiting.clear();
  }

  /** "Forget this browser": the server stops the reader, and the key goes from this browser. */
  async forget(): Promise<void> {
    this.close();
    await this.env.fetch(`/account/browser-readers/${encodeURIComponent(this.grantId)}`, { method: "DELETE", credentials: "same-origin" });
    await this.env.store.clear();
  }

  #call(message: { op: "open"; grant: Uint8Array; manifest: Uint8Array } | { op: "page"; page: unknown }): Promise<OpenedRecord[]> {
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
    if (message.ok) waiting?.resolve(message.records);
    else waiting?.reject(new ReaderClosedError(message.error));
  }
}
