// The browser's X25519 key: made by WebCrypto so its private half never exists as bytes in our code; how it is kept is in
// keptKey.ts. WebCrypto has no ChaCha20-Poly1305, so deriveBits gives the Diffie-Hellman result and the TypeScript
// client's HPKE does the rest.
import { aeadOpen, derive } from "../../../clients/typescript/src/crypto/hpke.js";
import { wipe } from "../../../clients/typescript/src/crypto/bytes.js";
import { isAcceptableX25519 } from "../../../clients/typescript/src/crypto/publicKeyRules.js";

export const X25519_USES: KeyUsage[] = ["deriveBits"];

export interface ReaderKeyPair {
  privateKey: CryptoKey;
  publicKey: Uint8Array;
}

/** The browser cannot make an X25519 key WebCrypto keeps; it is refused rather than given an exportable one. */
export class ReaderUnsupportedError extends Error {
  override name = "ReaderUnsupportedError";
}

/** A new key pair whose private key cannot be exported. */
export async function generateReaderKey(subtle: SubtleCrypto): Promise<ReaderKeyPair> {
  let pair: CryptoKeyPair;
  try {
    pair = (await subtle.generateKey({ name: "X25519" }, false, X25519_USES)) as CryptoKeyPair;
  } catch {
    throw new ReaderUnsupportedError("This browser cannot keep an X25519 key in WebCrypto.");
  }
  if (pair.privateKey.extractable) throw new ReaderUnsupportedError("The private key would be exportable.");
  return { privateKey: pair.privateKey, publicKey: new Uint8Array(await subtle.exportKey("raw", pair.publicKey)) };
}

/** Opens an HPKE (base mode, VS1 suite) message sealed to the key pair; throws when it does not open. */
export async function openSealed(
  subtle: SubtleCrypto, pair: ReaderKeyPair, enc: Uint8Array, info: Uint8Array, ciphertext: Uint8Array,
): Promise<Uint8Array> {
  if (!isAcceptableX25519(enc)) throw new Error("The encapsulated key is not acceptable.");
  const sender = await subtle.importKey("raw", enc as BufferSource, { name: "X25519" }, true, []);
  const dh = new Uint8Array(await subtle.deriveBits({ name: "X25519", public: sender }, pair.privateKey, 256));
  let schedule: ReturnType<typeof derive> | null = null;
  try {
    schedule = derive(dh, enc, pair.publicKey, info);
    return aeadOpen(schedule.key, schedule.baseNonce, ciphertext, new Uint8Array());
  } finally {
    wipe(dh, schedule?.sharedSecret, schedule?.key);
  }
}
