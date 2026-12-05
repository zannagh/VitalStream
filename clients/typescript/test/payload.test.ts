import assert from "node:assert/strict";
import { test } from "node:test";
import { canon } from "../src/crypto/canon.js";
import { uuidBytes } from "../src/crypto/bytes.js";
import { aeadOpen, hpkeSeal } from "../src/crypto/hpke.js";
import { commitTag, openDataKey } from "../src/crypto/keyRing.js";
import { openSamplePayload } from "../src/crypto/samplePayload.js";
import { sealRecord, USER, VITALS, dataKeyVector } from "./seal.js";
import { hex, load, utf8 } from "./vectors.js";

const vector = load("vs1/sample-payload.json");

for (const c of vector.cases) {
  test(`sample payload: ${c.name} (${c.expect})`, () => {
    const sealed = hex(c.sealed);
    const key = { group: vector.context.group, key: hex(vector.data_key), commitTag: hex(vector.data_key_commit_tag) };
    const record = {
      change: "stored", seq: 1, uuid: c.aad.sample_uuid, type: c.aad.type, group: key.group,
      startUs: Number(c.aad.start_us), endUs: Number(c.aad.end_us), sourceId: c.aad.source_id,
      payloadVersion: Number(c.aad.payload_version), dataKeyId: crypto.randomUUID(),
      nonce: Buffer.from(sealed.subarray(0, 12)).toString("base64"), ciphertext: Buffer.from(sealed.subarray(12)).toString("base64"),
    };
    const payload = openSamplePayload(key, c.aad.user_id, record);
    if (c.expect === "ok") assert.equal(utf8(payload), c.payload_utf8);
    else assert.equal(payload, null);
  });
}

test("a type of another group is refused though its seal verifies", () => {
  const record = sealRecord(VITALS, USER, "HKCategoryTypeIdentifierSleepAnalysis", new Uint8Array([123, 125]));
  const aad = canon("VS1", "sample", uuidBytes(USER), "vitals", uuidBytes(record.uuid), record.type, 0, 500, uuidBytes(record.sourceId), 1, VITALS.commitTag);
  assert.ok(aeadOpen(VITALS.key, new Uint8Array(12), Buffer.from(record.ciphertext, "base64"), aad).length > 0);
  assert.equal(openSamplePayload(VITALS, USER, record), null);
});

test("an unknown type opens, bound to the group of its seal", () => {
  const record = sealRecord(VITALS, USER, "VitalStreamTypeOfTomorrow", new TextEncoder().encode('{"v":1}'));
  assert.equal(utf8(openSamplePayload(VITALS, USER, record)), '{"v":1}');
  assert.equal(openSamplePayload(VITALS, USER, { ...record, group: "activity" }), null);
});

test("another account does not open", () => {
  const record = sealRecord(VITALS, USER, "HKQuantityTypeIdentifierHeartRate", new Uint8Array([1]));
  assert.equal(openSamplePayload(VITALS, crypto.randomUUID(), record), null);
});

test("a data key that is not 32 bytes is refused before its commit tag", () => {
  const short = new Uint8Array(16);
  const info = canon("VS1", "dek", uuidBytes(USER), "vitals", 1);
  const { enc, ciphertext } = hpkeSeal(hex(dataKeyVector.group_public_key), info, short);
  const sealed = { id: crypto.randomUUID(), group: "vitals", groupEpoch: 1, enc: b64(enc), wrapped: b64(ciphertext), commitTag: b64(commitTag(short)) };
  assert.equal(openDataKey(sealed, USER, hex(dataKeyVector.group_private_key)), null);
});

const b64 = (bytes: Uint8Array) => Buffer.from(bytes).toString("base64");
