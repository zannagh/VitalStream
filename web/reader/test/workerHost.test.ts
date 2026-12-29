import assert from "node:assert/strict";
import { test } from "node:test";
import { ed25519 } from "@noble/curves/ed25519.js";
import { fingerprintWords } from "../../../clients/typescript/src/crypto/receiverWords.js";
import type { FromWorker } from "../src/protocol.js";
import { IDLE_MS } from "../src/protocol.js";
import { MemoryReaderStore } from "../src/readerStore.js";
import { WorkerHost } from "../src/workerHost.js";
import { account, NOW, page, subtle } from "./fixtures.js";

async function host() {
  const a = await account();
  const store = new MemoryReaderStore();
  await store.save(a.stored);
  const posted: FromWorker[] = [];
  const timers: (() => void)[] = [];
  let closed = false;
  const worker = new WorkerHost({
    subtle, store, now: () => NOW, post: (m) => posted.push(m),
    setTimer: (callback, ms) => (assert.equal(ms, IDLE_MS), timers.push(callback)), clearTimer: () => undefined, close: () => (closed = true),
  });
  return { a, store, posted, timers, worker, closed: () => closed };
}

test("worker: opens the grant, pins the identity key, opens pages, and drops the keys when idle", async () => {
  const h = await host();
  await h.worker.handle({ id: 1, op: "open", userId: h.a.stored.userId, grant: h.a.grant, manifest: h.a.manifest });
  assert.equal((await h.store.load(h.a.stored.userId))?.identityPin?.length, 32);
  await h.worker.handle({ id: 2, op: "page", page: page(h.a, "activity", ["{}"]) });
  const answer = h.posted[1];
  assert.ok(answer && "id" in answer && answer.ok && answer.records[0]?.status === "opened");

  h.timers.at(-1)?.();
  assert.deepEqual(h.posted.at(-1), { op: "locked" });
  await h.worker.handle({ id: 3, op: "page", page: page(h.a, "activity", ["{}"]) });
  assert.deepEqual(h.posted.at(-1), { id: 3, ok: false, error: "Error" });
});

test("worker: lock drops the keys and ends the Worker; a grant that does not fit opens nothing", async () => {
  const h = await host();
  await h.worker.handle({ op: "lock" });
  assert.equal(h.closed(), true);
  await h.worker.handle({ id: 1, op: "open", userId: h.a.stored.userId, grant: h.a.grant, manifest: (await account()).manifest });
  // Another account's manifest: its identity key did not sign this grant.
  assert.deepEqual(h.posted.at(-1), { id: 1, ok: false, error: "GrantRefusedError" });
  assert.equal((await h.store.load(h.a.stored.userId))?.identityPin, undefined);
});

test("worker: a new approval after a grant ends keeps the old identity pin", async () => {
  const h = await host();
  const userId = h.a.stored.userId;
  await h.worker.handle({ id: 1, op: "open", userId, grant: h.a.grant, manifest: h.a.manifest });
  const old = await h.store.load(userId);
  assert.ok(old?.identityPin);
  assert.equal(await h.store.replace(userId, old, null), true);

  const next = await account();
  assert.equal(await h.store.replace(userId, null, next.stored), true);
  await h.worker.handle({ id: 2, op: "open", userId, grant: next.grant, manifest: next.manifest });
  // The page gets the key it met as words, for the owner to compare with the phone.
  const identityWords = fingerprintWords("phone-ik", ed25519.getPublicKey(next.identity));
  assert.deepEqual(h.posted.at(-1), { id: 2, ok: false, error: "IdentityChangedError", identityWords });
  assert.deepEqual((await h.store.load(userId))?.identityPin, old.identityPin);
});

test("worker: interleaved chart reads keep apart by id, and a dropped read leaves nothing behind", async () => {
  const h = await host();
  await h.worker.handle({ id: 1, op: "open", userId: h.a.stored.userId, grant: h.a.grant, manifest: h.a.manifest });
  const query = { type: "HKQuantityTypeIdentifierStepCount", fromUs: 0, beforeUs: 10 };
  await h.worker.handle({ id: 2, op: "seriesPage", read: 1, page: page(h.a, "activity", ['{"value":1}']) });
  await h.worker.handle({ id: 3, op: "seriesPage", read: 2, page: page(h.a, "activity", ['{"value":2}', '{"value":3}']) });
  await h.worker.handle({ id: 4, op: "seriesEnd", read: 1, query });
  await h.worker.handle({ op: "seriesDrop", read: 1 });
  await h.worker.handle({ id: 5, op: "seriesEnd", read: 2, query });
  const answers = h.posted.filter((m): m is Extract<typeof m, { series?: unknown }> => "series" in m && m.series !== undefined);
  assert.deepEqual(answers.map((m) => m.series?.rows), [1, 2]);
  await h.worker.handle({ op: "seriesDrop", read: 2 });
  await h.worker.handle({ id: 6, op: "seriesEnd", read: 2, query });
  assert.equal(("series" in (h.posted.at(-1) ?? {}) ? (h.posted.at(-1) as { series?: { rows: number } }).series?.rows : -1), 0);
});
