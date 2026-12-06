import assert from "node:assert/strict";
import { test } from "node:test";
import { ed25519 } from "@noble/curves/ed25519.js";
import { FormatError } from "../src/crypto/bytes.js";
import { readPhoneManifest } from "../src/grants/phoneManifest.js";
import { hex, load, type Json } from "./vectors.js";

const vector = load("vs1/phone-manifest.json");

test("phone manifest: every manifest of the vector reads back as described", () => {
  for (const entry of vector.manifests) {
    const manifest = readPhoneManifest(hex(entry.signed));
    assert.equal(manifest.userId, entry.user_id, entry.name);
    assert.equal(manifest.keyEpoch, Number(entry.key_epoch), entry.name);
    assert.equal(manifest.counter, Number(entry.counter), entry.name);
    assert.equal(manifest.signedAtMs, Number(entry.signed_at_ms), entry.name);
    assert.deepEqual(manifest.identityPublicKey, ed25519.getPublicKey(hex(entry.identity_seed)), entry.name);
    assert.deepEqual(manifest.groups, entry.groups.map((g: Json) => ({ group: g.group, groupEpoch: Number(g.group_epoch), publicKey: hex(g.public_key) })), entry.name);
    assert.deepEqual(manifest.grants, entry.grants.map((g: Json) => ({ grantId: g.grant_id, hash: hex(g.hash) })), entry.name);
  }
});

test("phone manifest: a changed byte, a cut signature or a trailing field is refused", () => {
  const signed = hex(vector.manifests[0].signed);
  const flipped = signed.slice();
  flipped[40] = (flipped[40] ?? 0) ^ 1;
  for (const bad of [flipped, signed.slice(0, -1), new Uint8Array([...signed, 0, 0])]) {
    assert.throws(() => readPhoneManifest(bad), FormatError);
  }
});
