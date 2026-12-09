import { ed25519 } from "@noble/curves/ed25519.js";
import { FormatError, fromBase64, toBase64 } from "../crypto/bytes.js";
import { fingerprintWords } from "../crypto/receiverWords.js";

const INSPECT = Symbol.for("nodejs.util.inspect.custom");

/**
 * A write client's Ed25519 signing key, for an account whose keys are on the owner's phone (docs/phone-keys.md). Give
 * `publicKey` as the signing key when you make the write client on the web; the phone shows its eight words (`words()`)
 * before the owner approves it, and then checks every write against it. Keep `exportSeed()` where only you can read it.
 * Printing, logging or JSON.stringify show only the public key.
 */
export class ClientSigningKey {
  readonly #seed: Uint8Array;
  /** The public key in base64, as the web form takes it. */
  readonly publicKey: string;

  private constructor(seed: Uint8Array) {
    this.#seed = seed;
    this.publicKey = toBase64(ed25519.getPublicKey(seed));
  }

  /** Makes a new signing key. */
  static generate(): ClientSigningKey {
    return new ClientSigningKey(ed25519.utils.randomSecretKey());
  }

  /** Reads a seed in base64, as `exportSeed()` gave it. */
  static parse(seedBase64: string): ClientSigningKey {
    const bytes = fromBase64(String(seedBase64).trim(), "a seed in base64");
    if (bytes.length !== 32) throw new FormatError("A seed has 32 bytes.");
    return new ClientSigningKey(bytes);
  }

  /** The public key's eight words under the role `api-signer`; approve on the phone only when they are these. */
  words(): string[] {
    return fingerprintWords("api-signer", fromBase64(this.publicKey));
  }

  /** The 32-byte seed in base64. Never send it anywhere. */
  exportSeed(): string {
    return toBase64(this.#seed);
  }

  /** @internal */
  sign(message: Uint8Array): Uint8Array {
    return ed25519.sign(message, this.#seed);
  }

  toJSON(): { publicKey: string } {
    return { publicKey: this.publicKey };
  }

  toString(): string {
    return `ClientSigningKey(${this.publicKey})`;
  }

  [INSPECT](): string {
    return this.toString();
  }
}
