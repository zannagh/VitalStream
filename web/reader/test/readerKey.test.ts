import assert from "node:assert/strict";
import { test } from "node:test";
import { hpkeSeal } from "../../../clients/typescript/src/crypto/hpke.js";
import { openKey } from "../src/keptKey.js";
import { generateReaderKey, openSealed } from "../src/readerKey.js";
import { forgetGrant, IndexedDbReaderStore } from "../src/readerStore.js";
import { FakeIndexedDb } from "./fakeIndexedDb.js";
import { account, subtle, USER } from "./fixtures.js";

test("reader key: WebCrypto keeps the private key, and HPKE opens with deriveBits", async () => {
  const pair = await generateReaderKey(subtle);
  assert.equal(pair.privateKey.extractable, false);
  await assert.rejects(subtle.exportKey("pkcs8", pair.privateKey));
  const sealed = hpkeSeal(pair.publicKey, new Uint8Array([1, 2]), new Uint8Array([3, 4, 5]));
  assert.deepEqual(await openSealed(subtle, pair, sealed.enc, new Uint8Array([1, 2]), sealed.ciphertext), new Uint8Array([3, 4, 5]));
  await assert.rejects(openSealed(subtle, pair, sealed.enc, new Uint8Array([1]), sealed.ciphertext));
  const smallOrder = new Uint8Array(32);
  smallOrder[0] = 1;
  await assert.rejects(openSealed(subtle, pair, smallOrder, new Uint8Array(), sealed.ciphertext));
});

test("reader store: the keys come back from IndexedDB as CryptoKeys that still cannot be exported, and still work", async () => {
  const store = new IndexedDbReaderStore(new FakeIndexedDb() as unknown as IDBFactory);
  const pair = await generateReaderKey(subtle);
  const authKey = await subtle.generateKey({ name: "HMAC", hash: "SHA-256" }, false, ["sign"]) as CryptoKey;
  await store.save({ userId: USER, requestId: crypto.randomUUID(), privateKey: pair.privateKey, publicKey: pair.publicKey, authKey });

  const loaded = await store.load(USER);
  assert.ok(loaded);
  const privateKey = await openKey(subtle, loaded.privateKey, USER, loaded.requestId);
  assert.equal(privateKey.extractable, false);
  assert.equal(loaded.authKey.extractable, false);
  await assert.rejects(subtle.exportKey("pkcs8", privateKey));
  await assert.rejects(subtle.exportKey("raw", loaded.authKey));
  const sealed = hpkeSeal(pair.publicKey, new Uint8Array(), new Uint8Array([9]));
  assert.deepEqual(await openSealed(subtle, { ...loaded, privateKey }, sealed.enc, new Uint8Array(), sealed.ciphertext), new Uint8Array([9]));

  await store.clear(USER);
  assert.equal(await store.load(USER), null);
});

test("reader store: two accounts in one browser profile keep apart, and clearAll forgets both", async () => {
  const store = new IndexedDbReaderStore(new FakeIndexedDb() as unknown as IDBFactory);
  const other = "00000000-0000-4000-8000-000000000002";
  const reader = async (userId: string) => {
    const pair = await generateReaderKey(subtle);
    const authKey = await subtle.generateKey({ name: "HMAC", hash: "SHA-256" }, false, ["sign"]) as CryptoKey;
    return { userId, requestId: crypto.randomUUID(), privateKey: pair.privateKey, publicKey: pair.publicKey, authKey };
  };
  const [a, b] = [await reader(USER), await reader(other)];
  await store.save(a);
  await store.save(b);

  assert.deepEqual((await store.load(USER))?.publicKey, a.publicKey);
  assert.deepEqual((await store.load(other))?.publicKey, b.publicKey);
  await store.clear(USER);
  assert.equal(await store.load(USER), null);
  assert.deepEqual((await store.load(other))?.publicKey, b.publicKey);
  await store.clearAll();
  assert.equal(await store.load(other), null);
});

test("reader store: replacement retains the pin and refuses writes based on the old reader", async () => {
  const store = new IndexedDbReaderStore(new FakeIndexedDb() as unknown as IDBFactory);
  const first = (await account()).stored;
  const next = (await account()).stored;
  const identityPin = crypto.getRandomValues(new Uint8Array(32));
  assert.equal(await store.replace(USER, null, first), true);
  assert.equal(await store.replace(USER, first, { ...first, identityPin }), true);
  assert.equal(await store.replace(USER, first, null), false);
  assert.equal(await forgetGrant(store, USER, first.grantId!), true);
  assert.equal(await store.load(USER), null);
  assert.equal(await store.replace(USER, null, next), true);
  assert.deepEqual((await store.load(USER))?.identityPin, identityPin);
  assert.equal(await forgetGrant(store, USER, first.grantId!), false);
  assert.equal((await store.load(USER))?.requestId, next.requestId);
});
