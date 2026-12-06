import { FormatError, fromBase64Url, uuidBytes, wipe } from "../crypto/bytes.js";
import { canon } from "../crypto/canon.js";
import { hkdf32 } from "../crypto/hpke.js";

const INSPECT = Symbol.for("nodejs.util.inspect.custom");
const SHAPE = /^vsw_([0-9a-f]{32})_([A-Za-z0-9_-]{43})$/;

/** A webhook's signing secret (vsw_<id>_<secret>). Printing, logging or JSON.stringify show only the id. */
export class WebhookSecret {
  /** The webhook credential's id, the first part of the secret. It is not secret. */
  readonly id: string;
  readonly #signingKey: Uint8Array;
  readonly #text: string;

  private constructor(id: string, secret: Uint8Array, value: string) {
    this.id = id;
    this.#text = value;
    this.#signingKey = hkdf32(secret, canon("VS1", "webhook-sign", uuidBytes(id)));
    wipe(secret);
  }

  /** Reads a signing secret. The message of a failure never holds the text. */
  static parse(value: string): WebhookSecret {
    const trimmed = String(value).trim();
    const match = SHAPE.exec(trimmed);
    let secret: Uint8Array | null;
    try {
      secret = match?.[2] ? fromBase64Url(match[2]) : null;
    } catch {
      secret = null;
    }
    if (!match?.[1] || secret?.length !== 32) throw new FormatError("Not a webhook signing secret (vsw_<32 hex>_<43 characters>).");
    const hex = match[1];
    const id = `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
    return new WebhookSecret(id, secret, trimmed);
  }

  /** The secret's text, to move into the receiver's secret store. Never print or log it. */
  reveal(): string {
    return this.#text;
  }

  /** @internal */
  signingKey(): Uint8Array {
    return this.#signingKey;
  }

  toString(): string {
    return `WebhookSecret(${this.id})`;
  }

  toJSON(): { id: string } {
    return { id: this.id };
  }

  [INSPECT](): string {
    return this.toString();
  }
}
