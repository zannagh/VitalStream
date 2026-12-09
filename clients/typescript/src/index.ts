import { FormatError } from "./crypto/bytes.js";

export { FormatError } from "./crypto/bytes.js";
export { WrongPrivateKeyError } from "./crypto/keyRing.js";
export { SealedRecordOpener } from "./records/opener.js";
export { ReceiverKey } from "./records/receiverKey.js";
export { ClientSigningKey } from "./writes/signingKey.js";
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

/** The payload of an opened record as parsed JSON; null when there is none. Throws FormatError, never with the text. */
export function parsePayload(record: { payload: Uint8Array | null }): unknown {
  if (record.payload === null) return null;
  try {
    return JSON.parse(new TextDecoder("utf-8", { fatal: true }).decode(record.payload));
  } catch {
    throw new FormatError("The payload is not JSON in UTF-8.");
  }
}

export { ApiCredential } from "./api/apiCredential.js";
export { VitalStreamApiError } from "./api/apiError.js";
export { ChangeCursorExpiredError } from "./api/changeCursorExpiredError.js";
export { MAX_PAGE_SIZE, VitalStreamClient, type VitalStreamClientOptions } from "./api/client.js";
export { RETRY_LIMIT, type ClientOptions } from "./api/options.js";
export type * from "./api/types.js";
export { WebhookManagementClient, type CreatedWebhook, type WebhookSpec } from "./management/client.js";
export { ManagementKey } from "./management/managementKey.js";
