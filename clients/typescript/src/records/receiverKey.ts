import { FormatError, fromBase64, toBase64 } from "../crypto/bytes.js";
import { newPrivateKey, publicKeyOf } from "../crypto/hpke.js";
import { receiverWords } from "../crypto/receiverWords.js";

const INSPECT = Symbol.for("nodejs.util.inspect.custom");

/**
 * Your X25519 key pair: the private key opens records, the public key is what you paste into VitalStream.
 * Printing, logging or JSON.stringify show only the public key.
 */
export class ReceiverKey {
  readonly #privateKey: Uint8Array;
  /** The public key in base64, as VitalStream asks for it. */
  readonly publicKey: string;

  private constructor(privateKey: Uint8Array) {
    this.#privateKey = privateKey;
    this.publicKey = toBase64(publicKeyOf(privateKey));
  }

  /** Makes a new key pair. Save `exportPrivateKey()` where only you can read it. */
  static generate(): ReceiverKey {
    return new ReceiverKey(newPrivateKey());
  }

  /** Reads a private key in base64, as the key files of the examples hold it. */
  static parse(privateKeyBase64: string): ReceiverKey {
    const bytes = fromBase64(String(privateKeyBase64).trim(), "a private key in base64");
    if (bytes.length !== 32) throw new FormatError("A private key has 32 bytes.");
    return new ReceiverKey(bytes);
  }

  /**
   * The public key's eight words. After the account's keys move to the owner's phone, the phone shows the words of the key
   * it is asked to approve; approve only when they are these.
   */
  words(): string[] {
    return receiverWords(fromBase64(this.publicKey));
  }

  /** The private key in base64. Never send it anywhere. */
  exportPrivateKey(): string {
    return toBase64(this.#privateKey);
  }

  /** @internal */
  privateKeyBytes(): Uint8Array {
    return this.#privateKey;
  }

  toString(): string {
    return `ReceiverKey(public ${this.publicKey})`;
  }

  toJSON(): { publicKey: string } {
    return { publicKey: this.publicKey };
  }

  [INSPECT](): string {
    return this.toString();
  }
}
