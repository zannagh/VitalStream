// The API's answers and requests, generated from docs/openapi/v1.json.
import type { components } from "../generated/openapi.js";
import type { OpenedRecord } from "../records/types.js";

type Schemas = components["schemas"];

export type WhoAmI = Schemas["WhoAmIView"];
export type TypeSpan = Schemas["ApiTypeSpan"];
export type GroupStatus = Schemas["ApiGroupStatus"];
export type WriteRequest = Schemas["ApiWriteRequest"];
/** A write or delete waiting for, or done by, the owner's phone. */
export type SampleWrite = Schemas["ApiWrite"];
export type ManagementKeys = Schemas["ApiManagementKeys"];
export type AgentWrap = Schemas["AgentWrap"];
export type WebhookView = Schemas["WebhookView"];
export type WebhookDelivery = Schemas["WebhookDeliveryView"];
export type WebhookCreateBody = Schemas["ApiWebhookCreate"];
export type WebhookReissueBody = Schemas["ApiWebhookReissue"];
export type CreatedWebhookBody = Schemas["CreatedWebhookView"];
export type SamplePageBody = Schemas["ApiSamplePage"];
export type ChangePageBody = Schemas["ApiChangePage"];

/** A page of opened samples. Send nextCursor back with the same query for the next one. */
export interface RecordPage {
  records: OpenedRecord[];
  nextCursor: string | null;
}

/** A page of the change feed. Keep nextCursor to ask later what changed since. */
export interface ChangePage {
  records: OpenedRecord[];
  nextCursor: string;
  hasMore: boolean;
}

export interface SampleQuery {
  type: string;
  fromUs?: number;
  toUs?: number;
  limit?: number;
  cursor?: string;
}
