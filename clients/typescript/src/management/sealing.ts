import { FormatError, fromBase64 } from "../crypto/bytes.js";
import type { AgentWrap, ManagementKeys } from "../api/types.js";

/**
 * The key part of a new webhook's body. The account's phone holds the group keys (`awaitsPhone`): the webhook is made
 * without wraps and waits for the phone's approval. Any other answer is refused before anything is made.
 */
export function sealFor(keys: ManagementKeys, receiverPublicKey: string): { credentialId: string; wraps: AgentWrap[] } {
  const receiver = fromBase64(String(receiverPublicKey).trim(), "a public key in base64");
  if (receiver.length !== 32) throw new FormatError("The receiver's public key is not 32 bytes.");
  if (!keys.awaitsPhone) throw new Error("The server does not say that the account's phone holds the keys; this client makes webhooks only for such accounts.");
  return { credentialId: crypto.randomUUID(), wraps: [] };
}
