// How a browser reader signs each sealed read (docs/web-reading.md, vector vs1/reader-auth.json). The HMAC key comes
// from WebCrypto and cannot be exported: the browser keeps it, never the secret it was derived from.
import { canon } from "../crypto/canon.js";
import { FormatError, uuidBytes } from "../crypto/bytes.js";

export const SECRET_SIZE = 32;
export const MAX_SKEW_MS = 120_000;

/** HKDF-SHA256(secret, empty salt, canon("VS1", "reader-auth", user, request)) as a non-extractable HMAC-SHA256 key. */
export async function deriveReaderAuthKey(subtle: SubtleCrypto, secret: Uint8Array, userId: string, requestId: string, extractable = false): Promise<CryptoKey> {
  if (secret.length !== SECRET_SIZE) throw new FormatError("The secret has the wrong size.");
  const base = await subtle.importKey("raw", secret as BufferSource, "HKDF", false, ["deriveKey"]);
  const info = canon("VS1", "reader-auth", uuidBytes(userId), uuidBytes(requestId));
  return subtle.deriveKey(
    { name: "HKDF", hash: "SHA-256", salt: new Uint8Array(), info: info as BufferSource },
    base,
    { name: "HMAC", hash: "SHA-256", length: 256 },
    extractable,
    ["sign"],
  );
}

/** canon("VS1", "reader-request", method, path and query exactly as sent, grant id, time in ms). */
export function readerRequestMessage(method: string, pathAndQuery: string, grantId: string, timeMs: number): Uint8Array {
  if (!Number.isSafeInteger(timeMs)) throw new FormatError("The time is not a whole number of milliseconds.");
  return canon("VS1", "reader-request", method, pathAndQuery, uuidBytes(grantId), timeMs);
}

export async function signReaderRequest(subtle: SubtleCrypto, key: CryptoKey, message: Uint8Array): Promise<Uint8Array> {
  return new Uint8Array(await subtle.sign("HMAC", key, message as BufferSource));
}
