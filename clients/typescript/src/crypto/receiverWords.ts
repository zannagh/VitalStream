import { sha256 } from "@noble/hashes/sha2.js";
import { canon } from "./canon.js";
import { WORDS } from "../generated/wordlist.js";

/**
 * A receiver key's eight words, as the phone shows them before it re-approves the key after the move to phone keys:
 * fingerprint = SHA-256(canon("VS1", "fingerprint", "api-receiver", key)); word i is number u32_be(fingerprint[4i..4i+3])
 * mod 7776 of the EFF large wordlist. Vector: vs1/receiver-words.json.
 */
export function receiverWords(publicKey: Uint8Array): string[] {
  return fingerprintWords("api-receiver", publicKey);
}

/** The eight words of a key under a fingerprint role: `api-receiver` for a receiver key, `api-signer` for a signing key. */
export function fingerprintWords(role: "api-receiver" | "api-signer", publicKey: Uint8Array): string[] {
  if (publicKey.length !== 32) throw new RangeError("A key has 32 bytes.");
  const fingerprint = sha256(canon("VS1", "fingerprint", role, publicKey));
  const view = new DataView(fingerprint.buffer, fingerprint.byteOffset, fingerprint.byteLength);
  return Array.from({ length: 8 }, (_, i) => WORDS[view.getUint32(4 * i) % WORDS.length] ?? "");
}
