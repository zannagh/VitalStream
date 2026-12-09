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

/** A new webhook or a new secret. The secret is shown once: move secret.reveal() into the receiver's secret store. */
export interface CreatedWebhook {
  id: string;
  secret: WebhookSecret;
  expiresAt: string | null;
  /** True when the account's phone holds the keys: the webhook sends nothing until the owner approves it there. */
  awaitsPhone: boolean;
}

/**
 * Sets up webhooks with a management key. Creating one and making a new secret lock the group keys to the receiver
 * here, with the agent's private key; VitalStream can open neither.
 */
export class WebhookManagementClient {
  readonly #transport: Transport;
  readonly #agentKey: ReceiverKey;

  constructor(baseAddress: string | URL, key: ManagementKey, agentKey: ReceiverKey, options: ClientOptions = {}) {
    this.#transport = new Transport(baseAddress, key.token(), resolveOptions(options));
    this.#agentKey = agentKey;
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

  /** Creates a webhook; a group the key does not hold is refused before anything is sent. */
  async create(spec: WebhookSpec, signal?: AbortSignal): Promise<CreatedWebhook> {
    const sealed = sealFor(await this.keys(signal), this.#agentKey, spec.receiverPublicKey, spec.groups);
    const body = {
      name: spec.name, url: spec.url, publicKey: spec.receiverPublicKey, groups: spec.groups,
      expiresInDays: spec.expiresInDays ?? null, ...sealed,
      ...(spec.locationEvents ? { locationEvents: spec.locationEvents } : {}),
      ...(spec.collectMinutes !== undefined ? { collectMinutes: spec.collectMinutes } : {}),
    };
    return created(await this.#transport.json<CreatedWebhookBody>("POST", "webhooks", body, signal));
  }

  /** A new signing secret; the receiver's public key and the groups may change too. */
  async rotate(webhookId: string, receiverPublicKey: string, groups: string[], signal?: AbortSignal): Promise<CreatedWebhook> {
    const sealed = sealFor(await this.keys(signal), this.#agentKey, receiverPublicKey, groups);
    const body = { publicKey: receiverPublicKey, groups, ...sealed };
    return created(await this.#transport.json<CreatedWebhookBody>("POST", `${path(webhookId)}/rotate`, body, signal));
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
