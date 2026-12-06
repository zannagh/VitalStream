import assert from "node:assert/strict";
import { test } from "node:test";
import { toBase64 } from "../../../clients/typescript/src/crypto/bytes.js";
import { BrowserReader, type WorkerLike } from "../src/browserReader.js";
import { MemoryCacheStore } from "../src/cacheStore.js";
import type { FromWorker, ToWorker } from "../src/protocol.js";
import { MemoryReaderStore } from "../src/readerStore.js";
import { SealedCache } from "../src/sealedCache.js";
import { WorkerHost } from "../src/workerHost.js";
import { account, NOW, page, subtle, USER } from "./fixtures.js";

const STEPS = "HKQuantityTypeIdentifierStepCount";
const LOCATION = "VitalStreamContextLocation";

function worker(store: MemoryReaderStore): WorkerLike {
  const fake: WorkerLike = { onmessage: null, terminate: () => undefined, postMessage: (message: ToWorker) => void host.handle(message) };
  const host = new WorkerHost({
    subtle, store, now: () => NOW, post: (m: FromWorker) => fake.onmessage?.({ data: m }),
    setTimer: () => 0, clearTimer: () => undefined, close: () => undefined,
  });
  return fake;
}

type Server = { cache: boolean; samples: unknown[]; changes: unknown[]; changesStatus?: number; asked: string[]; puts: string[] };

// A browser with one account, a cache store, and a made-up server: sample pages, a change feed, the owner's setting.
async function setUp(server: Partial<Server> = {}) {
  const a = await account();
  const store = new MemoryReaderStore();
  await store.save(a.stored);
  const cache = new MemoryCacheStore();
  const s: Server = { cache: true, samples: [], changes: [], asked: [], puts: [], ...server };
  const answer = (target: string, init?: RequestInit): Response => {
    const path = target.split("?")[0] ?? "";
    s.asked.push(path === "/account/sealed/samples" ? `samples ${new URLSearchParams(target.split("?")[1]).get("type")}` : path);
    if (init?.method === "PUT") {
      s.puts.push(String(init.body));
      return new Response(null, { status: 204 });
    }
    if (path === "/account/sealed/grant") return Response.json({ grant: toBase64(a.grant), manifest: toBase64(a.manifest), cache: s.cache });
    if (path === "/account/sealed/changes/start") return Response.json({ cursor: "c0" });
    if (path === "/account/sealed/changes") {
      if (s.changesStatus) return new Response(null, { status: s.changesStatus });
      const next = s.changes.shift() ?? { keys: page(a, "activity", []).keys, records: [] };
      return Response.json({ ...(next as object), nextCursor: `c${s.asked.length}`, hasMore: s.changes.length > 0 });
    }
    if (path === "/account/sealed/samples") return Response.json({ ...(s.samples.shift() as object), nextCursor: null });
    return new Response(null, { status: 500 });
  };
  const env = { subtle, store, cache, origin: "https://vs.example", now: () => NOW, makeWorker: () => worker(store), fetch: (async (t: string, i?: RequestInit) => answer(t, i)) as typeof fetch };
  return { a, s, env, cache };
}

const values = (records: { payload: Uint8Array | null }[]) => records.map((r) => new TextDecoder().decode(r.payload ?? new Uint8Array()));

test("cache on: a range read whole comes from the cache next time, in this visit and the next; the feed starts at the newest change", async () => {
  const t = await setUp();
  t.s.samples.push(page(t.a, "activity", ['{"value":1}', '{"value":2}']));
  const reader = await BrowserReader.start(t.env, USER);
  assert.ok(reader?.cacheOn);
  assert.deepEqual(values((await reader.readAll(STEPS, 0, 10, 100)).records), ['{"value":1}', '{"value":2}']);
  assert.deepEqual(values((await reader.readAll(STEPS, 0, 10, 100)).records), ['{"value":1}', '{"value":2}']);
  assert.deepEqual(values((await reader.readAll(STEPS, 0, 5, 100)).records), ['{"value":1}', '{"value":2}']);
  assert.deepEqual(t.s.asked.filter((p) => p !== "/account/sealed/grant"), ["/account/sealed/changes/start", `samples ${STEPS}`]);

  const again = await BrowserReader.start(t.env, USER);
  assert.ok(again);
  assert.equal((await again.readAll(STEPS, 0, 10, 100)).records.length, 2);
  assert.equal(t.s.asked.filter((p) => p.startsWith("samples")).length, 1);
  assert.equal(t.s.asked.at(-1), "/account/sealed/changes");
});

test("the change feed: a deletion leaves, a stored record in a range held comes in, one outside it does not", async () => {
  const t = await setUp();
  const first = page(t.a, "activity", ['{"value":1}', '{"value":2}']);
  t.s.samples.push(first);
  await (await BrowserReader.start(t.env, USER))!.readAll(STEPS, 0, 10, 100);

  const added = page(t.a, "activity", ['{"value":3}']);
  const outside = page(t.a, "activity", ['{"value":4}']);
  const gone = { ...first.records[0], change: "deleted", seq: 5 };
  t.s.changes.push({ keys: added.keys, records: [gone, { ...added.records[0], seq: 6 }] }, { keys: outside.keys, records: [{ ...outside.records[0], startUs: 50, seq: 7 }] });
  const reader = await BrowserReader.start(t.env, USER);
  assert.deepEqual(values((await reader!.readAll(STEPS, 0, 10, 100)).records), ['{"value":2}', '{"value":3}']);
  assert.equal(t.s.asked.filter((p) => p === "/account/sealed/changes").length, 2);
  assert.equal([...t.cache.entries.values()].length, 2);
});

test("a cursor too old starts the cache over; a feed turned off meanwhile drops it; reads go to the server then", async () => {
  const t = await setUp();
  t.s.samples.push(page(t.a, "activity", ['{"value":1}']));
  await (await BrowserReader.start(t.env, USER))!.readAll(STEPS, 0, 10, 100);

  t.s.changesStatus = 410;
  t.s.samples.push(page(t.a, "activity", ['{"value":9}']));
  const reader = await BrowserReader.start(t.env, USER);
  assert.deepEqual(values((await reader!.readAll(STEPS, 0, 10, 100)).records), ['{"value":9}']);
  assert.ok(t.s.asked.lastIndexOf("/account/sealed/changes/start") > 0);

  t.s.changesStatus = 404;
  t.s.samples.push(page(t.a, "activity", ['{"value":8}']));
  const off = await BrowserReader.start(t.env, USER);
  assert.deepEqual(values((await off!.readAll(STEPS, 0, 10, 100)).records), ['{"value":8}']);
  assert.equal(t.cache.entries.size + t.cache.states.size, 0);
});

test("never cached: context data, a range cut short, and anything while the owner has the cache off", async () => {
  const t = await setUp();
  const located = page(t.a, "activity", ['{"value":1}']);
  const asLocation = { ...located, records: located.records.map((r) => ({ ...r, type: LOCATION, group: "location" })) };
  t.s.samples.push(asLocation, asLocation, page(t.a, "activity", ['{"value":1}', '{"value":2}']), page(t.a, "activity", ['{"value":1}']));
  const reader = await BrowserReader.start(t.env, USER);
  await reader!.readAll(LOCATION, 0, 10, 100);
  await reader!.readAll(LOCATION, 0, 10, 100);
  assert.equal((await reader!.readAll(STEPS, 0, 10, 1)).more, true);
  await reader!.readAll(STEPS, 0, 10, 100);
  assert.deepEqual(t.s.asked.filter((p) => p.startsWith("samples")), [`samples ${LOCATION}`, `samples ${LOCATION}`, `samples ${STEPS}`, `samples ${STEPS}`]);
  assert.ok([...t.cache.entries.values()].every((e) => e.type === STEPS));

  const off = await setUp({ cache: false });
  await off.cache.saveState({ userId: USER, grantId: off.a.stored.grantId!, keyEpoch: 1, cursor: "x", ranges: {}, groups: [] });
  off.s.samples.push(page(off.a, "activity", ['{"value":1}']), page(off.a, "activity", ['{"value":1}']));
  const plain = await BrowserReader.start(off.env, USER);
  await plain!.readAll(STEPS, 0, 10, 100);
  await plain!.readAll(STEPS, 0, 10, 100);
  assert.equal(off.s.asked.filter((p) => p.startsWith("samples")).length, 2);
  assert.equal(off.cache.states.size, 0);
  assert.ok(!off.s.asked.some((p) => p.includes("changes")));
});

test("the owner's setting: off drops what the cache holds here, on starts it; a chart's series comes from the cache too", async () => {
  const t = await setUp({ cache: false });
  t.s.samples.push(page(t.a, "activity", ['{"value":4}', '{"value":6}']));
  const reader = await BrowserReader.start(t.env, USER);
  assert.equal(await reader!.setCache(true), 204);
  assert.deepEqual(t.s.puts, ['{"on":true}']);
  const query = { type: STEPS, fromUs: 0, beforeUs: 10 };
  const first = await reader!.series(query);
  const second = await reader!.series(query);
  assert.equal(first.rows, 2);
  assert.deepEqual(second, first);
  assert.equal(t.s.asked.filter((p) => p.startsWith("samples")).length, 1);
  assert.equal(await reader!.setCache(false), 204);
  assert.equal(t.cache.entries.size + t.cache.states.size, 0);
});

test("a page of a new key epoch or another grant: the cache starts over, or keeps out what is not its own", async () => {
  const t = await setUp();
  const cache = await SealedCache.open(t.cache, USER, t.a.stored.grantId!);
  const first = page(t.a, "activity", ['{"value":1}']);
  await cache.put(first);
  await cache.cover(STEPS, 0, 10);
  assert.equal(t.cache.entries.size, 1);

  await cache.put({ ...page(t.a, "activity", ['{"value":2}']), keys: { ...first.keys, credentialId: "someone-else" } });
  assert.equal(t.cache.entries.size, 1);

  const next = page(t.a, "activity", ['{"value":3}']);
  await cache.put({ ...next, keys: { ...next.keys, keyEpoch: 2 } });
  assert.deepEqual([...t.cache.entries.values()].map((e) => e.uuid), [next.records[0]!.uuid]);
  assert.equal(cache.covered(STEPS, 0, 10), false);
  assert.equal((await cache.page(STEPS, 0, 10)).keys.keyEpoch, 2);

  // Another grant of the same account (approved again): what the old one kept goes.
  const other = await SealedCache.open(t.cache, USER, "00000000-0000-4000-8000-0000000000ff");
  assert.equal(t.cache.entries.size, 0);
  assert.equal(other.cursor, null);
});

test("a failed write (a full quota): the cache is dropped and the read goes on from the server, now and later", async () => {
  const t = await setUp();
  t.cache.put = async () => {
    throw new DOMException("The quota was exceeded.", "QuotaExceededError");
  };
  t.s.samples.push(page(t.a, "activity", ['{"value":1}']), page(t.a, "activity", ['{"value":1}']));
  const reader = await BrowserReader.start(t.env, USER);
  assert.deepEqual(values((await reader!.readAll(STEPS, 0, 10, 100)).records), ['{"value":1}']);
  assert.equal(t.cache.states.size, 0);
  assert.equal((await reader!.readAll(STEPS, 0, 10, 100)).records.length, 1);
  assert.equal(t.s.asked.filter((p) => p.startsWith("samples")).length, 2);
});

test("once the reader closed, a read still under way writes nothing to the cache", async () => {
  const t = await setUp();
  let release: () => void = () => undefined;
  let reached: () => void = () => undefined;
  const held = new Promise<void>((resolve) => { release = resolve; });
  const atRead = new Promise<void>((resolve) => { reached = resolve; });
  const fetchFirst = t.env.fetch;
  t.env.fetch = (async (target: string, init?: RequestInit) => {
    if (target.startsWith("/account/sealed/samples")) {
      reached();
      await held;
    }
    return fetchFirst(target, init);
  }) as typeof fetch;
  t.s.samples.push(page(t.a, "activity", ['{"value":1}']));
  const reader = await BrowserReader.start(t.env, USER);
  const reading = assert.rejects(reader!.readAll(STEPS, 0, 10, 100));
  await atRead;
  reader!.close();
  release();
  await reading;
  assert.equal(t.cache.entries.size, 0);
  assert.deepEqual((await t.cache.state(USER))?.ranges, {});
});

test("location and device wraps never enter the cache; a record whose start moved out of a range held leaves it", async () => {
  const t = await setUp();
  const grantId = t.a.stored.grantId!;
  const first = page(t.a, "activity", ['{"value":1}']);
  const locationWrap = { ...first.keys.groups[0]!, wrapId: "00000000-0000-4000-8000-00000000aaaa", group: "location" };
  await t.cache.saveState({ userId: USER, grantId, keyEpoch: 1, cursor: "c", ranges: {}, groups: [locationWrap] });
  const cache = await SealedCache.open(t.cache, USER, grantId);
  await cache.put({ ...first, keys: { ...first.keys, groups: [...first.keys.groups, { ...locationWrap, wrapId: "00000000-0000-4000-8000-00000000bbbb", group: "device" }] } });
  await cache.cover(STEPS, 0, 10);
  assert.deepEqual((await t.cache.state(USER))?.groups.map((g) => g.group), ["activity"]);
  assert.deepEqual(((await cache.page(STEPS, 0, 10)).keys.groups ?? []).map((g) => g.group), ["activity"]);

  await cache.apply({ keys: first.keys, records: [{ ...first.records[0]!, startUs: 50, seq: 9 }] });
  assert.equal(t.cache.entries.size, 0);
  assert.equal((await cache.page(STEPS, 0, 10)).records.length, 0);
});
