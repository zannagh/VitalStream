import { fromBase64, normalizeUuid } from "../crypto/bytes.js";

// Readers for untrusted JSON: each returns null instead of throwing.

export const text = (value: unknown): string | null => (typeof value === "string" ? value : null);

export const whole = (value: unknown): number | null => (typeof value === "number" && Number.isSafeInteger(value) ? value : null);

export const uuid = (value: unknown): string | null => normalizeUuid(value);

export function bytes(value: unknown): Uint8Array | null {
  try {
    return typeof value === "string" ? fromBase64(value) : null;
  } catch {
    return null;
  }
}

export const list = (value: unknown): unknown[] => (Array.isArray(value) ? value : []);

export const object = (value: unknown): Record<string, unknown> | null =>
  typeof value === "object" && value !== null && !Array.isArray(value) ? (value as Record<string, unknown>) : null;
