// An approval the phone's Swift code made (vs1/browser-approval-roundtrip.json), opened by the code the Worker runs. The
// keys in the file are made up for it.
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";
import { x25519 } from "@noble/curves/ed25519.js";
import { equalConstantTime, toBase64, uuidBytes } from "../../../clients/typescript/src/crypto/bytes.js";
import { canon } from "../../../clients/typescript/src/crypto/canon.js";
import { verifyBrowserGrant } from "../../../clients/typescript/src/grants/browserGrant.js";
import { grantHash, readPhoneManifest } from "../../../clients/typescript/src/grants/phoneManifest.js";
import type { FromWorker } from "../src/protocol.js";
import { openSealed } from "../src/readerKey.js";
import type { OpenedReader } from "../src/readerSession.js";
import { MemoryReaderStore } from "../src/readerStore.js";
import { WorkerHost } from "../src/workerHost.js";
import { type Account, page, subtle } from "./fixtures.js";

interface Wrap { wrap_id: string; group: string; group_epoch: string; enc: string; ciphertext: string }
interface GroupKey { group: string; group_epoch: string; private_key: string; public_key: string }

const file = JSON.parse(readFileSync(new URL("../../../test/vectors/vs1/browser-approval-roundtrip.json", import.meta.url), "utf8"));
const hex = (text: string) => new Uint8Array(Buffer.from(text, "hex"));
const [signedGrant, signedManifest, identity] = [hex(file.grant), hex(file.manifest), hex(file.identity_public_key)];
const [wraps, groupKeys] = [file.wraps as Wrap[], file.group_private_keys as GroupKey[]];
const now = Number(file.now_ms);
const OTHER_ACCOUNT = "00000000-0000-4000-8000-000000000002";

const checked = () => verifyBrowserGrant(signedGrant, file.user_id, identity, now);

// The browser's key as WebCrypto holds it in production: usable, not exportable.
async function importKey(secret: Uint8Array): Promise<CryptoKey> {
  const url = (bytes: Uint8Array) => Buffer.from(bytes).toString("base64url");
  const jwk = { kty: "OKP", crv: "X25519", d: url(secret), x: url(x25519.getPublicKey(secret)) };
  return subtle.importKey("jwk", jwk, { name: "X25519" }, false, ["deriveBits"]);
}

async function storedReader(changes: Partial<OpenedReader> = {}): Promise<OpenedReader> {
  const authKey = (await subtle.generateKey({ name: "HMAC", hash: "SHA-256" }, false, ["sign"])) as CryptoKey;
  return {
    userId: file.user_id, requestId: file.request_id, grantId: checked().grantId, publicKey: hex(file.browser_public_key),
    privateKey: await importKey(hex(file.browser_private_key)), authKey, ...changes,
  };
}

// Opens the phone's grant and manifest in the Worker's host; the answer is the Worker's.
async function openHost(stored: OpenedReader) {
  const store = new MemoryReaderStore();
  await store.save(stored);
  const posted: FromWorker[] = [];
  const host = new WorkerHost({
    subtle, store, now: () => now, post: (message) => posted.push(message), setTimer: () => 0, clearTimer: () => undefined, close: () => undefined,
  });
  await host.handle({ id: 1, op: "open", userId: stored.userId, grant: signedGrant, manifest: signedManifest });
  return { host, store, posted, opened: posted.at(-1) };
}

// One record of each group, sealed to the group key the file expects, with the given wraps: a record opens only if the
// Worker took exactly that group's private key from its wrap.
async function readGroups(host: WorkerHost, posted: FromWorker[], stored: OpenedReader, sent: Wrap[]) {
  const groups = new Map(groupKeys.map((k) => [k.group, { epoch: Number(k.group_epoch), key: hex(k.private_key) }]));
  const sealer: Account = { identity, groups, stored, grant: signedGrant, manifest: signedManifest };
  const statuses: string[] = [];
  for (const { group } of groupKeys) {
    const sealed = page(sealer, group, ['{"value":1}']);
    const keys = { ...sealed.keys, groups: sent.map((w) => ({
      wrapId: w.wrap_id, group: w.group, groupEpoch: Number(w.group_epoch), enc: toBase64(hex(w.enc)), ciphertext: toBase64(hex(w.ciphertext)),
    })) };
    await host.handle({ id: 2, op: "page", page: { ...sealed, keys } });
    const answer = posted.at(-1);
    assert.ok(answer && "ok" in answer && answer.ok);
    statuses.push(String(answer.records[0]?.status));
  }
  return statuses;
}

test("roundtrip: the phone's grant and manifest verify under the identity key, and the manifest lists the grant", () => {
  const grant = checked();
  const manifest = readPhoneManifest(signedManifest);
  assert.deepEqual([manifest.userId, manifest.identityPublicKey], [file.user_id, identity]);
  assert.deepEqual([grant.requestId, grant.receiverPublicKey], [file.request_id, hex(file.browser_public_key)]);
  assert.equal(manifest.grants.filter((g) => g.grantId === grant.grantId && equalConstantTime(g.hash, grantHash(signedGrant))).length, 1);
  const listed = groupKeys.map((k) => ({ group: k.group, groupEpoch: Number(k.group_epoch), publicKey: hex(k.public_key) }));
  assert.deepEqual(manifest.groups.map(({ group, groupEpoch, publicKey }) => ({ group, groupEpoch, publicKey })), listed);
});

test("roundtrip: the browser's key opens both wraps to the expected group keys, and the Worker reads both groups with them", async () => {
  const stored = await storedReader();
  const grant = checked();
  for (const [i, wrap] of wraps.entries()) {
    const info = canon("VS1", "receiver-wrap", uuidBytes(file.user_id), uuidBytes(wrap.wrap_id), uuidBytes(grant.grantId),
      grant.keyEpoch, wrap.group, Number(wrap.group_epoch));
    assert.deepEqual(await openSealed(subtle, stored, hex(wrap.enc), info, hex(wrap.ciphertext)), hex(groupKeys[i]!.private_key), wrap.group);
  }

  const { host, store, posted, opened } = await openHost(stored);
  assert.ok(opened && "ok" in opened && opened.ok);
  assert.deepEqual(opened.groups, groupKeys.map((k) => k.group));
  assert.deepEqual((await store.load(file.user_id))?.identityPin, identity);
  assert.deepEqual(await readGroups(host, posted, stored, wraps), ["opened", "opened"]);
});

test("roundtrip: another browser's key is refused, by the grant and by the wraps", async () => {
  const secret = new Uint8Array(32).fill(7);
  const other = { privateKey: await importKey(secret), publicKey: x25519.getPublicKey(secret) };
  assert.deepEqual((await openHost(await storedReader(other))).opened, { id: 1, ok: false, error: "GrantMismatchError" });

  // A browser that only claims the approved public key gets past the grant and opens no wrap.
  const claimed = await storedReader({ privateKey: other.privateKey });
  const { host, posted, opened } = await openHost(claimed);
  assert.ok(opened && "ok" in opened && opened.ok);
  assert.ok((await readGroups(host, posted, claimed, wraps)).every((status) => status !== "opened"));
});

test("roundtrip: another account id is refused", async () => {
  const { opened } = await openHost(await storedReader({ userId: OTHER_ACCOUNT }));
  assert.deepEqual(opened, { id: 1, ok: false, error: "GrantMismatchError" });
  assert.throws(() => verifyBrowserGrant(signedGrant, OTHER_ACCOUNT, identity, now));
});

test("roundtrip: wraps swapped between the two groups open nothing", async () => {
  const [a, b] = wraps as [Wrap, Wrap];
  const swaps = [
    [{ ...a, group: b.group }, { ...b, group: a.group }],
    [{ ...a, enc: b.enc, ciphertext: b.ciphertext }, { ...b, enc: a.enc, ciphertext: a.ciphertext }],
  ];
  for (const swapped of swaps) {
    const stored = await storedReader();
    const { host, posted } = await openHost(stored);
    assert.ok((await readGroups(host, posted, stored, swapped)).every((status) => status !== "opened"));
  }
});
