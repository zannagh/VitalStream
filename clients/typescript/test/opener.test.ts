import assert from "node:assert/strict";
import { test } from "node:test";
import { ReceiverKey, SealedRecordOpener, WrongPrivateKeyError } from "../src/index.js";
import { apiVector, pages, utf8, type Page } from "./vectors.js";

const key = ReceiverKey.parse(apiVector.privateKey);
const first = pages()[0] as Page;
const opener = (userId?: string) => new SealedRecordOpener(key, first.keys.credentialId, userId);
const statuses = (records: { status: string }[]) => records.map((r) => r.status);

test("both pages open to the vector's payloads, in order", () => {
  const o = opener();
  const opened = pages().flatMap((page) => o.open(page.keys, page.records));
  assert.deepEqual(statuses(opened), opened.map(() => "opened"));
  assert.deepEqual(opened.map((r) => utf8(r.payload)), apiVector.payloads);
});

test("another private key opens nothing", () => {
  assert.throws(() => new SealedRecordOpener(ReceiverKey.generate(), first.keys.credentialId).open(first.keys, first.records), WrongPrivateKeyError);
});

test("a changed field or another group refuses that record, the others still open", () => {
  const records = [{ ...first.records[0], endUs: first.records[0].endUs + 1 }, first.records[1], { ...first.records[0], group: "vitals" }];
  assert.deepEqual(statuses(opener().open(first.keys, records)), ["refused", "opened", "refused"]);
});

test("deleted and ciphertextless records come back without payload", () => {
  const opened = opener().open(first.keys, [{ ...first.records[0], change: "deleted" }, { ...first.records[1], ciphertext: undefined }]);
  assert.deepEqual(statuses(opened), ["deleted", "unavailable"]);
  assert.ok(opened.every((r) => r.payload === null));
});

test("missing fields refuse the record, not the page", () => {
  const broken = [{ ...first.records[0], type: undefined }, null, { ...first.records[0], change: 7 }, "text", first.records[1]];
  assert.deepEqual(statuses(opener().open(first.keys, broken)), ["refused", "refused", "refused", "refused", "opened"]);
  assert.deepEqual(statuses(opener().open({ ...first.keys, groups: null, dataKeys: "x" }, first.records)), ["refused", "refused"]);
  assert.deepEqual(statuses(opener().open(null, first.records)), ["refused", "refused"]);
});

test("keys of another credential refuse every stored record", () => {
  const other = new SealedRecordOpener(key, crypto.randomUUID());
  assert.deepEqual(statuses(other.open(first.keys, first.records)), ["refused", "refused"]);
});

test("keys of another account are refused, given or pinned from the first page whose key opens", () => {
  const pinned = opener();
  assert.deepEqual(statuses(pinned.open({ ...first.keys, userId: crypto.randomUUID(), groups: [] }, first.records)), ["refused", "refused"]);
  assert.equal(pinned.userId, null);
  pinned.open(first.keys, first.records);
  assert.equal(pinned.userId, first.keys.userId);
  assert.deepEqual(statuses(pinned.open({ ...first.keys, userId: crypto.randomUUID() }, first.records)), ["refused", "refused"]);
  assert.deepEqual(statuses(opener(crypto.randomUUID()).open(first.keys, first.records)), ["refused", "refused"]);
});

test("a group key with a low-order or wrong-length enc is refused, the page is not", () => {
  const groups = first.keys.groups.map((g: { enc: string }) => ({ ...g, enc: Buffer.alloc(32).toString("base64") }));
  assert.throws(() => opener().open({ ...first.keys, groups }, first.records), WrongPrivateKeyError);
  const mixed = [...first.keys.groups, { ...first.keys.groups[0], enc: Buffer.alloc(31).toString("base64") }];
  assert.deepEqual(statuses(opener().open({ ...first.keys, groups: mixed }, first.records)), ["opened", "opened"]);
});
