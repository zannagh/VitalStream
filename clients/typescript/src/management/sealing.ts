import { FormatError, fromBase64, toBase64, uuidBytes, wipe } from "../crypto/bytes.js";
import { canon } from "../crypto/canon.js";
import { hpkeOpen, hpkeSeal } from "../crypto/hpke.js";
import type { ReceiverKey } from "../records/receiverKey.js";
import type { AgentWrap, ManagementKeys } from "../api/types.js";

export const wrapInfo = (keys: ManagementKeys, wrapId: string, owner: string, wrap: AgentWrap): Uint8Array =>
  canon("VS1", "receiver-wrap", uuidBytes(keys.userId), uuidBytes(wrapId), uuidBytes(owner), keys.keyEpoch, wrap.group ?? "", wrap.groupEpoch);

/**
 * Opens the agent's group keys and locks those of `groups` to the receiver with new ids, as manage.py does. When the
 * account's phone holds the keys (`awaitsPhone`) there is nothing to lock: the webhook is made without wraps and waits
 * for the phone's approval.
 */
export function sealFor(keys: ManagementKeys, agent: ReceiverKey, receiverPublicKey: string, groups: string[]): { credentialId: string; wraps: AgentWrap[] } {
  const receiver = fromBase64(String(receiverPublicKey).trim(), "a public key in base64");
  if (receiver.length !== 32) throw new FormatError("The receiver's public key is not 32 bytes.");
  if (keys.awaitsPhone) return { credentialId: crypto.randomUUID(), wraps: [] };
  const missing = groups.filter((group) => !keys.groups.some((wrap) => wrap.group === group));
  if (missing.length > 0) throw new RangeError(`The management key holds no keys for: ${missing.join(", ")}`);
  const credentialId = crypto.randomUUID();
  const wraps = keys.groups.filter((wrap) => wrap.group !== null && groups.includes(wrap.group)).map((wrap) => {
    if (!wrap.enc || !wrap.ciphertext) throw new FormatError("A group key of the management key is malformed.");
    const groupKey = hpkeOpen(agent.privateKeyBytes(), fromBase64(wrap.enc), wrapInfo(keys, wrap.wrapId, keys.credentialId, wrap), fromBase64(wrap.ciphertext));
    try {
      const wrapId = crypto.randomUUID();
      const { enc, ciphertext } = hpkeSeal(receiver, wrapInfo(keys, wrapId, credentialId, wrap), groupKey);
      return { wrapId, group: wrap.group, groupEpoch: wrap.groupEpoch, enc: toBase64(enc), ciphertext: toBase64(ciphertext) };
    } finally {
      wipe(groupKey);
    }
  });
  return { credentialId, wraps };
}
