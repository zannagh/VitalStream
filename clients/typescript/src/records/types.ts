// The shapes of sealed records as the API and webhooks send them (docs/openapi/v1.json). Bytes are base64 text.
// Every value is checked when it is used: input that does not fit refuses the record, never the page.

export interface SealedGroupKey {
  wrapId: string;
  group: string;
  groupEpoch: number;
  enc: string;
  ciphertext: string;
}

export interface SealedRecordKey {
  id: string;
  group: string;
  groupEpoch: number;
  enc: string;
  wrapped: string;
  commitTag: string;
}

export interface SealedKeys {
  userId: string;
  credentialId: string;
  keyEpoch: number;
  groups: SealedGroupKey[];
  dataKeys: SealedRecordKey[];
}

/** One stored or deleted record. A deleted one carries only its identity. */
export interface SealedRecord {
  change: "stored" | "deleted" | (string & {});
  seq: number;
  uuid: string;
  type: string;
  group: string;
  startUs?: number;
  endUs?: number;
  sourceId?: string;
  payloadVersion?: number;
  dataKeyId?: string;
  nonce?: string;
  ciphertext?: string;
}

/**
 * opened: the payload verified. deleted: remove the sample by its uuid. unavailable: stored without ciphertext (too
 * large for the API, or its keys are damaged). refused: did not verify, malformed, or keys of another credential or
 * account; treat it as not genuine.
 */
export type RecordStatus = "opened" | "deleted" | "unavailable" | "refused";

export interface OpenedRecord {
  /** The record as it arrived; null when the list held something that is not a record. */
  record: SealedRecord | null;
  status: RecordStatus;
  /** The payload's JSON as UTF-8 bytes; only when opened. */
  payload: Uint8Array | null;
}
