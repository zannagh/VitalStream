// The form in which this browser keeps its X25519 private key in IndexedDB. Normally that is the native key, which cannot
// be exported. WebKit stores such a key without an error and reads the whole record back as null, while AES keys survive.
// There, and only there, the key is kept wrapped (PKCS #8, AES-GCM) under an AES key that cannot be exported, bound to
// the account and the request. Our code never holds the raw key, but any script on this origin could unwrap it
// (docs/web-reading.md, "What the Worker does not stop").
import { uuidBytes } from "../../../clients/typescript/src/crypto/bytes.js";
import { canon } from "../../../clients/typescript/src/crypto/canon.js";
import { hpkeSeal } from "../../../clients/typescript/src/crypto/hpke.js";
import { generateReaderKey, openSealed, X25519_USES } from "./readerKey.js";

export interface WrappedKey {
  wrapping: CryptoKey;
  iv: Uint8Array;
  wrapped: ArrayBuffer;
}

export type KeptKey = CryptoKey | WrappedKey;

interface KeptPair {
  privateKey: KeptKey;
  publicKey: Uint8Array;
}

/** Writes a key to where the reader is kept and reads it back, leaving nothing there; null when it does not come back. */
export type KeyTrial = (key: KeptKey) => Promise<KeptKey | null>;

/** The browser gives neither form of the key back, so an approval would be lost at once. */
export class ReaderNotKeptError extends Error {
  override name = "ReaderNotKeptError";
}

// The request a key is bound to until the server has named one: the server is asked only once the key is known to keep.
const NO_REQUEST = "00000000-0000-0000-0000-000000000000";

const algorithm = (iv: Uint8Array, userId: string, requestId: string) => ({
  name: "AES-GCM",
  iv: iv as BufferSource,
  additionalData: canon("VS1", "reader-key-wrap", uuidBytes(userId), uuidBytes(requestId)) as BufferSource,
});

/** A new key pair in the form this browser gives back from its store. bindKey ties it to the request once that is known. */
export async function makeKeptKey(subtle: SubtleCrypto, trial: KeyTrial, userId: string): Promise<KeptPair> {
  const native = await generateReaderKey(subtle);
  if (await comesBack(subtle, trial, native, userId)) return native;
  let wrapped: KeptPair;
  try {
    wrapped = await generateWrapped(subtle, userId);
  } catch {
    throw new ReaderNotKeptError("This browser cannot wrap an X25519 key.");
  }
  if (await comesBack(subtle, trial, wrapped, userId)) return wrapped;
  throw new ReaderNotKeptError("This browser does not give a stored key back.");
}

/** Ties a wrapped key to the request the server made for it; a native key stays as it is. */
export async function bindKey(subtle: SubtleCrypto, key: KeptKey, userId: string, requestId: string): Promise<KeptKey> {
  if (!("wrapping" in key)) return key;
  return wrap(subtle, await unwrap(subtle, key, userId, NO_REQUEST, true), userId, requestId);
}

/** The usable key, which cannot be exported in either form. Throws for a key wrapped for another account or request. */
export async function openKey(subtle: SubtleCrypto, key: KeptKey, userId: string, requestId: string): Promise<CryptoKey> {
  return "wrapping" in key ? unwrap(subtle, key, userId, requestId, false) : key;
}

async function generateWrapped(subtle: SubtleCrypto, userId: string): Promise<KeptPair> {
  const pair = (await subtle.generateKey({ name: "X25519" }, true, X25519_USES)) as CryptoKeyPair;
  return {
    privateKey: await wrap(subtle, pair.privateKey, userId, NO_REQUEST),
    publicKey: new Uint8Array(await subtle.exportKey("raw", pair.publicKey)),
  };
}

async function wrap(subtle: SubtleCrypto, key: CryptoKey, userId: string, requestId: string): Promise<WrappedKey> {
  const wrapping = await subtle.generateKey({ name: "AES-GCM", length: 256 }, false, ["wrapKey", "unwrapKey"]);
  const iv = crypto.getRandomValues(new Uint8Array(12));
  return { wrapping, iv, wrapped: await subtle.wrapKey("pkcs8", key, wrapping, algorithm(iv, userId, requestId)) };
}

const unwrap = (subtle: SubtleCrypto, key: WrappedKey, userId: string, requestId: string, extractable: boolean) =>
  subtle.unwrapKey("pkcs8", key.wrapped, key.wrapping, algorithm(key.iv, userId, requestId), { name: "X25519" }, extractable, X25519_USES);

// Whether the key read back still opens what is sealed to its public half.
async function comesBack(subtle: SubtleCrypto, trial: KeyTrial, pair: KeptPair, userId: string): Promise<boolean> {
  try {
    const back = await trial(pair.privateKey);
    if (!back) return false;
    const privateKey = await openKey(subtle, back, userId, NO_REQUEST);
    const { enc, ciphertext } = hpkeSeal(pair.publicKey, new Uint8Array(), new Uint8Array([1]));
    await openSealed(subtle, { privateKey, publicKey: pair.publicKey }, enc, new Uint8Array(), ciphertext);
    return true;
  } catch {
    return false;
  }
}
