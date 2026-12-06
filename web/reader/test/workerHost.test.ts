import assert from "node:assert/strict";
import { test } from "node:test";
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
});
