// What the Worker holds while a page is open: the checked grant and manifest, and the group keys opened with the browser's
// key. Each group key must belong to the public key the signed manifest lists for its group and epoch, so a server cannot
// slip in a key of its own. Group keys live only here, as bytes, until wipe().
import { x25519 } from "@noble/curves/ed25519.js";
import { equalConstantTime, uuidBytes, wipe } from "../../../clients/typescript/src/crypto/bytes.js";
import { canon } from "../../../clients/typescript/src/crypto/canon.js";
import { KeyRing } from "../../../clients/typescript/src/crypto/keyRing.js";
import { type BrowserGrant, verifyBrowserGrant } from "../../../clients/typescript/src/grants/browserGrant.js";
import { grantHash, type PhoneManifest, readPhoneManifest } from "../../../clients/typescript/src/grants/phoneManifest.js";
import { bytes, list, object, text, uuid, whole } from "../../../clients/typescript/src/records/read.js";
import { openRecord } from "../../../clients/typescript/src/records/opener.js";
import type { OpenedRecord } from "../../../clients/typescript/src/records/types.js";
import { openSealed } from "./readerKey.js";
import type { StoredReader } from "./readerStore.js";

/** The grant or manifest does not belong to this browser, its account or its pinned identity key. */
export class GrantMismatchError extends Error {
  override name = "GrantMismatchError";
}

/** The manifest is of another identity key than the pinned one: renewed keys, or something wrong. The pin stays. */
export class IdentityChangedError extends GrantMismatchError {
  override name = "IdentityChangedError";

  constructor(readonly identityPublicKey: Uint8Array) {
    super("The account identity key changed.");
  }
}

/** What the browser keeps, with the private key ready to use (openKey). */
export type OpenedReader = StoredReader & { privateKey: CryptoKey };

export class ReaderSession {
  readonly #groups = new Map<string, Uint8Array>();

  private constructor(
    private readonly subtle: SubtleCrypto,
    private readonly stored: OpenedReader,
    readonly grant: BrowserGrant,
    readonly manifest: PhoneManifest,
  ) {}

  /**
   * Checks the signed grant and the newest manifest against what this browser keeps. Without a pinned identity key it
   * takes the manifest's, which the caller stores (first use); afterwards a manifest of another identity key is refused.
   */
  static open(subtle: SubtleCrypto, stored: OpenedReader, signedGrant: Uint8Array, signedManifest: Uint8Array, nowMs: number): ReaderSession {
    const manifest = readPhoneManifest(signedManifest);
    const pin = stored.identityPin;
    if (manifest.userId !== stored.userId) throw new GrantMismatchError("The manifest is for another account.");
    if (pin && !equalConstantTime(pin, manifest.identityPublicKey)) throw new IdentityChangedError(manifest.identityPublicKey);
    const grant = verifyBrowserGrant(signedGrant, stored.userId, manifest.identityPublicKey, nowMs);
    const hash = grantHash(signedGrant);
    const listed = manifest.grants.some((g) => g.grantId === grant.grantId && equalConstantTime(g.hash, hash));
    const groupsFit = grant.groups.every((group) => manifest.groups.some((g) => g.group === group.group && g.groupEpoch === group.groupEpoch));
    if (grant.grantId !== stored.grantId || grant.requestId !== stored.requestId || !listed
      || grant.keyEpoch !== manifest.keyEpoch || !groupsFit || !equalConstantTime(grant.receiverPublicKey, stored.publicKey)) {
      throw new GrantMismatchError("The grant is not this browser's, or the manifest does not list it.");
    }
    return new ReaderSession(subtle, stored, grant, manifest);
  }

  /** Opens a sealed page (`keys` and `records`); keys of another account, grant or key epoch open nothing. */
  async openPage(page: unknown): Promise<OpenedRecord[]> {
    const p = object(page);
    const keys = object(p?.keys);
    const fits = uuid(keys?.userId) === this.stored.userId && uuid(keys?.credentialId) === this.grant.grantId
      && whole(keys?.keyEpoch) === this.grant.keyEpoch;
    if (fits) await this.#openGroups(list(keys?.groups));
    const ring = fits ? KeyRing.withGroupKeys(keys, this.#groups, this.stored.userId) : null;
    try {
      return list(p?.records).map((record) => openRecord(ring, record));
    } finally {
      ring?.dispose();
    }
  }

  wipe(): void {
    wipe(...this.#groups.values());
    this.#groups.clear();
  }

  async #openGroups(wraps: unknown[]): Promise<void> {
    for (const wrap of wraps) {
      const w = object(wrap);
      const [wrapId, group, epoch, enc, ciphertext] = [uuid(w?.wrapId), text(w?.group), whole(w?.groupEpoch), bytes(w?.enc), bytes(w?.ciphertext)];
      const name = `${group}/${epoch}`;
      const listed = this.manifest.groups.find((g) => g.group === group && g.groupEpoch === epoch);
      const granted = this.grant.groups.some((g) => g.group === group && g.groupEpoch === epoch);
      if (!wrapId || group === null || epoch === null || !enc || !ciphertext || !listed || !granted || this.#groups.has(name)) continue;
      const info = canon("VS1", "receiver-wrap", uuidBytes(this.stored.userId), uuidBytes(wrapId), uuidBytes(this.grant.grantId),
        this.grant.keyEpoch, group, epoch);
      const key = await this.#tryOpen(enc, info, ciphertext);
      if (key && equalConstantTime(x25519.getPublicKey(key), listed.publicKey)) {
        this.#groups.set(name, key);
      } else {
        wipe(key);
      }
    }
  }

  async #tryOpen(enc: Uint8Array, info: Uint8Array, ciphertext: Uint8Array): Promise<Uint8Array | null> {
    try {
      const key = await openSealed(this.subtle, this.stored, enc, info, ciphertext);
      return key.length === 32 ? key : (wipe(key), null);
    } catch {
      return null;
    }
  }
}
