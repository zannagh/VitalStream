import assert from "node:assert/strict";
import { test } from "node:test";
import { canon } from "../src/crypto/canon.js";
import { hpkeOpen, hpkeSeal } from "../src/crypto/hpke.js";
import { commitTag, openDataKey } from "../src/crypto/keyRing.js";
import { uuidBytes } from "../src/crypto/bytes.js";
import { hex, load, type Json } from "./vectors.js";

const rfc = load("rfc9180/x25519-sha256-chacha20poly1305-base.json");
const dataKey = load("vs1/data-key.json");

test("canon: every case encodes to the vector bytes", () => {
  for (const vector of load("vs1/canon.json").cases) {
    const fields = vector.fields.map((field: Json) => {
      const [kind, value] = Object.entries(field)[0] as [string, string];
      return kind === "utf8" ? value : kind === "hex" ? hex(value) : kind === "uuid" ? uuidBytes(value) : BigInt(value);
    });
    assert.equal(Buffer.from(canon(...fields)).toString("hex"), vector.encoded, vector.name);
  }
});

test("hpke: sealing with the vector's ephemeral key gives the vector's ciphertext, and it opens", () => {
  const first = rfc.encryptions[0];
  const sealed = hpkeSeal(hex(rfc.pkRm), hex(rfc.info), hex(first.pt), hex(first.aad), hex(rfc.skEm));
  assert.deepEqual(sealed.enc, hex(rfc.enc));
  assert.deepEqual(sealed.ciphertext, hex(first.ct));
  assert.deepEqual(hpkeOpen(hex(rfc.skRm), hex(rfc.enc), hex(rfc.info), hex(first.ct), hex(first.aad)), hex(first.pt));
  assert.throws(() => hpkeOpen(hex(rfc.skRm), hex(rfc.enc), new Uint8Array([...hex(rfc.info), 0]), hex(first.ct), hex(first.aad)));
});

test("hpke: a fresh ephemeral key round-trips", () => {
  const sealed = hpkeSeal(hex(rfc.pkRm), new Uint8Array([1, 2]), new Uint8Array([3, 4, 5]));
  assert.notDeepEqual(sealed.enc, hex(rfc.enc));
  assert.deepEqual(hpkeOpen(hex(rfc.skRm), sealed.enc, new Uint8Array([1, 2]), sealed.ciphertext), new Uint8Array([3, 4, 5]));
});

const sealedDataKey = (tag = dataKey.commit_tag) => ({
  id: "00000000-0000-4000-8000-0000000000d1",
  group: dataKey.context.group,
  groupEpoch: Number(dataKey.context.group_epoch),
  enc: Buffer.from(hex(dataKey.enc)).toString("base64"),
  wrapped: Buffer.from(hex(dataKey.wrapped_key)).toString("base64"),
  commitTag: Buffer.from(hex(tag)).toString("base64"),
});

test("data key: opens with the group key and carries the commit tag", () => {
  const opened = openDataKey(sealedDataKey(), dataKey.context.user_id, hex(dataKey.group_private_key));
  assert.ok(opened);
  assert.deepEqual(opened.key, hex(dataKey.data_key));
  assert.deepEqual(commitTag(opened.key), hex(dataKey.commit_tag));
  const sealed = hpkeSeal(hex(dataKey.group_public_key), hex(dataKey.info), hex(dataKey.data_key), undefined, hex(dataKey.ephemeral_private_key));
  assert.deepEqual(sealed.ciphertext, hex(dataKey.wrapped_key));
});

test("data key: a wrong commit tag refuses it", () => {
  const tag = hex(dataKey.commit_tag);
  tag[0] = (tag[0] ?? 0) ^ 1;
  assert.equal(openDataKey(sealedDataKey(Buffer.from(tag).toString("hex")), dataKey.context.user_id, hex(dataKey.group_private_key)), null);
});

test("hpke: a low-order or wrong-length enc does not open", () => {
  const first = rfc.encryptions[0];
  for (const enc of [new Uint8Array(32), Uint8Array.from([1, ...new Uint8Array(31)]), hex(rfc.enc).subarray(0, 31), new Uint8Array([...hex(rfc.enc), 0])]) {
    assert.throws(() => hpkeOpen(hex(rfc.skRm), enc, hex(rfc.info), hex(first.ct), hex(first.aad)));
  }
});
