// The private key in a browser that gives a stored X25519 key back, in one that loses it (WebKit), and in one that loses
// every key: which form is kept, and that the approval holds from the request to an opened record.
import assert from "node:assert/strict";
import { test } from "node:test";
import { sha256 } from "@noble/hashes/sha2.js";
import { checkApproval, pendingApproval, requestApproval } from "../src/approval.js";
import { openKey, type WrappedKey } from "../src/keptKey.js";
import type { FromWorker } from "../src/protocol.js";
import { IndexedDbReaderStore } from "../src/readerStore.js";
import { WorkerHost } from "../src/workerHost.js";
import { FakeIndexedDb } from "./fakeIndexedDb.js";
import { account, NOW, page, signGrant, signManifest, subtle, USER } from "./fixtures.js";

const REQUEST = "00000000-0000-4000-8000-0000000000c1";
const GRANT = "00000000-0000-4000-8000-0000000000c2";
const OTHER = "00000000-0000-4000-8000-000000000002";
const x25519Key = (key: CryptoKey) => key.algorithm.name === "X25519";

function browser(loses: (key: CryptoKey) => boolean) {
  const database = new FakeIndexedDb();
  database.loses = loses;
  const store = new IndexedDbReaderStore(database as unknown as IDBFactory);
  let state: object = { state: "pending" };
  let posts = 0;
  const env = {
    subtle, store, now: () => NOW, random: (bytes: Uint8Array) => crypto.getRandomValues(bytes),
    fetch: (async (_path, init) => {
      if (init?.method === "POST") posts++;
      return Response.json({ requestId: REQUEST, userId: USER, expiresAtMs: NOW + 900_000, ...state });
    }) as typeof fetch,
  };
  return {
    database, store, posts: () => posts, grant: () => { state = { state: "granted", grantId: GRANT }; },
    request: () => requestApproval(env, USER, "https://vitalstream.example"), check: () => checkApproval(env, USER, REQUEST),
  };
}

test("kept key: a browser that gives the native key back keeps that, and nothing of the trial stays", async () => {
  const b = browser(() => false);
  assert.ok((await b.request())?.code);
  const key = (await b.store.load(USER))?.privateKey;
  assert.ok(key instanceof CryptoKey);
  assert.deepEqual([key.extractable, b.database.count("reader")], [false, 1]);
});

test("kept key: a browser that loses the native key keeps it wrapped for this account and request only", async () => {
  const b = browser(x25519Key);
  assert.ok((await b.request())?.code);
  assert.equal(await b.check(), "pending");
  assert.equal(b.database.count("reader"), 1);
  const key = (await b.store.load(USER))?.privateKey as WrappedKey;
  assert.equal(key.wrapping.extractable, false);
  const opened = await openKey(subtle, key, USER, REQUEST);
  assert.equal(opened.extractable, false);
  await assert.rejects(subtle.exportKey("pkcs8", opened));
  await assert.rejects(openKey(subtle, key, OTHER, REQUEST));
  await assert.rejects(openKey(subtle, key, USER, GRANT));
});

test("kept key: the Worker opens records with the wrapped key, and the pin and a late sign-out keep the reader", async () => {
  const b = browser(x25519Key);
  await b.request();
  b.grant();
  assert.equal(await b.check(), "granted");
  const stored = await b.store.load(USER);
  assert.ok(stored);

  const a = await account();
  const grant = signGrant(a.identity, stored, ["activity"]);
  const manifest = signManifest(a.identity, a.groups, [[GRANT, sha256(grant)]]);
  const sealed = page({ ...a, stored: { ...a.stored, requestId: REQUEST, grantId: GRANT, publicKey: stored.publicKey } }, "activity", ['{"value":1}']);
  for (let visit = 0; visit < 2; visit++) {
    const posted: FromWorker[] = [];
    const worker = new WorkerHost({
      subtle, store: b.store, now: () => NOW, post: (m) => posted.push(m), setTimer: () => 0, clearTimer: () => undefined, close: () => undefined,
    });
    await worker.handle({ id: 1, op: "open", userId: USER, grant, manifest });
    await worker.handle({ id: 2, op: "page", page: sealed });
    const answer = posted.at(-1);
    assert.ok(answer && "ok" in answer && answer.ok);
    assert.equal(answer.records[0]?.status, "opened");
    await b.store.clearOlder(NOW - 1, NOW);
    assert.ok((await b.store.load(USER))?.identityPin);
  }
});

test("kept key: a record an earlier version lost blocks nothing", async () => {
  const b = browser(x25519Key);
  await b.store.save({ ...(await account()).stored, createdAtMs: NOW });
  assert.equal(b.database.count("reader"), 1);
  assert.equal(await pendingApproval(b.store, USER), null);
  await b.store.clearOlder(NOW - 1, NOW);
  await b.store.save({ ...(await account()).stored, createdAtMs: NOW });
  assert.ok((await b.request())?.code);
  assert.equal(await b.check(), "pending");
});

test("kept key: a browser that keeps neither form is told so before the server is asked", async () => {
  const b = browser(() => true);
  await assert.rejects(b.request(), { name: "ReaderNotKeptError" });
  assert.deepEqual([b.posts(), b.database.count("reader")], [0, 0]);
});
