import assert from "node:assert/strict";
import { test } from "node:test";
import { hmac } from "@noble/hashes/hmac.js";
import { sha256 } from "@noble/hashes/sha2.js";
import { MemorySeenDeliveries, ReceiverKey, WebhookReceiver, WebhookRejectedError, WebhookSecret } from "../src/index.js";
import { load, utf8 } from "./vectors.js";

const vector = load("vs1/webhook-delivery.json");
const signedAt = Number(vector.timestamp) * 1000;
const body = () => new TextEncoder().encode(vector.body);
const headers = (): Record<string, string> => ({
  "X-VitalStream-Delivery": vector.deliveryId,
  "x-vitalstream-timestamp": vector.timestamp,
  "x-vitalstream-signature": vector.signature,
});
const receiver = (options: { now?: () => number; userId?: string; seen?: MemorySeenDeliveries } = {}) =>
  new WebhookReceiver(WebhookSecret.parse(vector.secret), ReceiverKey.parse(vector.privateKey), { now: () => signedAt, ...options });
const rejection = (reason: string) => (error: unknown) => error instanceof WebhookRejectedError && error.reason === reason;

test("the delivery verifies and opens to the vector's payloads", () => {
  const received = receiver().receive(headers(), body());
  assert.equal(received.isRepeat, false);
  assert.deepEqual(received.records.filter((r) => r.status === "opened").map((r) => utf8(r.payload)), vector.payloads);
  assert.equal(received.records.at(-1)?.status, "deleted");
});

test("headers work as a fetch Headers object and as a function too", () => {
  const fetchHeaders = new Headers(headers());
  assert.equal(receiver().receive(fetchHeaders, body()).records.length, 4);
  assert.equal(receiver().receive((name) => fetchHeaders.get(name), body()).records.length, 4);
});

test("a changed body is refused", () => {
  const changed = body();
  changed[changed.length - 2] = (changed[changed.length - 2] ?? 0) ^ 1;
  assert.throws(() => receiver().receive(headers(), changed), rejection("wrong-signature"));
});

for (const [offset, refused] of [[-301, true], [-300, false], [300, false], [301, true]] as const) {
  test(`a timestamp ${offset} s off is ${refused ? "refused" : "accepted"}`, () => {
    const run = () => receiver({ now: () => signedAt + offset * 1000 }).receive(headers(), body());
    if (refused) assert.throws(run, rejection("stale"));
    else assert.doesNotThrow(run);
  });
}

for (const missing of ["X-VitalStream-Delivery", "x-vitalstream-timestamp", "x-vitalstream-signature"]) {
  test(`a missing ${missing} is refused`, () => {
    const h = Object.fromEntries(Object.entries(headers()).filter(([name]) => name !== missing));
    assert.throws(() => receiver().receive(h, body()), rejection("malformed"));
  });
}

test("another secret is refused", () => {
  const other = new WebhookReceiver(WebhookSecret.parse(`vsw_${"0".repeat(32)}_${"A".repeat(43)}`), ReceiverKey.parse(vector.privateKey), { now: () => signedAt });
  assert.throws(() => other.receive(headers(), body()), rejection("wrong-signature"));
});

test("replay protection is on without a store, and a finished message is a repeat for ten minutes", () => {
  let now = signedAt;
  const r = receiver({ now: () => now });
  r.complete(r.receive(headers(), body()));
  const repeat = r.receive(headers(), body());
  assert.equal(repeat.isRepeat, true);
  assert.deepEqual(repeat.records, []);
  const seen = new MemorySeenDeliveries(() => now);
  seen.add(vector.deliveryId, now + 600_000);
  now += 600_000;
  assert.equal(seen.has(vector.deliveryId), false);
});

test("records of another account are refused", () => {
  const received = receiver({ userId: crypto.randomUUID() }).receive(headers(), body());
  assert.deepEqual(received.records.map((r) => r.status), ["refused", "refused", "refused", "deleted"]);
});

const sign = (text: string, deliveryId: string) => {
  const secret = WebhookSecret.parse(vector.secret);
  const bytes = new TextEncoder().encode(text);
  const mac = hmac(sha256, secret.signingKey(), new Uint8Array([...new TextEncoder().encode(`${deliveryId}.${vector.timestamp}.`), ...bytes]));
  return { bytes, signature: `v1=${Buffer.from(mac).toString("hex")}` };
};

test("a body that names another message than the header is refused, though signed", () => {
  const other = crypto.randomUUID();
  const { bytes, signature } = sign(vector.body.replace(vector.deliveryId, other), vector.deliveryId);
  assert.throws(() => receiver().receive({ ...headers(), "x-vitalstream-signature": signature }, bytes), rejection("malformed"));
});

test("a replay reaches no second receiver that shares the store", () => {
  const seen = new MemorySeenDeliveries(() => signedAt);
  const firstReceiver = receiver({ seen });
  firstReceiver.complete(firstReceiver.receive(headers(), body()));
  const replay = receiver({ seen }).receive(headers(), body());
  assert.equal(replay.isRepeat, true);
  assert.deepEqual(replay.records, []);
});

test("a body that is not JSON is refused without its text", () => {
  const { bytes, signature } = sign("not json Zcanaryq8", vector.deliveryId);
  assert.throws(() => receiver().receive({ ...headers(), "x-vitalstream-signature": signature }, bytes), (e: unknown) => rejection("malformed")(e) && !String((e as Error).message).includes("Zcanaryq8"));
});
