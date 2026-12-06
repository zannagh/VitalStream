// RFC 9180 HPKE, base mode, single shot: DHKEM(X25519, HKDF-SHA256), HKDF-SHA256, ChaCha20-Poly1305.
import { chacha20poly1305 } from "@noble/ciphers/chacha.js";
import { x25519 } from "@noble/curves/ed25519.js";
import { expand, extract, hkdf } from "@noble/hashes/hkdf.js";
import { sha256 } from "@noble/hashes/sha2.js";
import { concat, FormatError, utf8, wipe } from "./bytes.js";

const KEM = new Uint8Array([...utf8("KEM"), 0, 0x20]);
const SUITE = new Uint8Array([...utf8("HPKE"), 0, 0x20, 0, 1, 0, 3]);
const VERSION = utf8("HPKE-v1");
export const KEY_LENGTH = 32;
export const NONCE_LENGTH = 12;
const TAG_LENGTH = 16;

/** HKDF-SHA256 without salt, 32 bytes. */
export const hkdf32 = (ikm: Uint8Array, info: Uint8Array): Uint8Array => hkdf(sha256, ikm, undefined, info, 32);

/** Opens ChaCha20-Poly1305 ciphertext and tag; throws when it does not verify or a length is wrong. */
export function aeadOpen(key: Uint8Array, nonce: Uint8Array, sealed: Uint8Array, aad: Uint8Array): Uint8Array {
  if (key.length !== KEY_LENGTH || nonce.length !== NONCE_LENGTH || sealed.length < TAG_LENGTH) {
    throw new FormatError("Sealed data is malformed.");
  }
  return chacha20poly1305(key, nonce, aad).decrypt(sealed);
}

export const aeadSeal = (key: Uint8Array, nonce: Uint8Array, plaintext: Uint8Array, aad: Uint8Array): Uint8Array =>
  chacha20poly1305(key, nonce, aad).encrypt(plaintext);

export const publicKeyOf = (privateKey: Uint8Array): Uint8Array => x25519.getPublicKey(checked(privateKey));

export const newPrivateKey = (): Uint8Array => x25519.utils.randomSecretKey();

/** Opens a message sealed to `privateKey`; throws when it does not open. */
export function hpkeOpen(privateKey: Uint8Array, enc: Uint8Array, info: Uint8Array, ciphertext: Uint8Array, aad: Uint8Array = new Uint8Array()): Uint8Array {
  const dh = x25519.getSharedSecret(checked(privateKey), checked(enc));
  const schedule = derive(dh, enc, publicKeyOf(privateKey), info);
  try {
    return aeadOpen(schedule.key, schedule.baseNonce, ciphertext, aad);
  } finally {
    wipe(schedule.sharedSecret, schedule.key);
  }
}

/** Seals to `publicKey` with a fresh ephemeral key, or the given one in tests. */
export function hpkeSeal(publicKey: Uint8Array, info: Uint8Array, plaintext: Uint8Array, aad: Uint8Array = new Uint8Array(), ephemeral?: Uint8Array): { enc: Uint8Array; ciphertext: Uint8Array } {
  const secret = ephemeral ?? newPrivateKey();
  const enc = x25519.getPublicKey(secret);
  const schedule = derive(x25519.getSharedSecret(secret, checked(publicKey)), enc, publicKey, info);
  try {
    return { enc, ciphertext: aeadSeal(schedule.key, schedule.baseNonce, plaintext, aad) };
  } finally {
    wipe(schedule.sharedSecret, schedule.key);
    if (!ephemeral) wipe(secret);
  }
}

/** The shared secret and key schedule of base mode, from the Diffie-Hellman result, which it overwrites. */
export function derive(dh: Uint8Array, enc: Uint8Array, recipientPublic: Uint8Array, info: Uint8Array) {
  const eae = labeledExtract(KEM, new Uint8Array(), "eae_prk", dh);
  const sharedSecret = labeledExpand(KEM, eae, "shared_secret", concat(enc, recipientPublic), 32);
  const empty = new Uint8Array();
  const context = concat(new Uint8Array([0]), labeledExtract(SUITE, empty, "psk_id_hash", empty), labeledExtract(SUITE, empty, "info_hash", info));
  const secret = labeledExtract(SUITE, sharedSecret, "secret", empty);
  const result = {
    sharedSecret,
    key: labeledExpand(SUITE, secret, "key", context, KEY_LENGTH),
    baseNonce: labeledExpand(SUITE, secret, "base_nonce", context, NONCE_LENGTH),
  };
  wipe(dh, eae, secret);
  return result;
}

function checked(key: Uint8Array): Uint8Array {
  if (!(key instanceof Uint8Array) || key.length !== 32) throw new FormatError("An X25519 key has 32 bytes.");
  return key;
}

// The labeled input holds the Diffie-Hellman result or a secret: it is overwritten once used.
function labeledExtract(suite: Uint8Array, salt: Uint8Array, label: string, ikm: Uint8Array): Uint8Array {
  const labeled = concat(VERSION, suite, utf8(label), ikm);
  try {
    return extract(sha256, labeled, salt);
  } finally {
    wipe(labeled);
  }
}

const labeledExpand = (suite: Uint8Array, prk: Uint8Array, label: string, info: Uint8Array, length: number): Uint8Array =>
  expand(sha256, prk, concat(new Uint8Array([length >> 8, length & 0xff]), VERSION, suite, utf8(label), info), length);
