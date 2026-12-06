import { FormatError } from "../crypto/bytes.js";

const SHAPE = /^(vs|vsm)_([0-9a-f]{32})_[A-Za-z0-9_-]{43}$/;
export const INSPECT = Symbol.for("nodejs.util.inspect.custom");

/** Reads <prefix>_<32 hex>_<43 characters> without ever putting the text in an error. */
export function parseBearer(value: string, prefix: "vs" | "vsm", kind: string): { id: string; token: string } {
  const token = String(value).trim();
  const match = SHAPE.exec(token);
  if (!match?.[2] || match[1] !== prefix) throw new FormatError(`Not ${kind} (${prefix}_<32 hex>_<43 characters>).`);
  const hex = match[2];
  return { id: `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`, token };
}
