import { fromHex } from "./bytes.js";

// The same rules as the server's PublicKeyRules: a canonical encoding below 2^255 - 19 with the top bit clear, and none of
// the u-coordinates of the Montgomery points of order 1, 2, 4 and 8 (libsodium's list).
const FIELD_PRIME = (1n << 255n) - 19n;
const SMALL_ORDER_X25519 = [
  "0000000000000000000000000000000000000000000000000000000000000000",
  "0100000000000000000000000000000000000000000000000000000000000000",
  "ecffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff7f",
  "e0eb7a7c3b41b8ae1656e3faf19fc46ada098deb9c32b1fd866205165f49b800",
  "5f9c95bca3508c24b1d0b1559c83ef5b04445cc4581c8e86d8224eddd09f1157",
].map(fromHex);

/** False for a wrong size, a non-canonical encoding or a point of small order. */
export function isAcceptableX25519(key: Uint8Array): boolean {
  if (key.length !== 32 || ((key[31] ?? 0) & 0x80) !== 0) return false;
  const value = key.reduceRight((sum, byte) => (sum << 8n) | BigInt(byte), 0n);
  return value < FIELD_PRIME && !SMALL_ORDER_X25519.some((small) => small.every((b, i) => b === key[i]));
}
