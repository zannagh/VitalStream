// A phone-signed key manifest, version 2 (docs/phone-keys.md, vector vs1/phone-manifest.json): what a browser reader
// needs of it. It reads strictly and checks the identity key's signature; it does not walk the chain.
import { ed25519 } from "@noble/curves/ed25519.js";
import { sha256 } from "@noble/hashes/sha2.js";
import { canon } from "../crypto/canon.js";
import { CanonReader } from "../crypto/canonReader.js";
import { FormatError, uuidBytes } from "../crypto/bytes.js";

const KEY_SIZE = 32;
const SIGNATURE_SIZE = 64;
const HASH_SIZE = 32;
const ROTATION = 3n;

export interface ManifestGroup {
  group: string;
  groupEpoch: number;
  publicKey: Uint8Array;
}

export interface ManifestGrantEntry {
  grantId: string;
  hash: Uint8Array;
}

export interface PhoneManifest {
  userId: string;
  keyEpoch: number;
  counter: number;
  signedAtMs: number;
  identityPublicKey: Uint8Array;
  groups: ManifestGroup[];
  grants: ManifestGrantEntry[];
}

/**
 * Reads a signed manifest and checks that its own identity key signed it; throws FormatError otherwise. A routine
 * rotation (change 3) may carry the pinned phone's co-signature as a third field; it is read but not checked here, since
 * that needs the pin.
 */
export function readPhoneManifest(signed: Uint8Array): PhoneManifest {
  const outer = new CanonReader(signed);
  const body = outer.field();
  const signature = outer.field(SIGNATURE_SIZE);
  const coSigned = !outer.atEnd;
  if (coSigned) outer.field(SIGNATURE_SIZE);
  outer.end();
  const { manifest, encoded, change } = parseBody(body);
  if (!sameBytes(encoded, body)) throw new FormatError("The manifest is not in its one encoding.");
  if (coSigned && change !== ROTATION) throw new FormatError("Only a routine rotation carries a co-signature.");
  if (!verifies(signature, body, manifest.identityPublicKey)) throw new FormatError("The manifest's signature does not verify.");
  return manifest;
}

function verifies(signature: Uint8Array, body: Uint8Array, publicKey: Uint8Array): boolean {
  try {
    return ed25519.verify(signature, body, publicKey, { zip215: false });
  } catch {
    return false;
  }
}

/** The SHA-256 of a signed grant, as manifests list it. */
export const grantHash = (signedGrant: Uint8Array): Uint8Array => sha256(signedGrant);

function parseBody(body: Uint8Array) {
  const r = new CanonReader(body);
  r.expect("VS1");
  r.expect("key-manifest");
  if (r.int64() !== 2n) throw new FormatError("Unknown manifest version.");
  r.expect("phone");
  const userId = r.uuid();
  const [keyEpoch, counter, signedAt] = [r.int64(), r.int64(), r.int64()];
  const previousHash = r.field();
  const change = r.int64();
  const identity = r.field(KEY_SIZE);
  const [previousIdentity, previousSignature] = [r.field(), r.field()];
  const signingPhone = r.uuid();
  const phones = r.field();
  const groupsField = r.field();
  const grantsField = r.field();
  r.end();
  const groups = readList(groupsField, (g) => ({ group: g.ascii(), groupEpoch: safe(g.int64()), publicKey: g.field(KEY_SIZE) }));
  const grants = readList(grantsField, (g) => ({ grantId: g.uuid(), hash: g.field(HASH_SIZE) }));
  const encoded = canon("VS1", "key-manifest", 2n, "phone", uuidBytes(userId), keyEpoch, counter, signedAt, previousHash, change, identity,
    previousIdentity, previousSignature, uuidBytes(signingPhone), phones,
    canon(...groups.flatMap((g) => [g.group, BigInt(g.groupEpoch), g.publicKey])),
    canon(...grants.flatMap((g) => [uuidBytes(g.grantId), g.hash])));
  const manifest: PhoneManifest = {
    userId, keyEpoch: safe(keyEpoch), counter: safe(counter), signedAtMs: safe(signedAt), identityPublicKey: identity, groups, grants,
  };
  return { manifest, encoded, change };
}

function readList<T>(field: Uint8Array, item: (r: CanonReader) => T): T[] {
  const r = new CanonReader(field);
  const items: T[] = [];
  while (!r.atEnd) items.push(item(r));
  return items;
}

function safe(value: bigint): number {
  if (value < 0n || value > BigInt(Number.MAX_SAFE_INTEGER)) throw new FormatError("A manifest number is out of range.");
  return Number(value);
}

const sameBytes = (a: Uint8Array, b: Uint8Array) => a.length === b.length && a.every((x, i) => x === b[i]);
