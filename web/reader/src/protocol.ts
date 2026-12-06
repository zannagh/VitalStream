// The messages between a page and the reader Worker. Opened group keys never leave the Worker; opened records do.
import type { OpenedRecord } from "../../../clients/typescript/src/records/types.js";
import type { SeriesAnswer, SeriesQuery } from "./series.js";

export type ToWorker =
  | { id: number; op: "open"; userId: string; grant: Uint8Array; manifest: Uint8Array }
  | { id: number; op: "page"; page: unknown }
  | { id: number; op: "seriesPage"; first: boolean; page: unknown }
  | { id: number; op: "seriesEnd"; query: SeriesQuery }
  | { op: "lock" };

export type FromWorker =
  | { id: number; ok: true; records: OpenedRecord[]; series?: SeriesAnswer }
  | { id: number; ok: false; error: string }
  | { op: "locked" };

/** How long the Worker keeps group keys without a read: 15 minutes. */
export const IDLE_MS = 15 * 60 * 1000;
