import assert from "node:assert/strict";
import { test } from "node:test";
import { GrantRefusedError, MAX_AHEAD_MS, MAX_EPOCH, MAX_LIFETIME_MS, verifyBrowserGrant } from "../src/grants/browserGrant.js";
import { hex, load, type Json } from "./vectors.js";

const vector = load("vs1/browser-grant.json");
const identity = hex(vector.identity_public_key);

test("browser grant: the limits are the published ones", () => {
  assert.equal(MAX_LIFETIME_MS, Number(vector.max_lifetime_ms));
  assert.equal(MAX_AHEAD_MS, Number(vector.max_ahead_ms));
  assert.equal(BigInt(MAX_EPOCH), BigInt(vector.max_epoch));
});

test("browser grant: every accepted entry verifies and reads back as published", () => {
  for (const entry of vector.accepted) {
    const grant = verifyBrowserGrant(hex(entry.signed), vector.user_id, identity, Number(entry.now_ms));
    const expected = entry.grant;
    assert.equal(grant.userId, vector.user_id, entry.name);
    assert.equal(grant.grantId, expected.grant_id, entry.name);
    assert.equal(grant.keyEpoch, Number(expected.key_epoch), entry.name);
    assert.deepEqual(grant.receiverPublicKey, hex(expected.receiver_public_key), entry.name);
    assert.deepEqual(grant.groups, expected.groups.map((g: Json) => ({ group: g.group, groupEpoch: Number(g.group_epoch) })), entry.name);
    assert.equal(grant.requestId, expected.request_id, entry.name);
    assert.equal(grant.issuedAtMs, Number(expected.issued_at_ms), entry.name);
    assert.equal(grant.expiresAtMs, Number(expected.expires_at_ms), entry.name);
  }
});

test("browser grant: every refused entry fails with its reason", () => {
  for (const entry of vector.refused) {
    assert.throws(
      () => verifyBrowserGrant(hex(entry.signed), entry.user_id, identity, Number(entry.now_ms)),
      (error: unknown) => error instanceof GrantRefusedError && error.reason === entry.reason,
      entry.name,
    );
  }
});

test("browser grant: the account id is compared in any letter case", () => {
  const entry = vector.accepted[0];
  const grant = verifyBrowserGrant(hex(entry.signed), vector.user_id.toUpperCase(), identity, Number(entry.now_ms));
  assert.equal(grant.grantId, entry.grant.grant_id);
});

test("browser grant: a clock that is not a whole number of milliseconds is refused", () => {
  const entry = vector.accepted[0];
  for (const now of [Number(entry.now_ms) + 0.5, Number.NaN, Number.POSITIVE_INFINITY]) {
    assert.throws(
      () => verifyBrowserGrant(hex(entry.signed), vector.user_id, identity, now),
      (error: unknown) => error instanceof GrantRefusedError && error.reason === "malformed",
    );
  }
});
