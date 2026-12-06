import assert from "node:assert/strict";
import { test } from "node:test";
import { ReaderSession, GrantMismatchError } from "../src/readerSession.js";
import { account, NOW, page, signGrant, signManifest, subtle } from "./fixtures.js";

const text = (payload: Uint8Array | null) => new TextDecoder().decode(payload ?? new Uint8Array());

test("session: a granted group opens with the browser's own key, checked against the manifest", async () => {
  const a = await account();
  const session = ReaderSession.open(subtle, a.stored, a.grant, a.manifest, NOW);
  const opened = await session.openPage(page(a, "activity", ['{"v":1}', '{"v":2}']));
  assert.deepEqual(opened.map((r) => r.status), ["opened", "opened"]);
  assert.deepEqual(opened.map((r) => text(r.payload)), ['{"v":1}', '{"v":2}']);
  session.wipe();
  assert.deepEqual((await session.openPage(page(a, "vitals", ["{}"]))).map((r) => r.status), ["refused"]);
});

test("session: a group not granted, a key the manifest does not list, or another grant's keys open nothing", async () => {
  const a = await account();
  const session = ReaderSession.open(subtle, a.stored, a.grant, a.manifest, NOW);
  assert.deepEqual((await session.openPage(page(a, "vitals", ["{}"]))).map((r) => r.status), ["refused"]);
  assert.deepEqual((await session.openPage(page(a, "activity", ["{}"], crypto.getRandomValues(new Uint8Array(32))))).map((r) => r.status), ["refused"]);
  assert.deepEqual((await session.openPage(page(a, "activity", ["{}"], undefined, crypto.randomUUID()))).map((r) => r.status), ["refused"]);
});

test("session: another identity key, a grant for another key, or a grant the manifest does not list is refused", async () => {
  const a = await account();
  const b = await account();
  assert.throws(() => ReaderSession.open(subtle, { ...a.stored, identityPin: crypto.getRandomValues(new Uint8Array(32)) }, a.grant, a.manifest, NOW), GrantMismatchError);
  const forOther = signGrant(a.identity, a.stored, ["activity"], b.stored.publicKey);
  assert.throws(() => ReaderSession.open(subtle, a.stored, forOther, signManifest(a.identity, a.groups, [[a.stored.grantId ?? "", new Uint8Array(32)]]), NOW));
  assert.throws(() => ReaderSession.open(subtle, a.stored, a.grant, signManifest(a.identity, a.groups, []), NOW), GrantMismatchError);
  assert.throws(() => ReaderSession.open(subtle, a.stored, a.grant, b.manifest, NOW));
});
