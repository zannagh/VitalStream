// The reader Worker's logic, apart from the Worker global so tests can drive it: it loads this browser's key from the
// store, opens the grant, opens pages, and drops every group key on "lock", after IDLE_MS without a read, or on any error
// opening the grant.
import type { FromWorker, ToWorker } from "./protocol.js";
import { IDLE_MS } from "./protocol.js";
import { ReaderSession } from "./readerSession.js";
import { buildSeries } from "./series.js";
import type { ReaderStore } from "./readerStore.js";

export interface WorkerEnv {
  subtle: SubtleCrypto;
  store: ReaderStore;
  now: () => number;
  post: (message: FromWorker) => void;
  setTimer: (callback: () => void, ms: number) => unknown;
  clearTimer: (handle: unknown) => void;
  close: () => void;
}

export class WorkerHost {
  #session: ReaderSession | null = null;
  #timer: unknown = null;

  constructor(private readonly env: WorkerEnv) {}

  async handle(message: ToWorker): Promise<void> {
    if (message.op === "lock") {
      this.#drop();
      this.env.close();
      return;
    }
    try {
      if (message.op === "series") {
        const records = (await Promise.all(message.pages.map((page) => this.#page(page)))).flat();
        this.#touch();
        this.env.post({ id: message.id, ok: true, records: [], series: buildSeries(records, message.query) });
        return;
      }
      const records = message.op === "open" ? await this.#open(message.userId, message.grant, message.manifest) : await this.#page(message.page);
      this.#touch();
      this.env.post({ id: message.id, ok: true, records });
    } catch (error) {
      if (message.op === "open") this.#drop();
      this.env.post({ id: message.id, ok: false, error: error instanceof Error ? error.name : "Error" });
    }
  }

  async #open(userId: string, grant: Uint8Array, manifest: Uint8Array) {
    this.#drop();
    const stored = await this.env.store.load(userId);
    if (!stored?.grantId) throw new Error("This browser holds no grant.");
    this.#session = ReaderSession.open(this.env.subtle, stored, grant, manifest, this.env.now());
    if (!stored.identityPin) await this.env.store.save({ ...stored, identityPin: this.#session.manifest.identityPublicKey });
    return [];
  }

  async #page(page: unknown) {
    if (!this.#session) throw new Error("The grant is not open.");
    return this.#session.openPage(page);
  }

  #touch(): void {
    if (this.#timer !== null) this.env.clearTimer(this.#timer);
    this.#timer = this.env.setTimer(() => {
      this.#drop();
      this.env.post({ op: "locked" });
    }, IDLE_MS);
  }

  #drop(): void {
    this.#session?.wipe();
    this.#session = null;
    if (this.#timer !== null) this.env.clearTimer(this.#timer);
    this.#timer = null;
  }
}
