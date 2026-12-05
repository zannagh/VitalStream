// Reads the shared test vectors under test/vectors of the repository.
import fs from "node:fs";
import { fileURLToPath } from "node:url";

const root = new URL("../../../../test/vectors/", import.meta.url);

// eslint-disable-next-line @typescript-eslint/no-explicit-any
export type Json = any;

export const load = (path: string): Json => JSON.parse(fs.readFileSync(fileURLToPath(new URL(path, root)), "utf8"));

export const hex = (text: string): Uint8Array => Uint8Array.from(Buffer.from(text, "hex"));

export const utf8 = (bytes: Uint8Array | null): string => Buffer.from(bytes ?? []).toString("utf8");

export interface Page {
  keys: Json;
  records: Json[];
  nextCursor: string | null;
}

export const apiVector = load("vs1/api-pages.json");

export const pages = (): Page[] => apiVector.pages.map((text: string) => JSON.parse(text));
