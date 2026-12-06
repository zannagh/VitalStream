// The shapes of sealed records, generated from docs/openapi/v1.json. Every value is still checked when it is used:
// input that does not fit refuses the record, never the page.
import type { components } from "../generated/openapi.js";

type Schemas = components["schemas"];

export type SealedGroupKey = Schemas["SealedGroupKey"];
export type SealedRecordKey = Schemas["SealedRecordKey"];
export type SealedKeys = Schemas["SealedKeys"];
/** One stored or deleted record. A deleted one carries only its identity. */
export type SealedRecord = Schemas["SealedRecord"];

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
