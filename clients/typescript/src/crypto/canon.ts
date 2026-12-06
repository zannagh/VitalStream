import { concat, FormatError, utf8 } from "./bytes.js";

/** A canon field: text as UTF-8, bytes as they are (ids already as 16 bytes), whole numbers as int64. */
export type CanonField = string | Uint8Array | number | bigint;

/** VS1 canon(…): each field with a 2-byte big-endian length before it. */
export function canon(...fields: CanonField[]): Uint8Array {
  return concat(
    ...fields.flatMap((field) => {
      const bytes = encode(field);
      if (bytes.length > 0xffff) throw new FormatError("A canon field is longer than 65535 bytes.");
      return [new Uint8Array([bytes.length >> 8, bytes.length & 0xff]), bytes];
    }),
  );
}

function encode(field: CanonField): Uint8Array {
  if (typeof field === "string") return utf8(field);
  if (field instanceof Uint8Array) return field;
  if (typeof field === "number" && !Number.isSafeInteger(field)) throw new FormatError("A canon number must be a whole number.");
  const bytes = new Uint8Array(8);
  new DataView(bytes.buffer).setBigInt64(0, BigInt(field));
  return bytes;
}
