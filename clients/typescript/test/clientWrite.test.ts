import assert from "node:assert/strict";
import { test } from "node:test";
import { ed25519 } from "@noble/curves/ed25519.js";
import { ApiCredential, ClientSigningKey, VitalStreamClient, ReceiverKey } from "../src/index.js";
import { createMessage, deleteKey, deleteMessage } from "../src/writes/writeSignature.js";
import { fakeFetch, ORIGIN } from "./fakeFetch.js";
import { hex, load } from "./vectors.js";

const vector = load("vs1/client-write.json");
const seed = Buffer.from(hex(vector.client_seed)).toString("base64");
const USER = "00000000-0000-4000-8000-000000000001";
const CREDENTIAL = "00000000-0000-4000-8000-0000000000e2";

function message(entry: Record<string, string | number | boolean | null>): Uint8Array {
  const at = Number(entry.signed_at_ms);
  if (entry.operation === "delete") {
    return deleteMessage(String(entry.user_id), String(entry.credential_id), String(entry.idempotency_key), String(entry.sample_uuid), at);
  }
  return createMessage(String(entry.user_id), String(entry.credential_id), {
    idempotencyKey: String(entry.idempotency_key), type: String(entry.type), startUs: Number(entry.start_us), endUs: Number(entry.end_us),
    value: Number(entry.value), unit: entry.unit as string | null, cycleStart: entry.cycle_start as boolean | null,
  }, at);
}

test("client writes: every accepted entry is built and signed to the published bytes", () => {
  const key = ClientSigningKey.parse(seed);
  assert.equal(key.publicKey, Buffer.from(hex(vector.client_public_key)).toString("base64"));
  for (const entry of vector.accepted) {
    const built = message(entry);
    assert.deepEqual(built, hex(entry.message), entry.name);
    assert.deepEqual(key.sign(built), hex(entry.signature), entry.name);
  }
  for (const entry of vector.refused) {
    assert.equal(ed25519.verify(hex(entry.signature), message(entry), hex(vector.client_public_key)), false, entry.name);
  }
});

test("client writes: the signing key prints its words under api-signer, and a value that is not finite is never signed", () => {
  const key = ClientSigningKey.parse(seed);
  assert.deepEqual(key.words(), vector.client_words);
  assert.equal(String(key).includes(seed), false);
  for (const entry of vector.not_signable) {
    const value = entry.value === "NaN" ? NaN : entry.value === "Infinity" ? Infinity : -Infinity;
    assert.throws(() => createMessage(USER, CREDENTIAL, { idempotencyKey: "k", type: "t", startUs: 1, endUs: 1, value }, 1), RangeError);
  }
});

test("client writes: with a signing key, writes and deletions go out signed", async () => {
  const answer = JSON.stringify({ id: "00000000-0000-4000-8000-0000000000aa", operation: "create", type: "t", tier: "standard", status: "Pending",
    createdAt: "2026-01-01T00:00:00Z", expiresAt: "2026-01-02T00:00:00Z", appliedAt: null, verified: false, sampleUuid: null });
  const fake = fakeFetch(() => ({ status: 202, body: answer }));
  const signingKey = ClientSigningKey.parse(seed);
  const token = `vs_${CREDENTIAL.replaceAll("-", "")}_${"a".repeat(43)}`;
  const client = new VitalStreamClient(ORIGIN, ApiCredential.parse(token), ReceiverKey.generate(), {
    fetch: fake.fetch, sleep: fake.sleep, userId: USER, signingKey, now: () => 1_796_000_000_000,
  });
  const request = { idempotencyKey: "weigh-in-1", type: "HKQuantityTypeIdentifierBodyMass", startUs: 1_795_990_000_000_000, endUs: 1_795_990_000_000_000, value: 72.5, unit: "kg" };
  await client.write(request);
  const sample = "00000000-0000-4000-8000-0000000000e3";
  await client.deleteSample(sample);

  const body = JSON.parse(fake.requests[0]?.body ?? "{}");
  assert.equal(body.signedAtMs, 1_796_000_000_000);
  const publicKey = hex(vector.client_public_key);
  assert.ok(ed25519.verify(Buffer.from(body.signature, "base64"), createMessage(USER, CREDENTIAL, request, 1_796_000_000_000), publicKey));
  const headers = fake.requests[1]?.headers;
  assert.equal(headers?.get("VitalStream-Signed-At"), "1796000000000");
  const signature = Buffer.from(headers?.get("VitalStream-Signature") ?? "", "base64");
  assert.ok(ed25519.verify(signature, deleteMessage(USER, CREDENTIAL, deleteKey(sample), sample, 1_796_000_000_000), publicKey));
});
