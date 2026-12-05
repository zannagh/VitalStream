import { uuidBytes, wipe } from "./bytes.js";
import { canon } from "./canon.js";
import { aeadOpen } from "./hpke.js";
import type { OpenedDataKey } from "./keyRing.js";
import { removePadding } from "./padding.js";
import { contradicts } from "./typeGroups.js";
import { bytes, object, text, uuid, whole } from "../records/read.js";

/** The unpadded payload, or null when it does not verify, is malformed, or claims a type of another group. */
export function openSamplePayload(key: OpenedDataKey, userId: string, record: unknown): Uint8Array | null {
  const r = object(record);
  const [id, type, group, start, end, source, version, nonce, ciphertext] = [
    uuid(r?.uuid), text(r?.type), text(r?.group), whole(r?.startUs), whole(r?.endUs),
    uuid(r?.sourceId), whole(r?.payloadVersion), bytes(r?.nonce), bytes(r?.ciphertext),
  ];
  if (!id || type === null || group !== key.group || start === null || end === null || !source || version === null || !nonce || !ciphertext) {
    return null;
  }
  if (contradicts(type, key.group)) return null;
  let padded: Uint8Array;
  try {
    const aad = canon("VS1", "sample", uuidBytes(userId), key.group, uuidBytes(id), type, start, end, uuidBytes(source), version, key.commitTag);
    padded = aeadOpen(key.key, nonce, ciphertext, aad);
  } catch {
    return null;
  }
  const payload = removePadding(padded);
  wipe(padded);
  return payload;
}
