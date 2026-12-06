import { equalConstantTime, uuidBytes, wipe } from "./bytes.js";
import { canon } from "./canon.js";
import { hkdf32, hpkeOpen, KEY_LENGTH } from "./hpke.js";
import { hmac } from "@noble/hashes/hmac.js";
import { sha256 } from "@noble/hashes/sha2.js";
import { bytes, list, object, text, uuid, whole } from "../records/read.js";

/** An opened data key and the group and commit tag it was checked against. */
export interface OpenedDataKey {
  group: string;
  key: Uint8Array;
  commitTag: Uint8Array;
}

/** The private key opens none of the group keys it was given: it is not the one of this credential. */
export class WrongPrivateKeyError extends Error {
  override name = "WrongPrivateKeyError";
}

/** The commit tag a data key must carry: HMAC(HKDF(key, canon("VS1","commit")), canon("VS1","commit")). */
export function commitTag(dataKey: Uint8Array): Uint8Array {
  const commit = canon("VS1", "commit");
  const commitKey = hkdf32(dataKey, commit);
  try {
    return hmac(sha256, commitKey, commit);
  } finally {
    wipe(commitKey);
  }
}

/** The data key, or null when it does not open, is not 32 bytes, or carries another commit tag. */
export function openDataKey(sealed: unknown, userId: string, groupKey: Uint8Array): OpenedDataKey | null {
  const k = object(sealed);
  const [group, epoch, enc, wrapped, tag] = [text(k?.group), whole(k?.groupEpoch), bytes(k?.enc), bytes(k?.wrapped), bytes(k?.commitTag)];
  if (group === null || epoch === null || !enc || !wrapped || !tag) return null;
  let key: Uint8Array;
  try {
    key = hpkeOpen(groupKey, enc, canon("VS1", "dek", uuidBytes(userId), group, epoch), wrapped);
  } catch {
    return null;
  }
  if (key.length !== KEY_LENGTH || !equalConstantTime(commitTag(key), tag)) {
    wipe(key);
    return null;
  }
  return { group, key, commitTag: tag };
}

/** Opens the group keys with the private key and the data keys with them. Group keys are wiped once used. */
export class KeyRing {
  private constructor(
    readonly userId: string,
    readonly openedGroups: number,
    private readonly dataKeys: Map<string, OpenedDataKey>,
  ) {}

  /** Opens what it can; throws only when the private key opens none of the group keys offered. */
  static open(keys: unknown, privateKey: Uint8Array, userId: string, credentialId: string): KeyRing {
    const k = object(keys);
    const groups = openGroups(k, privateKey, userId, credentialId);
    try {
      return KeyRing.withGroupKeys(k, groups, userId);
    } finally {
      wipe(...groups.values());
    }
  }

  /**
   * Opens the data keys with group keys opened elsewhere, by "group/epoch" (a browser reader's Worker opens them with a
   * key it cannot export). The group keys stay the caller's: they are neither kept nor wiped here.
   */
  static withGroupKeys(keys: unknown, groups: ReadonlyMap<string, Uint8Array>, userId: string): KeyRing {
    const opened = new Map<string, OpenedDataKey>();
    for (const sealed of list(object(keys)?.dataKeys)) {
      const d = object(sealed);
      const [id, group, epoch] = [uuid(d?.id), text(d?.group), whole(d?.groupEpoch)];
      const groupKey = group !== null && epoch !== null ? groups.get(`${group}/${epoch}`) : undefined;
      const key = id && groupKey ? openDataKey(d, userId, groupKey) : null;
      if (id && key) {
        wipe(opened.get(id)?.key);
        opened.set(id, key);
      }
    }
    return new KeyRing(userId, groups.size, opened);
  }

  get(id: string): OpenedDataKey | undefined {
    return this.dataKeys.get(id);
  }

  dispose(): void {
    for (const key of this.dataKeys.values()) wipe(key.key);
    this.dataKeys.clear();
  }
}

function openGroups(k: Record<string, unknown> | null, privateKey: Uint8Array, userId: string, credentialId: string): Map<string, Uint8Array> {
  const epoch = whole(k?.keyEpoch);
  const groups = new Map<string, Uint8Array>();
  const offered = list(k?.groups);
  for (const sealed of offered) {
    const g = object(sealed);
    const [wrapId, group, groupEpoch, enc, ciphertext] = [uuid(g?.wrapId), text(g?.group), whole(g?.groupEpoch), bytes(g?.enc), bytes(g?.ciphertext)];
    if (epoch === null || !wrapId || group === null || groupEpoch === null || !enc || !ciphertext) continue;
    try {
      const info = canon("VS1", "receiver-wrap", uuidBytes(userId), uuidBytes(wrapId), uuidBytes(credentialId), epoch, group, groupEpoch);
      const key = hpkeOpen(privateKey, enc, info, ciphertext);
      if (key.length === KEY_LENGTH) {
        wipe(groups.get(`${group}/${groupEpoch}`));
        groups.set(`${group}/${groupEpoch}`, key);
      } else {
        wipe(key);
      }
    } catch {
      // A group key that does not open leaves its records refused.
    }
  }
  if (groups.size === 0 && offered.length > 0) {
    throw new WrongPrivateKeyError("The private key opens none of the group keys; is it the one of this credential?");
  }
  return groups;
}
