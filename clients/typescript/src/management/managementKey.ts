import { INSPECT, parseBearer } from "../api/bearer.js";

/** A webhook management key (vsm_<id>_<secret>). Printing, logging or JSON.stringify show only the id. */
export class ManagementKey {
  /** The key's id, the first part. It is not secret. */
  readonly id: string;
  readonly #token: string;

  private constructor(id: string, token: string) {
    this.id = id;
    this.#token = token;
  }

  /** Reads a management key. The message of a failure never holds the text. */
  static parse(value: string): ManagementKey {
    const { id, token } = parseBearer(value, "vsm", "a management key");
    return new ManagementKey(id, token);
  }

  /** @internal */
  token(): string {
    return this.#token;
  }

  toString(): string {
    return `ManagementKey(${this.id})`;
  }

  toJSON(): { id: string } {
    return { id: this.id };
  }

  [INSPECT](): string {
    return this.toString();
  }
}
