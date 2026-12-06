import assert from "node:assert/strict";
import { test } from "node:test";
import { webcrypto } from "node:crypto";
import { deriveReaderAuthKey, MAX_SKEW_MS, readerRequestMessage, signReaderRequest } from "../src/grants/readerAuth.js";
import { hex, load } from "./vectors.js";

const vector = load("vs1/reader-auth.json");
const subtle = webcrypto.subtle as unknown as SubtleCrypto;

test("reader auth: the key is derived as published and cannot be exported by default", async () => {
  const exportable = await deriveReaderAuthKey(subtle, hex(vector.secret), vector.user_id, vector.request_id, true);
  assert.deepEqual(new Uint8Array(await subtle.exportKey("raw", exportable)), hex(vector.key));
  const other = await deriveReaderAuthKey(subtle, hex(vector.secret), vector.user_id, "00000000-0000-4000-8000-0000000000c2", true);
  assert.deepEqual(new Uint8Array(await subtle.exportKey("raw", other)), hex(vector.other_request_key));
  const kept = await deriveReaderAuthKey(subtle, hex(vector.secret), vector.user_id, vector.request_id);
  assert.equal(kept.extractable, false);
  await assert.rejects(subtle.exportKey("raw", kept));
});

test("reader auth: every request has the published message and MAC", async () => {
  assert.equal(MAX_SKEW_MS, Number(vector.max_skew_ms));
  const key = await deriveReaderAuthKey(subtle, hex(vector.secret), vector.user_id, vector.request_id);
  for (const entry of vector.requests) {
    const message = readerRequestMessage(entry.method, entry.path_and_query, entry.grant_id, Number(entry.time_ms));
    assert.deepEqual(message, hex(entry.message), entry.name);
    assert.deepEqual(await signReaderRequest(subtle, key, message), hex(entry.mac), entry.name);
  }
});
