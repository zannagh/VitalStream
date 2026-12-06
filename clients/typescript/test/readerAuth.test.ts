import assert from "node:assert/strict";
import { test } from "node:test";
import { webcrypto } from "node:crypto";
import { hkdf } from "@noble/hashes/hkdf.js";
import { hmac } from "@noble/hashes/hmac.js";
import { sha256 } from "@noble/hashes/sha2.js";
import { canon } from "../src/crypto/canon.js";
import { uuidBytes } from "../src/crypto/bytes.js";
import { deriveReaderAuthKey, MAX_SKEW_MS, readerRequestMessage, signReaderRequest } from "../src/grants/readerAuth.js";
import { hex, load } from "./vectors.js";

const vector = load("vs1/reader-auth.json");
const subtle = webcrypto.subtle as unknown as SubtleCrypto;
const derive = () => deriveReaderAuthKey(subtle, hex(vector.secret), vector.user_id, vector.request_id);

test("reader auth: the published key is HKDF of the secret, and WebCrypto keeps it unexportable", async () => {
  const info = canon("VS1", "reader-auth", uuidBytes(vector.user_id), uuidBytes(vector.request_id));
  assert.deepEqual(hkdf(sha256, hex(vector.secret), undefined, info, 32), hex(vector.key));
  const key = await derive();
  assert.equal(key.extractable, false);
  await assert.rejects(subtle.exportKey("raw", key));
});

test("reader auth: the secret is overwritten, also when it has the wrong size", async () => {
  const secret = hex(vector.secret);
  await deriveReaderAuthKey(subtle, secret, vector.user_id, vector.request_id);
  assert.ok(secret.every((b) => b === 0));
  const short = new Uint8Array(31).fill(7);
  await assert.rejects(deriveReaderAuthKey(subtle, short, vector.user_id, vector.request_id));
  assert.ok(short.every((b) => b === 0));
});

test("reader auth: every request has the published message and MAC", async () => {
  assert.equal(MAX_SKEW_MS, Number(vector.max_skew_ms));
  const key = await derive();
  for (const entry of vector.requests) {
    const message = readerRequestMessage(entry.method, entry.path_and_query, entry.grant_id, Number(entry.time_ms));
    assert.deepEqual(message, hex(entry.message), entry.name);
    assert.deepEqual(await signReaderRequest(subtle, key, message), hex(entry.mac), entry.name);
  }
});

test("reader auth: no refused entry's MAC is the one for its own fields", async () => {
  const key = await derive();
  assert.ok(vector.refused.length > 0);
  for (const entry of vector.refused) {
    const message = readerRequestMessage(entry.method, entry.path_and_query, entry.grant_id, Number(entry.time_ms));
    assert.notDeepEqual(await signReaderRequest(subtle, key, message), hex(entry.mac), entry.name);
    assert.notDeepEqual(hmac(sha256, hex(vector.key), message), hex(entry.mac), entry.name);
  }
});
