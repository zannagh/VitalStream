import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";
import { fingerprintWords } from "../../../clients/typescript/src/crypto/receiverWords.js";
import { approvalCode, cancelApproval, checkApproval, pendingApproval, requestApproval } from "../src/approval.js";
import { MemoryReaderStore } from "../src/readerStore.js";
import { subtle, USER } from "./fixtures.js";

const REQUEST = "00000000-0000-4000-8000-0000000000c1";
const GRANT = "00000000-0000-4000-8000-0000000000c2";
const ORIGIN = "https://vitalstream.example";
const EXPIRES = 1_798_000_000_000;
const CREATED = EXPIRES - 900_000;
const horizon = { requestId: REQUEST, userId: USER, expiresAtMs: EXPIRES };
const vectors = JSON.parse(readFileSync(new URL("../../../test/vectors/vs1/browser-qr.json", import.meta.url), "utf8"));

test("the browser emits the canonical QR and eight words from the shared vector", () => {
  for (const entry of vectors.accepted) {
    const key = Buffer.from(entry.key, "hex");
    const secret = Buffer.from(entry.secret, "hex");
    const code = approvalCode(entry.server, entry.account, REQUEST, key, secret);
    assert.deepEqual(JSON.parse(code), JSON.parse(entry.payload), entry.name);
    assert.equal(code, JSON.stringify({ ...JSON.parse(vectors.accepted[0].payload), key: JSON.parse(entry.payload).key }));
    assert.deepEqual(fingerprintWords("browser-reader", key), entry.words);
  }
  assert.throws(() => approvalCode("http://vitalstream.example", USER, REQUEST, new Uint8Array(32), new Uint8Array(16)));
});

function setup() {
  const store = new MemoryReaderStore();
  const posts: Record<string, string>[] = [];
  let reply = Response.json({ ...horizon, state: "pending" });
  let offline = false;
  const env = {
    subtle, store, now: () => CREATED, random: (bytes: Uint8Array) => (bytes.fill(bytes.length), bytes),
    fetch: (async (_path, init) => {
      if (offline) throw new TypeError("fetch failed");
      if (init?.method !== "POST") return reply.clone();
      posts.push(JSON.parse(String(init.body)));
      return Response.json({ ...horizon, state: "pending" });
    }) as typeof fetch,
  };
  return {
    env, posts, reply: (answer: Response) => { reply = answer; }, offline: (value: boolean) => { offline = value; },
    request: () => requestApproval(env, USER, ORIGIN), check: () => checkApproval(env, USER, REQUEST),
  };
}

test("only the QR hash and read auth secret go to the server, and a second page resumes without a QR", async () => {
  const h = setup();
  const started = await h.request();
  assert.ok(started?.code);
  const qr = JSON.parse(started.code);
  const [post] = h.posts;
  assert.ok(post);
  assert.deepEqual(Object.keys(post), ["publicKey", "secretHash", "authSecret"]);
  assert.deepEqual(Buffer.from(post.publicKey!, "base64"), Buffer.from(qr.key, "base64url"));
  assert.deepEqual(Buffer.from(post.secretHash!, "base64"), Buffer.from(await subtle.digest("SHA-256", Buffer.from(qr.secret, "base64url"))));
  assert.equal(JSON.stringify(post).includes(qr.secret), false);
  const stored = await h.env.store.load(USER);
  assert.deepEqual([stored?.authKey.extractable, stored?.createdAtMs], [false, CREATED]);
  const pending = { requestId: REQUEST, expiresAtMs: EXPIRES };
  assert.deepEqual(await pendingApproval(h.env.store, USER), pending);
  assert.deepEqual(await h.request(), pending);
  assert.equal(h.posts.length, 1);

  h.reply(Response.json({ ...horizon, state: "granted", grantId: GRANT }));
  assert.deepEqual(await Promise.all([h.check(), h.check()]), ["granted", "granted"]);
  assert.equal(await h.request(), null);
  assert.equal((await h.env.store.load(USER))?.grantId, GRANT);
});

test("offline and stale sign-in leave the pending request for a retry; expiry, 404 and cancel discard it", async () => {
  const h = setup();
  await h.request();
  h.offline(true);
  await assert.rejects(h.check(), TypeError);
  h.offline(false);
  h.reply(new Response(null, { status: 403 }));
  await assert.rejects(h.check(), { status: 403 });
  assert.equal((await pendingApproval(h.env.store, USER))?.requestId, REQUEST);

  for (const response of [new Response(null, { status: 404 }), Response.json({ ...horizon, state: "expired" })]) {
    h.reply(response);
    assert.equal(await h.check(), "expired");
    assert.equal(await pendingApproval(h.env.store, USER), null);
    await h.request();
  }
  await cancelApproval(h.env.store, USER, REQUEST);
  assert.equal(await pendingApproval(h.env.store, USER), null);
  // Only the server says a code expired: a request cancelled here, in this or another tab, is gone.
  assert.equal(await h.check(), "gone");
});
