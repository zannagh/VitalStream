import { FormatError, fromUtf8, toHex } from "./bytes.js";

/** Reads VS1 canon(…) fields in order; every error is a FormatError that never holds the input. */
export class CanonReader {
  #rest: Uint8Array;

  constructor(encoded: Uint8Array) {
    this.#rest = encoded;
  }

  get atEnd(): boolean {
    return this.#rest.length === 0;
  }

  field(expectedLength?: number): Uint8Array {
    const [high, low] = this.#rest;
    if (high === undefined || low === undefined) throw malformed();
    const length = (high << 8) | low;
    if (this.#rest.length - 2 < length || (expectedLength !== undefined && length !== expectedLength)) throw malformed();
    const field = this.#rest.slice(2, 2 + length);
    this.#rest = this.#rest.subarray(2 + length);
    return field;
  }

  /** A signed 64-bit big-endian number. */
  int64(): bigint {
    return new DataView(this.field(8).buffer).getBigInt64(0);
  }

  /** A UUID from its 16 bytes in network order, in lower-case canonical form. */
  uuid(): string {
    const hex = toHex(this.field(16));
    return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
  }

  /** A non-empty identifier of printable ASCII. */
  ascii(): string {
    const field = this.field();
    if (field.length === 0 || field.some((b) => b < 0x21 || b > 0x7e)) throw malformed();
    return fromUtf8(field);
  }

  /** A field that must hold exactly `text` in UTF-8. */
  expect(text: string): void {
    let field: string;
    try {
      field = fromUtf8(this.field());
    } catch {
      throw malformed();
    }
    if (field !== text) throw malformed();
  }

  end(): void {
    if (!this.atEnd) throw malformed();
  }
}

const malformed = () => new FormatError("The encoding is malformed.");
