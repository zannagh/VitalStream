// The messages between a page and the reader Worker. Opened group keys never leave the Worker; opened records do.
import type { OpenedRecord } from "../../../clients/typescript/src/records/types.js";

export type ToWorker =
  | { id: number; op: "open"; userId: string; grant: Uint8Array; manifest: Uint8Array }
  | { id: number; op: "page"; page: unknown }
  | { op: "lock" };

export type FromWorker =
  | { id: number; ok: true; records: OpenedRecord[] }
  | { id: number; ok: false; error: string }
  | { op: "locked" };

/** How long the Worker keeps group keys without a read: 15 minutes. */
export const IDLE_MS = 15 * 60 * 1000;
