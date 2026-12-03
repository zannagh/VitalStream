// Fetches sealed records from the VitalStream API and opens them here. Needs receiver.mjs next to it.
import { openRecords } from "./receiver.mjs";

export async function get(base, token, path, query = {}) {
  const url = new URL(`${base}/api/v1/${path}`);
  for (const [name, value] of Object.entries(query)) {
    if (value != null) url.searchParams.set(name, value);
  }
  const response = await fetch(url, { headers: { Authorization: `Bearer ${token}` }, signal: AbortSignal.timeout(30_000) });
  if (!response.ok) throw new Error(`HTTP ${response.status}`);
  return response.json();
}

// Yields { record, payload } for all samples of one type; the payload is null when there is nothing to open.
export async function* samples(base, token, privateKey, type, fromUs, toUs) {
  let cursor;
  do {
    const page = await get(base, token, "samples", { type, fromUs, toUs, limit: 500, cursor });
    yield* openRecords(privateKey, page);
    cursor = page.nextCursor;
  } while (cursor);
}
