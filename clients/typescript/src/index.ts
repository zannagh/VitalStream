export { FormatError } from "./crypto/bytes.js";
export { WrongPrivateKeyError } from "./crypto/keyRing.js";
export { SealedRecordOpener } from "./records/opener.js";
export { ReceiverKey } from "./records/receiverKey.js";
export type { OpenedRecord, RecordStatus, SealedGroupKey, SealedKeys, SealedRecord, SealedRecordKey } from "./records/types.js";
export {
  MAX_AGE_SECONDS,
  REMEMBER_MS,
  WEBHOOK_HEADERS,
  WebhookReceiver,
  WebhookRejectedError,
  type HeaderSource,
  type ReceivedWebhook,
  type WebhookMessage,
  type WebhookReceiverOptions,
  type WebhookRejection,
} from "./webhooks/receiver.js";
export { WebhookSecret } from "./webhooks/secret.js";
export { MemorySeenDeliveries, type SeenDeliveries } from "./webhooks/seen.js";

/** The payload of an opened record as parsed JSON; null when there is none. */
export function parsePayload(record: { payload: Uint8Array | null }): unknown {
  return record.payload === null ? null : JSON.parse(new TextDecoder("utf-8", { fatal: true }).decode(record.payload));
}
