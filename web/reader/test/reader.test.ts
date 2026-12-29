// The bundle's own wiring (reader.ts), driven as a page does it through globalThis.vitalStreamReader: which stores the
// production environment gets, and what the broadcasts, a stop and a sign-out leave in the browser's database.
import assert from "node:assert/strict";
import { beforeEach, test } from "node:test";
import { toBase64 } from "../../../clients/typescript/src/crypto/bytes.js";
import type { BrowserReader } from "../src/browserReader.js";
import { IndexedDbCacheStore } from "../src/cacheStore.js";
import type { FromWorker, ToWorker } from "../src/protocol.js";
import { IndexedDbReaderStore } from "../src/readerStore.js";
import { WorkerHost } from "../src/workerHost.js";
import { FakeIndexedDb, FakeKeyRange } from "./fakeIndexedDb.js";
import { type Account, account, NOW, page, subtle, USER } from "./fixtures.js";

const OTHER = "00000000-0000-4000-8000-000000000002";
const STEPS = "HKQuantityTypeIdentifierStepCount";

interface Api {
  start(userId: string): Promise<BrowserReader | null>;
  requestApproval(userId: string): Promise<{ requestId: string } | null>;
  pendingApproval(userId: string): Promise<unknown>;
  heldGrant(userId: string): Promise<string | null>;
  forgetStopped(userId: string, grantId: string): Promise<void>;
}

const channels = new Map<string, { onmessage: ((event: { data: unknown }) => void) | null }>();
const database = new FakeIndexedDb();
const store = new IndexedDbReaderStore(database as unknown as IDBFactory);
let held: Account;
const asked: string[] = [];
const cookies = new Map<string, string>();
const REQUEST = "00000000-0000-4000-8000-0000000000c1";
let refuse = false;

class FakeChannel {
  onmessage: ((event: { data: unknown }) => void) | null = null;
  constructor(name: string) { channels.set(name, this); }
  postMessage(): void {}
}

// The Worker runs the real host in this thread, on the browser's database as the real one does.
class FakeWorker {
  onmessage: ((event: { data: FromWorker }) => void) | null = null;
  readonly #host = new WorkerHost({
    subtle, store, now: () => NOW, post: (data) => this.onmessage?.({ data }), setTimer: () => 0, clearTimer: () => undefined, close: () => undefined,
  });
  postMessage(message: ToWorker): void { void this.#host.handle(message); }
  terminate(): void {}
}

async function answer(target: string): Promise<Response> {
  if (refuse) return new Response(null, { status: 403, headers: { "X-VS-Reader": "forget" } });
  const path = target.split("?")[0] ?? "";
  asked.push(path);
  if (path === "/account/browser-readers/requests") {
    return Response.json({ requestId: REQUEST, userId: USER, state: "pending", expiresAtMs: NOW + 900_000 });
  }
  if (path === "/account/sealed/grant") return Response.json({ grant: toBase64(held.grant), manifest: toBase64(held.manifest), cache: true });
  return Response.json({ ...page(held, "activity", ['{"value":1}']), nextCursor: null });
}

Object.assign(globalThis, {
  indexedDB: database, IDBKeyRange: FakeKeyRange, BroadcastChannel: FakeChannel, Worker: FakeWorker, READER_WORKER_URL: "/reader/worker.js",
  location: { origin: "https://vs.example" }, fetch: answer, addEventListener: () => undefined, dispatchEvent: () => true,
});
Object.assign(globalThis, {
  document: {
    get cookie() { return [...cookies].map((c) => c.join("=")).join("; "); },
    set cookie(line: string) { if (line.includes("Max-Age=0")) cookies.delete(line.split("=")[0]!); },
  },
});
Object.defineProperty(globalThis, "navigator", {
  value: { locks: { request: (_name: string, _options: object, run: () => unknown) => run() } }, configurable: true,
});
await import("../src/reader.js");
const api = (globalThis as unknown as { vitalStreamReader: Api }).vitalStreamReader;
const hear = (name: string, data: unknown) => channels.get(name)?.onmessage?.({ data });
const settle = () => new Promise((resolve) => setImmediate(resolve));
const copies = () => [database.count("reader"), database.count("cache-records"), database.count("cache-state")];

// A sealed copy as a later release would keep one: this one must never add to it, and must delete it with the reader.
async function plantCopy(): Promise<void> {
  const cache = new IndexedDbCacheStore(database as unknown as IDBFactory);
  await cache.saveState({ userId: USER, grantId: held.stored.grantId ?? "", keyEpoch: 1, cursor: "c0", ranges: { [STEPS]: [[0, 10]] }, groups: [] });
  const { records } = page(held, "activity", ['{"value":9}']);
  await cache.put([{ userId: USER, uuid: records[0]!.uuid, type: STEPS, startUs: 0, seq: 1, record: records[0]!, dataKey: null }]);
}

async function readOnce(): Promise<BrowserReader> {
  const reader = await api.start(USER);
  assert.ok(reader);
  assert.equal((await reader.readAll(STEPS, 0, 10, 100)).records[0]?.status, "opened");
  return reader;
}

beforeEach(async () => {
  refuse = false;
  database.refuseDeletion = false;
  asked.length = 0;
  cookies.clear();
  await store.clearAll();
  held = await account();
  await store.save(held.stored);
});

test("bundle: with the setting on, the browser still keeps no copy and reads everything from the server", async () => {
  await readOnce();
  await readOnce();
  assert.deepEqual(copies(), [1, 0, 0]);
  const visit = ["/account/sealed/grant", "/account/sealed/samples"];
  assert.deepEqual(asked, [...visit, ...visit]);

  await plantCopy();
  await readOnce();
  assert.deepEqual(asked.slice(4), visit);
});

test("bundle: a stopped reader is forgotten, stopped here (with any copy) or found out from the server; only its pin stays", async () => {
  await readOnce();
  await plantCopy();
  await api.forgetStopped(USER, held.stored.grantId ?? "");
  assert.deepEqual([await api.heldGrant(USER), ...copies()], [null, 1, 0, 0]);

  await store.clearAll();
  held = await account();
  await store.save(held.stored);
  await readOnce();
  refuse = true;
  await assert.rejects(api.start(USER), { name: "ReaderClosedError" });
  assert.deepEqual([await api.heldGrant(USER), ...copies()], [null, 1, 0, 0]);
});

test("bundle: a session that ends by itself closes opened data only; the same account reads on after its next sign-in", async () => {
  const reader = await readOnce();
  hear("vs-lock", "closed");
  await settle();
  await assert.rejects(reader.readAll(STEPS, 0, 10, 100), { name: "ReaderClosedError" });
  assert.ok((await store.load(USER))?.identityPin);
  await readOnce();
});

test("bundle: an explicit sign-out closes and deletes key, pin and copy; one heard late deletes no newer reader", async () => {
  const reader = await readOnce();
  await plantCopy();
  hear("vs-reader-forget", Date.now() - 3_600_000);
  await settle();
  await assert.rejects(reader.readAll(STEPS, 0, 10, 100), { name: "ReaderClosedError" });
  assert.deepEqual(copies(), [1, 1, 1]);

  hear("vs-reader-forget", Date.now());
  await settle();
  assert.deepEqual(copies(), [0, 0, 0]);
  assert.equal(await api.start(USER), null);
});

test("bundle: another account on this browser gets nothing of the first one's reader, pin or copy, and leaves them", async () => {
  await readOnce();
  await plantCopy();
  assert.equal(await api.start(OTHER), null);
  assert.equal(await api.pendingApproval(OTHER), null);
  assert.equal(await api.heldGrant(OTHER), null);
  const theirs = { ...(await account()).stored, userId: OTHER };
  assert.equal(await store.replace(OTHER, null, theirs), true);
  assert.equal((await store.load(OTHER))?.identityPin, undefined);
  await api.forgetStopped(OTHER, theirs.grantId ?? "");
  assert.deepEqual(copies(), [1, 1, 1]);
  assert.equal(await api.heldGrant(USER), held.stored.grantId);
});

test("bundle: a signal left from an old sign-out is used up before a new approval is stored, or nothing is stored", async () => {
  await plantCopy();
  cookies.set("__Host-vs_reader_forget", "1");
  database.refuseDeletion = true;
  await assert.rejects(api.requestApproval(USER));
  assert.deepEqual([asked.length, cookies.size, copies()], [0, 1, [1, 1, 1]]);

  database.refuseDeletion = false;
  assert.equal((await api.requestApproval(USER))?.requestId, REQUEST);
  // The old reader and copy are gone, the new request is stored, and no signal is left to delete it on the next page.
  assert.deepEqual([(await store.load(USER))?.requestId, copies(), cookies.size], [REQUEST, [1, 0, 0], 0]);
});
