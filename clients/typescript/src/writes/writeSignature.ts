import { canon } from "../crypto/canon.js";
import { uuidBytes } from "../crypto/bytes.js";

/** The fields of a new sample a write client signs. */
export interface SignedFields {
  idempotencyKey: string;
  type: string;
  startUs: number;
  endUs: number;
  value: number;
  unit?: string | null | undefined;
  cycleStart?: boolean | null | undefined;
}

/**
 * canon("VS1", "client-write", 1, user, credential, idempotency key, "create", type, start, end, value bits, unit, cycle
 * start, signed at) (docs/phone-keys.md, vector vs1/client-write.json). Throws for a value that is not finite: it is never
 * signed.
 */
export function createMessage(userId: string, credentialId: string, fields: SignedFields, signedAtMs: number): Uint8Array {
  if (!Number.isFinite(fields.value)) throw new RangeError("Only a finite value can be written.");
  const view = new DataView(new ArrayBuffer(8));
  // Negative zero signs as zero.
  view.setFloat64(0, fields.value + 0);
  const cycle = fields.cycleStart === true ? "true" : fields.cycleStart === false ? "false" : "";
  return canon(
    "VS1", "client-write", 1, uuidBytes(userId), uuidBytes(credentialId), fields.idempotencyKey, "create", fields.type,
    fields.startUs, fields.endUs, view.getBigInt64(0), fields.unit ?? "", cycle, signedAtMs);
}

/** canon("VS1", "client-write", 1, user, credential, idempotency key, "delete", sample, signed at). */
export function deleteMessage(userId: string, credentialId: string, idempotencyKey: string, sampleUuid: string, signedAtMs: number): Uint8Array {
  return canon("VS1", "client-write", 1, uuidBytes(userId), uuidBytes(credentialId), idempotencyKey, "delete", uuidBytes(sampleUuid), signedAtMs);
}

/** The idempotency key the server gives a deletion sent without one. */
export function deleteKey(sampleUuid: string): string {
  return "delete:" + sampleUuid.replaceAll("-", "").toLowerCase();
}
