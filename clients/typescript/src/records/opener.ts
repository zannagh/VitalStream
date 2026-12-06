import { normalizeUuid } from "../crypto/bytes.js";
import { KeyRing } from "../crypto/keyRing.js";
import { openSamplePayload } from "../crypto/samplePayload.js";
import { list, object, text, uuid } from "./read.js";
import type { ReceiverKey } from "./receiverKey.js";
import type { OpenedRecord, SealedRecord } from "./types.js";

/**
 * Opens sealed records, from an API page or a webhook message, with your private key. Keys locked to another
 * credential or account are refused, so a server cannot slip in records of a bundle you never asked for.
 */
export class SealedRecordOpener {
  readonly #key: ReceiverKey;
  readonly #credentialId: string;
  #userId: string | null;

  /**
   * @param credentialId The API credential, webhook or management key the keys must be locked to.
   * @param userId The account the records must belong to. When left out, this instance keeps the account of the first
   *   bundle whose group key opens, and every later bundle must match it. The pin lives only in this instance.
   */
  constructor(key: ReceiverKey, credentialId: string, userId?: string) {
    const credential = normalizeUuid(credentialId);
    const account = userId === undefined ? null : normalizeUuid(userId);
    if (credential === null || (userId !== undefined && account === null)) throw new TypeError("Ids are UUIDs.");
    this.#key = key;
    this.#credentialId = credential;
    this.#userId = account;
  }

  /** The account records must belong to; null until the first bundle when none was given. */
  get userId(): string | null {
    return this.#userId;
  }

  /**
   * Opens every record. One that does not verify, is malformed, or comes with keys of another credential or account
   * comes back as "refused"; the others still open. Throws WrongPrivateKeyError when the key opens no group key.
   */
  open(keys: unknown, records: unknown): OpenedRecord[] {
    const items = list(records);
    if (items.length === 0) return [];
    const ring = this.#ring(keys);
    try {
      return items.map((record) => openRecord(ring, record));
    } finally {
      ring?.dispose();
    }
  }

  // The account is kept only once a group key of the bundle opened, so a bundle the key cannot open pins nothing.
  #ring(keys: unknown): KeyRing | null {
    const k = object(keys);
    const [user, credential] = [uuid(k?.userId), uuid(k?.credentialId)];
    if (!user || credential !== this.#credentialId || (this.#userId !== null && this.#userId !== user)) return null;
    const ring = KeyRing.open(k, this.#key.privateKeyBytes(), user, credential);
    if (ring.openedGroups > 0) {
      this.#userId ??= user;
      if (this.#userId === user) return ring;
    }
    ring.dispose();
    return null;
  }
}

/** Opens one record with the keys of its bundle; a record the ring cannot open comes back refused. */
export function openRecord(ring: KeyRing | null, record: unknown): OpenedRecord {
  const r = object(record);
  if (r === null) return { record: null, status: "refused", payload: null };
  const sealed = r as unknown as SealedRecord;
  const change = text(r.change);
  if (change === "deleted") return { record: sealed, status: "deleted", payload: null };
  if (change === null) return { record: sealed, status: "refused", payload: null };
  if (r.ciphertext === undefined || r.ciphertext === null) return { record: sealed, status: "unavailable", payload: null };
  const dataKeyId = uuid(r.dataKeyId);
  const dataKey = ring && dataKeyId ? ring.get(dataKeyId) : undefined;
  const payload = dataKey && ring ? openSamplePayload(dataKey, ring.userId, r) : null;
  return { record: sealed, status: payload ? "opened" : "refused", payload };
}
