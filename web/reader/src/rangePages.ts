// Where a range's sealed pages come from: the cache, once it holds the range whole, else the server, page by page, kept in
// the cache as they arrive and marked whole only when the last one came. A reader that stops early (a cut, an abort)
// leaves the range not held. Also brings the cache up to date with the change feed.
import { ReadFailedError } from "./readFailedError.js";
import { cacheable, type SealedCache, type SealedPage } from "./sealedCache.js";

export const PAGE_SIZE = 500;

type Json = (path: string) => Promise<unknown>;

/** The sealed pages of one type over [fromUs, toUs), in the server's order. */
export async function* rangePages(json: Json, cache: SealedCache | null, type: string, fromUs: number, toUs: number): AsyncGenerator<SealedPage> {
  const keep = cache !== null && cacheable(type) ? cache : null;
  if (keep?.covered(type, fromUs, toUs)) {
    const whole = await keep.page(type, fromUs, toUs);
    for (let at = 0; at === 0 || at < whole.records.length; at += PAGE_SIZE) yield { keys: whole.keys, records: whole.records.slice(at, at + PAGE_SIZE) };
    return;
  }
  await keep?.forget(type, fromUs, toUs);
  let cursor: string | null = null;
  do {
    const path = `/account/sealed/samples?type=${encodeURIComponent(type)}&fromUs=${fromUs}&toUs=${toUs}`
      + `&limit=${PAGE_SIZE}${cursor === null ? "" : `&cursor=${encodeURIComponent(cursor)}`}`;
    const page = (await json(path)) as SealedPage & { nextCursor?: string | null };
    await keep?.put(page);
    yield page;
    cursor = typeof page.nextCursor === "string" ? page.nextCursor : null;
  } while (cursor !== null);
  await keep?.cover(type, fromUs, toUs);
}

/**
 * Applies what changed since the cache's cursor; a cache without one starts at the account's newest change. A cursor too
 * old (410) starts the cache over.
 */
export async function syncCache(json: Json, cache: SealedCache): Promise<void> {
  if (cache.cursor === null) {
    const start = (await json("/account/sealed/changes/start")) as { cursor?: unknown };
    if (typeof start.cursor !== "string") throw new Error("The server gave no changes cursor.");
    await cache.setCursor(start.cursor);
    return;
  }
  let more = true;
  while (more) {
    let page: SealedPage & { nextCursor?: unknown; hasMore?: unknown };
    try {
      page = (await json(`/account/sealed/changes?cursor=${encodeURIComponent(cache.cursor ?? "")}&limit=${PAGE_SIZE}`)) as typeof page;
    } catch (error) {
      if (!(error instanceof ReadFailedError) || error.status !== 410) throw error;
      await cache.reset();
      return syncCache(json, cache);
    }
    await cache.apply(page);
    if (typeof page.nextCursor !== "string") throw new Error("The server gave no next cursor.");
    await cache.setCursor(page.nextCursor);
    more = page.hasMore === true;
  }
}
