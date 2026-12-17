import { id } from "../api/client.js";
import { resolveOptions, type ClientOptions } from "../api/options.js";
import { Transport } from "../api/transport.js";
import type { CreatedWebhookBody, ManagementKeys, WebhookDelivery, WebhookView } from "../api/types.js";
import type { ReceiverKey } from "../records/receiverKey.js";
import { WebhookSecret } from "../webhooks/secret.js";
import type { ManagementKey } from "./managementKey.js";
import { sealFor } from "./sealing.js";

export interface WebhookSpec {
  name: string;
  /** An https address. */
  url: string;
  /** The receiver's public key in base64 (ReceiverKey.publicKey). */
  receiverPublicKey: string;
  /** Only the groups the receiver needs. */
  groups: string[];
  expiresInDays?: number;
  /** visit, move, track, workout; the server's default when left out. */
  locationEvents?: string[];
  /** 0 to 30, only with track. */
  collectMinutes?: number;
}

/** A new webhook. The secret is shown once: move secret.reveal() into the receiver's secret store. */
export interface CreatedWebhook {
  id: string;
  secret: WebhookSecret;
  expiresAt: string | null;
  /** True when the account's phone holds the keys: the webhook sends nothing until the owner approves it there. */
  awaitsPhone: boolean;
}

/**
 * Sets up webhooks with a management key. The account's phone holds the group keys: a webhook is made without any, and
 * sends nothing until the owner approves it on the phone. `agentKey`, the private key the management key was made with,
 * is no longer used.
 */
export class WebhookManagementClient {
  readonly #transport: Transport;

  constructor(baseAddress: string | URL, key: ManagementKey, _agentKey: ReceiverKey, options: ClientOptions = {}) {
    this.#transport = new Transport(baseAddress, key.token(), resolveOptions(options));
  }

  keys(signal?: AbortSignal): Promise<ManagementKeys> {
    return this.#transport.json("GET", "webhooks/keys", undefined, signal);
  }

  list(signal?: AbortSignal): Promise<WebhookView[]> {
    return this.#transport.json("GET", "webhooks", undefined, signal);
  }

  get(webhookId: string, signal?: AbortSignal): Promise<WebhookView> {
    return this.#transport.json("GET", path(webhookId), undefined, signal);
  }

  /** Creates a webhook, which waits for the phone's approval; refused before anything is made unless the server says `awaitsPhone`. */
  async create(spec: WebhookSpec, signal?: AbortSignal): Promise<CreatedWebhook> {
    const sealed = sealFor(await this.keys(signal), spec.receiverPublicKey);
    const body = {
      name: spec.name, url: spec.url, publicKey: spec.receiverPublicKey, groups: spec.groups,
      expiresInDays: spec.expiresInDays ?? null, ...sealed,
      ...(spec.locationEvents ? { locationEvents: spec.locationEvents } : {}),
      ...(spec.collectMinutes !== undefined ? { collectMinutes: spec.collectMinutes } : {}),
    };
    return created(await this.#transport.json<CreatedWebhookBody>("POST", "webhooks", body, signal));
  }

  pause(webhookId: string, signal?: AbortSignal): Promise<void> {
    return this.#transport.empty("POST", `${path(webhookId)}/pause`, signal);
  }

  /** 409 when its owner paused it: only they can resume it. */
  resume(webhookId: string, signal?: AbortSignal): Promise<void> {
    return this.#transport.empty("POST", `${path(webhookId)}/resume`, signal);
  }

  ping(webhookId: string, signal?: AbortSignal): Promise<void> {
    return this.#transport.empty("POST", `${path(webhookId)}/ping`, signal);
  }

  delete(webhookId: string, signal?: AbortSignal): Promise<void> {
    return this.#transport.empty("DELETE", path(webhookId), signal);
  }

  /** The delivery log of the last 7 days. */
  deliveries(webhookId: string, signal?: AbortSignal): Promise<WebhookDelivery[]> {
    return this.#transport.json("GET", `${path(webhookId)}/deliveries`, undefined, signal);
  }

  redeliver(webhookId: string, deliveryId: string, signal?: AbortSignal): Promise<void> {
    return this.#transport.empty("POST", `${path(webhookId)}/deliveries/${id(deliveryId)}/redeliver`, signal);
  }
}

const path = (webhookId: string): string => `webhooks/${id(webhookId)}`;

const created = (body: CreatedWebhookBody): CreatedWebhook => ({
  id: body.id, secret: WebhookSecret.parse(body.secret), expiresAt: body.expiresAt ?? null, awaitsPhone: body.awaitsPhone ?? false,
});
