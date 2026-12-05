import { hmac } from "@noble/hashes/hmac.js";
import { sha256 } from "@noble/hashes/sha2.js";
import { concat, equalConstantTime, fromUtf8, normalizeUuid, toHex, utf8 } from "../crypto/bytes.js";
import { SealedRecordOpener } from "../records/opener.js";
import { object } from "../records/read.js";
import type { ReceiverKey } from "../records/receiverKey.js";
import type { OpenedRecord, SealedKeys, SealedRecord } from "../records/types.js";
import type { WebhookSecret } from "./secret.js";
import { MemorySeenDeliveries, type SeenDeliveries } from "./seen.js";

export const MAX_AGE_SECONDS = 300;
export const REMEMBER_MS = 10 * 60 * 1000;

export const WEBHOOK_HEADERS = {
  event: "x-vitalstream-event",
  delivery: "x-vitalstream-delivery",
  timestamp: "x-vitalstream-timestamp",
  signature: "x-vitalstream-signature",
} as const;

export type WebhookRejection = "malformed" | "wrong-signature" | "stale";

/** A request that must not be trusted. Answer it with 401 or 400 and do no work. */
export class WebhookRejectedError extends Error {
  override name = "WebhookRejectedError";
  constructor(readonly reason: WebhookRejection, message: string) {
    super(message);
  }
}

/** The body of a webhook request. Fields not listed here are ignored. */
export interface WebhookMessage {
  version: number;
  event: "records" | "ping" | "resync" | (string & {});
  webhookId: string;
  deliveryId: string;
  keys?: SealedKeys;
  records?: SealedRecord[];
}

export interface ReceivedWebhook {
  message: WebhookMessage;
  /** The opened records, in order; empty for a ping, a resync and a repeat. */
  records: OpenedRecord[];
  /** The message was already finished: answer 200 and do not do the work again. */
  isRepeat: boolean;
}

/** Headers as Node, fetch or your framework give them, or a lookup function. Names are matched in any case. */
export type HeaderSource =
  | { get(name: string): string | null }
  | Record<string, string | string[] | undefined>
  | ((name: string) => string | null | undefined);

export interface WebhookReceiverOptions {
  /** Where finished message ids are kept; in memory of this instance when left out. */
  seen?: SeenDeliveries;
  /** The account the records must belong to; the first message whose group key opens is kept when left out. */
  userId?: string;
  /** The clock in milliseconds; Date.now when left out. */
  now?: () => number;
}

/** Checks a webhook request's signature and opens its records. The secret proves who sent it; the key opens it. */
export class WebhookReceiver {
  readonly #secret: WebhookSecret;
  readonly #opener: SealedRecordOpener;
  readonly #seen: SeenDeliveries;
  readonly #now: () => number;

  constructor(secret: WebhookSecret, key: ReceiverKey, options: WebhookReceiverOptions = {}) {
    this.#secret = secret;
    this.#now = options.now ?? Date.now;
    this.#opener = new SealedRecordOpener(key, secret.id, options.userId);
    this.#seen = options.seen ?? new MemorySeenDeliveries(this.#now);
  }

  /** Throws WebhookRejectedError unless the signature over the exact body bytes and the age are right. */
  verify(deliveryId: string | null | undefined, timestamp: string | null | undefined, signature: string | null | undefined, body: Uint8Array): void {
    if (!deliveryId || !timestamp || !signature || !/^\d{1,12}$/.test(timestamp) || !(body instanceof Uint8Array)) {
      throw new WebhookRejectedError("malformed", "A signature header is missing or malformed.");
    }
    const mac = hmac(sha256, this.#secret.signingKey(), concat(utf8(`${deliveryId}.${timestamp}.`), body));
    if (!equalConstantTime(utf8(`v1=${toHex(mac)}`), utf8(signature))) {
      throw new WebhookRejectedError("wrong-signature", "The signature does not match.");
    }
    if (Math.abs(this.#now() / 1000 - Number(timestamp)) > MAX_AGE_SECONDS) {
      throw new WebhookRejectedError("stale", "The timestamp is more than five minutes off.");
    }
  }

  /** Verifies the request, then reads and opens it. Call complete() once the work is done. */
  receive(headers: HeaderSource, body: Uint8Array): ReceivedWebhook {
    const header = lookup(headers);
    const deliveryId = header(WEBHOOK_HEADERS.delivery);
    this.verify(deliveryId, header(WEBHOOK_HEADERS.timestamp), header(WEBHOOK_HEADERS.signature), body);
    const message = parse(body);
    if (normalizeUuid(deliveryId) === null || normalizeUuid(deliveryId) !== normalizeUuid(message.deliveryId)) {
      throw new WebhookRejectedError("malformed", "The body names another message than the header.");
    }
    const id = normalizeUuid(message.deliveryId) ?? "";
    if (this.#seen.has(id)) return { message, records: [], isRepeat: true };
    return { message, records: this.#opener.open(message.keys, message.records), isRepeat: false };
  }

  /** Remembers a finished message for ten minutes. Call it after the work, not before. */
  complete(received: ReceivedWebhook): void {
    this.#seen.add(normalizeUuid(received.message.deliveryId) ?? "", this.#now() + REMEMBER_MS);
  }
}

function parse(body: Uint8Array): WebhookMessage {
  try {
    const message = object(JSON.parse(fromUtf8(body)));
    if (message !== null && typeof message.event === "string") return message as unknown as WebhookMessage;
  } catch {
    // Reported below.
  }
  throw new WebhookRejectedError("malformed", "The body is not a webhook message.");
}

function lookup(headers: HeaderSource): (name: string) => string | null {
  if (typeof headers === "function") return (name) => headers(name) ?? null;
  if (typeof (headers as { get?: unknown }).get === "function") return (name) => (headers as { get(name: string): string | null }).get(name);
  const record = headers as Record<string, string | string[] | undefined>;
  return (name) => {
    const key = Object.keys(record).find((k) => k.toLowerCase() === name);
    const value = key === undefined ? undefined : record[key];
    return (Array.isArray(value) ? value[0] : value) ?? null;
  };
}
