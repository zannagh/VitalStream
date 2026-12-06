import { INSPECT, parseBearer } from "./bearer.js";

/** An API credential (vs_<id>_<secret>). Printing, logging or JSON.stringify show only the id. */
export class ApiCredential {
  /** The credential's id, the first part. It is not secret. */
  readonly id: string;
  readonly #token: string;

  private constructor(id: string, token: string) {
    this.id = id;
    this.#token = token;
  }

  /** Reads a credential. The message of a failure never holds the text. */
  static parse(value: string): ApiCredential {
    const { id, token } = parseBearer(value, "vs", "an API credential");
    return new ApiCredential(id, token);
  }

  /** @internal */
  token(): string {
    return this.#token;
  }

  toString(): string {
    return `ApiCredential(${this.id})`;
  }

  toJSON(): { id: string } {
    return { id: this.id };
  }

  [INSPECT](): string {
    return this.toString();
  }
}
