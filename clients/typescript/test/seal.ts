// Seals made-up records the way the phone does, for cases the vectors do not hold.
import { canon } from "../src/crypto/canon.js";
import { uuidBytes } from "../src/crypto/bytes.js";
import { aeadSeal } from "../src/crypto/hpke.js";
import type { OpenedDataKey } from "../src/crypto/keyRing.js";
import { BUCKET } from "../src/crypto/padding.js";
import { hex, load } from "./vectors.js";

export const dataKeyVector = load("vs1/data-key.json");
export const USER: string = dataKeyVector.context.user_id;
export const VITALS: OpenedDataKey = { group: "vitals", key: hex(dataKeyVector.data_key), commitTag: hex(dataKeyVector.commit_tag) };

export function sealRecord(key: OpenedDataKey, userId: string, type: string, payload: Uint8Array) {
  const record = {
    change: "stored", seq: 1, uuid: crypto.randomUUID(), type, group: key.group, startUs: 0, endUs: 500,
    sourceId: crypto.randomUUID(), payloadVersion: 1, dataKeyId: crypto.randomUUID(), nonce: "AAAAAAAAAAAAAAAA",
  };
  const padded = new Uint8Array((Math.floor(payload.length / BUCKET) + 1) * BUCKET);
  padded.set(payload);
  padded[payload.length] = 0x80;
  const aad = canon("VS1", "sample", uuidBytes(userId), key.group, uuidBytes(record.uuid), type, 0, 500, uuidBytes(record.sourceId), 1, key.commitTag);
  return { ...record, ciphertext: Buffer.from(aeadSeal(key.key, new Uint8Array(12), padded, aad)).toString("base64") };
}
