// Byte helpers that behave the same in Node and in browsers. Errors never repeat the input.

const encoder = new TextEncoder();
const strictDecoder = new TextDecoder("utf-8", { fatal: true });

/** The input was not in the expected form. The message never holds the input. */
export class FormatError extends Error {
  override name = "FormatError";
}

export const utf8 = (text: string): Uint8Array => encoder.encode(text);

export const fromUtf8 = (bytes: Uint8Array): string => strictDecoder.decode(bytes);

export function concat(...parts: Uint8Array[]): Uint8Array {
  const out = new Uint8Array(parts.reduce((sum, part) => sum + part.length, 0));
  let offset = 0;
  for (const part of parts) {
    out.set(part, offset);
    offset += part.length;
  }
  return out;
}

const BASE64 = /^(?:[A-Za-z0-9+/]{4})*(?:[A-Za-z0-9+/]{2}==|[A-Za-z0-9+/]{3}=)?$/;
const BASE64URL = /^[A-Za-z0-9_-]*$/;

/** Strict base64 with padding, as the API sends bytes. */
export function fromBase64(text: string, what = "base64"): Uint8Array {
  if (typeof text !== "string" || !BASE64.test(text)) throw new FormatError(`Not ${what}.`);
  const binary = atob(text);
  return Uint8Array.from(binary, (c) => c.charCodeAt(0));
}

/** Base64url without padding, as secrets are written. */
export function fromBase64Url(text: string, what = "base64url"): Uint8Array {
  if (!BASE64URL.test(text) || text.length % 4 === 1) throw new FormatError(`Not ${what}.`);
  const padded = text.replaceAll("-", "+").replaceAll("_", "/") + "==".slice(0, (4 - (text.length % 4)) % 4);
  const bytes = fromBase64(padded, what);
  if (toBase64(bytes).replace(/=+$/, "").replaceAll("+", "-").replaceAll("/", "_") !== text) {
    throw new FormatError(`Not ${what}.`);
  }
  return bytes;
}

export function toBase64(bytes: Uint8Array): string {
  let binary = "";
  for (const byte of bytes) binary += String.fromCharCode(byte);
  return btoa(binary);
}

export function fromHex(text: string): Uint8Array {
  if (!/^(?:[0-9a-fA-F]{2})*$/.test(text)) throw new FormatError("Not hex.");
  return Uint8Array.from(text.match(/../g) ?? [], (pair) => parseInt(pair, 16));
}

export const toHex = (bytes: Uint8Array): string => Array.from(bytes, (b) => b.toString(16).padStart(2, "0")).join("");

const UUID = /^[0-9a-f]{8}-?[0-9a-f]{4}-?[0-9a-f]{4}-?[0-9a-f]{4}-?[0-9a-f]{12}$/i;

/** A UUID in its canonical lower-case form, or null when the value is not one. */
export function normalizeUuid(value: unknown): string | null {
  if (typeof value !== "string" || !UUID.test(value)) return null;
  const hex = value.replaceAll("-", "").toLowerCase();
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}

/** The 16 bytes of a UUID in network order. */
export function uuidBytes(value: string): Uint8Array {
  const uuid = normalizeUuid(value);
  if (uuid === null) throw new FormatError("Not a UUID.");
  return fromHex(uuid.replaceAll("-", ""));
}

/** Compares in time that depends only on the length. */
export function equalConstantTime(a: Uint8Array, b: Uint8Array): boolean {
  if (a.length !== b.length) return false;
  let diff = 0;
  for (let i = 0; i < a.length; i++) diff |= (a[i] ?? 0) ^ (b[i] ?? 0);
  return diff === 0;
}

/** Overwrites key material once it is no longer needed. */
export function wipe(...buffers: (Uint8Array | null | undefined)[]): void {
  for (const buffer of buffers) buffer?.fill(0);
}
