import { normalizeUuid } from "../crypto/bytes.js";
import { SealedRecordOpener } from "../records/opener.js";
import type { ReceiverKey } from "../records/receiverKey.js";
import type { OpenedRecord } from "../records/types.js";
import type { ApiCredential } from "./apiCredential.js";
import { VitalStreamApiError } from "./apiError.js";
import { resolveOptions, type ClientOptions } from "./options.js";
import { Transport } from "./transport.js";
import { toBase64 } from "../crypto/bytes.js";
import type { ClientSigningKey } from "../writes/signingKey.js";
import { createMessage, deleteKey, deleteMessage } from "../writes/writeSignature.js";
import type { ChangePage, ChangePageBody, GroupStatus, RecordPage, SamplePageBody, SampleQuery, SampleWrite, TypeSpan, WhoAmI, WriteRequest } from "./types.js";

export const MAX_PAGE_SIZE = 500;

export interface VitalStreamClientOptions extends ClientOptions {
  /** The account the records must belong to; the first page whose group key opens is kept when left out. */
  userId?: string;
  /**
   * The write client's signing key. On an account whose keys are on the owner's phone every write must be signed with it;
   * the client then signs each write and deletion itself, for the account `userId` names or `me()` answers.
   */
  signingKey?: ClientSigningKey;
  /** The clock a signature is dated by, in Unix milliseconds; tests replace it. */
  now?: () => number;
}

/**
 * Reads your data with an API credential and opens it with the credential's private key, which the server never
 * sees. A 429 is retried with a growing delay. Every failure throws VitalStreamApiError (status 0 when there was no
 * answer, with the fetch error as cause), except an abort, which rejects with the signal's reason.
 */
export class VitalStreamClient {
  readonly #transport: Transport;
  readonly #opener: SealedRecordOpener;
  readonly #credentialId: string;
  readonly #signingKey: ClientSigningKey | undefined;
  readonly #now: () => number;
  #userId: string | undefined;

  constructor(baseAddress: string | URL, credential: ApiCredential, key: ReceiverKey, options: VitalStreamClientOptions = {}) {
    this.#transport = new Transport(baseAddress, credential.token(), resolveOptions(options));
    this.#opener = new SealedRecordOpener(key, credential.id, options.userId);
    this.#credentialId = credential.id;
    this.#signingKey = options.signingKey;
    this.#now = options.now ?? Date.now;
    this.#userId = options.userId;
  }

  /** The credential's id, name, scopes, expiry and readable groups; the quickest check that it works. */
  me(signal?: AbortSignal): Promise<WhoAmI> {
    return this.#transport.json("GET", "me", undefined, signal);
  }

  async types(signal?: AbortSignal): Promise<TypeSpan[]> {
    return (await this.#transport.json<{ types: TypeSpan[] }>("GET", "types", undefined, signal)).types;
  }

  async syncStatus(signal?: AbortSignal): Promise<GroupStatus[]> {
    return (await this.#transport.json<{ groups: GroupStatus[] }>("GET", "sync-status", undefined, signal)).groups;
  }

  /** One page of samples of a type overlapping [fromUs, toUs). */
  async samplePage(query: SampleQuery, signal?: AbortSignal): Promise<RecordPage> {
    if (typeof query.type !== "string" || query.type.trim() === "") throw new TypeError("A sample type is required.");
    const path = withQuery("samples", { type: query.type, fromUs: query.fromUs, toUs: query.toUs, limit: query.limit, cursor: query.cursor });
    const page = await this.#transport.json<SamplePageBody>("GET", path, undefined, signal);
    return { records: this.#opener.open(page.keys, page.records), nextCursor: page.nextCursor ?? null };
  }

  /** All samples of a type in the range, page by page. Throws when the server repeats a cursor. */
  async *samples(type: string, range: { fromUs?: number; toUs?: number } = {}, signal?: AbortSignal): AsyncGenerator<OpenedRecord> {
    let cursor: string | undefined;
    do {
      const page = await this.samplePage({ type, ...range, limit: MAX_PAGE_SIZE, ...(cursor ? { cursor } : {}) }, signal);
      yield* page.records;
      if (page.nextCursor !== null && page.nextCursor === cursor) {
        throw new VitalStreamApiError("The sample pages did not advance: the server sent the same cursor again.");
      }
      cursor = page.nextCursor ?? undefined;
    } while (cursor);
  }

  /** One sample; null when the API says there is none (its 404 without a body). Any other 404 throws. */
  async sample(uuid: string, signal?: AbortSignal): Promise<OpenedRecord | null> {
    try {
      const page = await this.#transport.json<SamplePageBody>("GET", `samples/${id(uuid)}`, undefined, signal);
      return this.#opener.open(page.keys, page.records)[0] ?? null;
    } catch (error) {
      if (error instanceof VitalStreamApiError && error.status === 404 && error.emptyBody) return null;
      throw error;
    }
  }

  /** Stores and deletes since the cursor, oldest first. Throws ChangeCursorExpiredError for a cursor older than 30 days. */
  async changesPage(cursor?: string, limit?: number, signal?: AbortSignal): Promise<ChangePage> {
    const page = await this.#transport.json<ChangePageBody>("GET", withQuery("changes", { limit, cursor }), undefined, signal);
    return { records: this.#opener.open(page.keys, page.records), nextCursor: page.nextCursor, hasMore: page.hasMore };
  }

  /** Pages of the change feed until it has no more; save each page's cursor once you handled the page. */
  async *changes(cursor?: string, signal?: AbortSignal): AsyncGenerator<ChangePage> {
    let page: ChangePage;
    do {
      page = await this.changesPage(cursor, MAX_PAGE_SIZE, signal);
      if (page.hasMore && (!page.nextCursor || page.nextCursor === cursor)) {
        throw new VitalStreamApiError("The change feed did not advance: more changes, but no new cursor.");
      }
      yield page;
      cursor = page.nextCursor;
    } while (page.hasMore);
  }

  /**
   * Asks the owner's phone to write a sample. Needs a write scope. `unit` is sent as null for a category. With a signing
   * key the write is signed first; a value that is not finite throws.
   */
  async write(request: WriteRequest, signal?: AbortSignal): Promise<SampleWrite> {
    const body = { ...request, unit: request.unit ?? null };
    if (this.#signingKey) {
      const { idempotencyKey, type, startUs, endUs, value } = request;
      if (idempotencyKey == null || type == null || startUs == null || endUs == null || value == null) {
        throw new TypeError("A signed write names its idempotency key, type, times and value.");
      }
      const at = this.#now();
      const message = createMessage(
        await this.#account(signal), this.#credentialId,
        { idempotencyKey, type, startUs, endUs, value, unit: request.unit, cycleStart: request.cycleStart }, at);
      Object.assign(body, { signedAtMs: at, signature: toBase64(this.#signingKey.sign(message)) });
    }
    return this.#transport.json("POST", "writes", body, signal);
  }

  getWrite(writeId: string, signal?: AbortSignal): Promise<SampleWrite> {
    return this.#transport.json("GET", `writes/${id(writeId)}`, undefined, signal);
  }

  /** Asks the owner's phone to delete a sample this credential wrote. */
  async deleteSample(uuid: string, signal?: AbortSignal): Promise<SampleWrite> {
    const sample = id(uuid);
    if (!this.#signingKey) return this.#transport.json("DELETE", `samples/${sample}`, undefined, signal);
    const at = this.#now();
    const message = deleteMessage(await this.#account(signal), this.#credentialId, deleteKey(sample), sample, at);
    const headers = { "VitalStream-Signed-At": String(at), "VitalStream-Signature": toBase64(this.#signingKey.sign(message)) };
    return this.#transport.json("DELETE", `samples/${sample}`, undefined, signal, headers);
  }

  async #account(signal?: AbortSignal): Promise<string> {
    this.#userId ??= (await this.me(signal)).userId;
    return this.#userId;
  }
}

/** A UUID for a path; anything else is refused before it reaches a URL. */
export function id(value: string): string {
  const uuid = normalizeUuid(value);
  if (uuid === null) throw new TypeError("Not a UUID.");
  return uuid;
}

export function withQuery(path: string, query: Record<string, string | number | undefined>): string {
  const given = Object.entries(query).filter((entry): entry is [string, string | number] => entry[1] !== undefined);
  return given.length === 0 ? path : `${path}?${given.map(([k, v]) => `${k}=${encodeURIComponent(String(v))}`).join("&")}`;
}
