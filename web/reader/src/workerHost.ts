// The reader Worker's logic, apart from the Worker global so tests can drive it: it loads this browser's key from the
// store, opens the grant, opens pages, and drops every group key on "lock", after IDLE_MS without a read, or on any error
// opening the grant.
import { equalConstantTime } from "../../../clients/typescript/src/crypto/bytes.js";
import { fingerprintWords } from "../../../clients/typescript/src/crypto/receiverWords.js";
import { openKey } from "./keptKey.js";
import type { FromWorker, ToWorker } from "./protocol.js";
import { IDLE_MS } from "./protocol.js";
import { IdentityChangedError, ReaderSession } from "./readerSession.js";
import type { ReaderStore } from "./readerStore.js";
import { buildSeries, entryOf, type SeriesEntry } from "./series.js";
import { buildSummarySeries, type SummaryEntry, summaryEntryOf } from "./summary.js";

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
  // What each chart read's pages gave so far, by the read's id: numbers and reasons only, not the records. A read the page
  // gave up (another type or range) is dropped and never mixes into another.
  readonly #series = new Map<number, (SeriesEntry | SummaryEntry)[]>();

  constructor(private readonly env: WorkerEnv) {}

  async handle(message: ToWorker): Promise<void> {
    if (message.op === "seriesDrop") {
      this.#series.delete(message.read);
      return;
    }
    if (message.op === "lock") {
      this.#drop();
      this.env.close();
      return;
    }
    try {
      if (message.op === "seriesPage") await this.#seriesPage(message);
      else if (message.op === "seriesEnd") this.#seriesEnd(message);
      else await this.#answer(message);
    } catch (error) {
      this.#fail(message, error);
    }
  }

  async #seriesPage(message: Extract<ToWorker, { op: "seriesPage" }>): Promise<void> {
    const entries = this.#series.get(message.read) ?? [];
    this.#series.set(message.read, entries);
    // A page of the phone's summaries keeps only the charted type's hours; any other page its numbers.
    const of = message.summaryOf;
    for (const record of await this.#page(message.page)) {
      const entry = of === undefined ? entryOf(record) : summaryEntryOf(record, of);
      if (entry) entries.push(entry);
    }
    this.#touch();
    this.env.post({ id: message.id, ok: true, records: [] });
  }

  #seriesEnd(message: Extract<ToWorker, { op: "seriesEnd" }>): void {
    const entries = this.#series.get(message.read) ?? [];
    const series = message.summaryBeforeUs === undefined
      ? buildSeries(entries.filter((e): e is SeriesEntry => e.kind !== "summary"), message.query)
      : buildSummarySeries(entries, message.query, message.summaryBeforeUs);
    this.#series.delete(message.read);
    this.#touch();
    this.env.post({ id: message.id, ok: true, records: [], series });
  }

  // Opens the grant or one page, and posts the records.
  async #answer(message: Extract<ToWorker, { op: "open" | "page" }>): Promise<void> {
    const records = message.op === "open" ? await this.#open(message.userId, message.grant, message.manifest) : await this.#page(message.page);
    this.#touch();
    // The groups of the grant as checked here, so the page can say what this browser is approved for.
    const groups = message.op === "open" ? this.#session?.grant.groups.map((g) => g.group) : undefined;
    const identityWords = message.op === "open" && this.#session
      ? fingerprintWords("phone-ik", this.#session.manifest.identityPublicKey) : undefined;
    this.env.post({ id: message.id, ok: true, records, ...(groups && identityWords ? { groups, identityWords } : {}) });
  }

  #fail(message: Extract<ToWorker, { id: number }>, error: unknown): void {
    if (message.op === "open") this.#drop();
    const changed = error instanceof IdentityChangedError ? { identityWords: fingerprintWords("phone-ik", error.identityPublicKey) } : {};
    this.env.post({ id: message.id, ok: false, error: error instanceof Error ? error.name : "Error", ...changed });
  }

  async #open(userId: string, grant: Uint8Array, manifest: Uint8Array) {
    this.#drop();
    const stored = await this.env.store.load(userId);
    if (!stored?.grantId) throw new Error("This browser holds no grant.");
    const privateKey = await openKey(this.env.subtle, stored.privateKey, userId, stored.requestId);
    this.#session = ReaderSession.open(this.env.subtle, { ...stored, privateKey }, grant, manifest, this.env.now());
    const identityPin = this.#session.manifest.identityPublicKey;
    if (!stored.identityPin && !await this.env.store.replace(userId, stored, { ...stored, identityPin })) {
      const latest = await this.env.store.load(userId);
      if (latest?.requestId !== stored.requestId || latest?.grantId !== stored.grantId) throw new Error("The browser reader changed.");
      if (!latest.identityPin || !equalConstantTime(latest.identityPin, identityPin)) {
        throw new IdentityChangedError(identityPin);
      }
    }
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
    this.#series.clear();
    this.#session?.wipe();
    this.#session = null;
    if (this.#timer !== null) this.env.clearTimer(this.#timer);
    this.#timer = null;
  }
}
