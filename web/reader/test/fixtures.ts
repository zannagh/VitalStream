// A made-up phone account for the reader's tests: identity key, manifest, a grant for a WebCrypto reader key, the
// phone's wraps of the group keys, and sealed records. Built with the same canon encodings the server and phone use.
import { ed25519, x25519 } from "@noble/curves/ed25519.js";
import { sha256 } from "@noble/hashes/sha2.js";
import { webcrypto } from "node:crypto";
import { toBase64, uuidBytes } from "../../../clients/typescript/src/crypto/bytes.js";
import { canon } from "../../../clients/typescript/src/crypto/canon.js";
import { aeadSeal, hpkeSeal } from "../../../clients/typescript/src/crypto/hpke.js";
import { commitTag } from "../../../clients/typescript/src/crypto/keyRing.js";
import { BUCKET } from "../../../clients/typescript/src/crypto/padding.js";
import { generateReaderKey } from "../src/readerKey.js";
import type { OpenedReader } from "../src/readerSession.js";
import type { StoredReader } from "../src/readerStore.js";

export const subtle = webcrypto.subtle as unknown as SubtleCrypto;
export const USER = "00000000-0000-4000-8000-000000000001";
export const NOW = 1_796_000_000_000;
const DAY = 86_400_000;
const id = () => crypto.randomUUID();
const random = (n: number) => crypto.getRandomValues(new Uint8Array(n));

export interface Account {
  identity: Uint8Array;
  groups: Map<string, { epoch: number; key: Uint8Array }>;
  stored: OpenedReader;
  grant: Uint8Array;
  manifest: Uint8Array;
}

export async function account(groupNames = ["activity", "vitals"], grantedGroups = ["activity"]): Promise<Account> {
  const identity = random(32);
  const groups = new Map(groupNames.map((g) => [g, { epoch: 1, key: x25519.utils.randomSecretKey() }]));
  const pair = await generateReaderKey(subtle);
  const authKey = await subtle.generateKey({ name: "HMAC", hash: "SHA-256" }, false, ["sign"]) as CryptoKey;
  const stored: OpenedReader = { userId: USER, requestId: id(), grantId: id(), privateKey: pair.privateKey, publicKey: pair.publicKey, authKey };
  const grant = signGrant(identity, stored, grantedGroups);
  return { identity, groups, stored, grant, manifest: signManifest(identity, groups, [[stored.grantId ?? "", sha256(grant)]]) };
}

export function signGrant(identity: Uint8Array, stored: StoredReader, groups: string[], receiver = stored.publicKey, nowMs = NOW): Uint8Array {
  const list = canon(...[...groups].sort().flatMap((g) => [g, 1]));
  const body = canon("VS1", "key-grant", 2, uuidBytes(USER), uuidBytes(stored.grantId ?? ""), "browser", "read", 1, receiver, list,
    uuidBytes(stored.requestId), nowMs, nowMs + 30 * DAY);
  return canon(body, ed25519.sign(body, identity));
}

export function signManifest(identity: Uint8Array, groups: Map<string, { epoch: number; key: Uint8Array }>, grants: [string, Uint8Array][]): Uint8Array {
  const phone = canon(uuidBytes(id()), random(32), random(32));
  const groupList = canon(...[...groups].sort(([a], [b]) => (a < b ? -1 : 1)).flatMap(([g, v]) => [g, v.epoch, x25519.getPublicKey(v.key)]));
  const grantList = canon(...[...grants].sort(([a], [b]) => (a < b ? -1 : 1)).flatMap(([g, h]) => [uuidBytes(g), h]));
  const body = canon("VS1", "key-manifest", 2, "phone", uuidBytes(USER), 1, 2, NOW, random(32), 0, ed25519.getPublicKey(identity),
    new Uint8Array(), new Uint8Array(), uuidBytes(id()), phone, groupList, grantList);
  return canon(body, ed25519.sign(body, identity));
}

/** A page as /account/sealed/samples answers it: the phone's wrap of the group key and records under one data key. */
/** A record's own type and times, where a test needs others than the group's usual type over [0, 500). */
export interface RecordShape { type?: string; startUs?: number; endUs?: number }

export function page(
  a: Account, group: string, payloads: string[], wrapped = a.groups.get(group)?.key ?? random(32), credentialId = a.stored.grantId, shape: RecordShape = {},
) {
  const epoch = a.groups.get(group)?.epoch ?? 1;
  const wrapId = id();
  const info = canon("VS1", "receiver-wrap", uuidBytes(USER), uuidBytes(wrapId), uuidBytes(a.stored.grantId ?? ""), 1, group, epoch);
  const wrap = hpkeSeal(a.stored.publicKey, info, wrapped);
  const dataKey = random(32);
  const groupPublic = x25519.getPublicKey(a.groups.get(group)?.key ?? random(32));
  const sealedKey = hpkeSeal(groupPublic, canon("VS1", "dek", uuidBytes(USER), group, epoch), dataKey);
  const dataKeyId = id();
  const tag = commitTag(dataKey);
  return {
    keys: {
      userId: USER, credentialId, keyEpoch: 1,
      groups: [{ wrapId, group, groupEpoch: epoch, enc: toBase64(wrap.enc), ciphertext: toBase64(wrap.ciphertext) }],
      dataKeys: [{ id: dataKeyId, group, groupEpoch: epoch, enc: toBase64(sealedKey.enc), wrapped: toBase64(sealedKey.ciphertext), commitTag: toBase64(tag) }],
    },
    records: payloads.map((text) => record(group, dataKeyId, dataKey, tag, text, shape)),
  };
}

function record(group: string, dataKeyId: string, dataKey: Uint8Array, tag: Uint8Array, text: string, shape: RecordShape) {
  const [uuid, sourceId] = [id(), id()];
  const type = shape.type ?? (group === "vitals" ? "HKQuantityTypeIdentifierHeartRate" : "HKQuantityTypeIdentifierStepCount");
  const [startUs, endUs] = [shape.startUs ?? 0, shape.endUs ?? 500];
  const payload = new TextEncoder().encode(text);
  const padded = new Uint8Array((Math.floor(payload.length / BUCKET) + 1) * BUCKET);
  padded.set(payload);
  padded[payload.length] = 0x80;
  const aad = canon("VS1", "sample", uuidBytes(USER), group, uuidBytes(uuid), type, startUs, endUs, uuidBytes(sourceId), 1, tag);
  const ciphertext = aeadSeal(dataKey, new Uint8Array(12), padded, aad);
  return { change: "stored", seq: 1, uuid, type, group, startUs, endUs, sourceId, payloadVersion: 1, dataKeyId, nonce: toBase64(new Uint8Array(12)), ciphertext: toBase64(ciphertext) };
}
