import assert from "node:assert/strict";
import { test } from "node:test";
import { inspect } from "node:util";
import { hpkeOpen, hpkeSeal } from "../src/crypto/hpke.js";
import { wrapInfo } from "../src/management/sealing.js";
import { ManagementKey, ReceiverKey, WebhookManagementClient, type AgentWrap, type ManagementKeys } from "../src/index.js";
import { fakeFetch, ORIGIN } from "./fakeFetch.js";

// Keys, groups and secrets here are made up.
const KEY = "vsm_00000000000000000000000000000001_Zcanaryq8Zcanaryq8Zcanaryq8Zcanaryq8ZcanarA";
const SECRET = "vsw_00000000000000000000000000000002_Ycanaryq8Ycanaryq8Ycanaryq8Ycanaryq8YcanarA";
const b64 = (bytes: Uint8Array) => Buffer.from(bytes).toString("base64");
const agent = ReceiverKey.generate();
const receiver = ReceiverKey.generate();
const groupKeys = new Map([["activity", crypto.getRandomValues(new Uint8Array(32))], ["vitals", crypto.getRandomValues(new Uint8Array(32))]]);
const bare: ManagementKeys = { userId: crypto.randomUUID(), credentialId: crypto.randomUUID(), keyEpoch: 1, groups: [], awaitsPhone: false };
const keys: ManagementKeys = {
  ...bare,
  groups: [...groupKeys].map(([group, key]) => {
    const wrap: AgentWrap = { wrapId: crypto.randomUUID(), group, groupEpoch: 1, enc: null, ciphertext: null };
    const { enc, ciphertext } = hpkeSeal(Buffer.from(agent.publicKey, "base64"), wrapInfo(bare, wrap.wrapId, bare.credentialId, wrap), key);
    return { ...wrap, enc: b64(enc), ciphertext: b64(ciphertext) };
  }),
};

function manager(webhookId = crypto.randomUUID(), held: ManagementKeys = keys) {
  const fake = fakeFetch(({ method, url }) =>
    method === "GET" ? { status: 200, body: JSON.stringify(held) }
      : /\/webhooks(\/[^/]+\/rotate)?$/.test(url.pathname)
        ? { status: 200, body: JSON.stringify({ id: webhookId, secret: SECRET, expiresAt: null, awaitsPhone: held.awaitsPhone }) }
        : { status: 204 });
  return { m: new WebhookManagementClient(ORIGIN, ManagementKey.parse(KEY), agent, { fetch: fake.fetch, sleep: fake.sleep }), ...fake };
}

test("create locks only the chosen groups to the receiver", async () => {
  const id = crypto.randomUUID();
  const { m, requests } = manager(id);
  const created = await m.create({ name: "Synthetic hook", url: "https://hooks.example.test/in", receiverPublicKey: receiver.publicKey, groups: ["activity"] });
  const body = JSON.parse(requests[1]?.body ?? "{}");
  assert.equal(body.wraps.length, 1);
  const wrap = body.wraps[0];
  const opened = hpkeOpen(Buffer.from(receiver.exportPrivateKey(), "base64"), Buffer.from(wrap.enc, "base64"), wrapInfo(keys, wrap.wrapId, body.credentialId, wrap), Buffer.from(wrap.ciphertext, "base64"));
  assert.deepEqual(opened, groupKeys.get("activity"));
  assert.equal(body.expiresInDays, null);
  assert.equal(created.id, id);
  assert.equal(created.secret.reveal(), SECRET);
  assert.ok(!inspect(created).includes("Ycanaryq8") && !JSON.stringify(created).includes("Ycanaryq8"));
  assert.ok(!inspect(ManagementKey.parse(KEY)).includes("Zcanaryq8"));
});

test("when the phone holds the keys, the webhook is made without wraps and waits for it", async () => {
  const { m, requests } = manager(crypto.randomUUID(), { ...bare, awaitsPhone: true });
  const created = await m.create({ name: "Synthetic hook", url: "https://hooks.example.test/in", receiverPublicKey: receiver.publicKey, groups: ["sleep"] });
  const body = JSON.parse(requests[1]?.body ?? "{}");
  assert.deepEqual(body.wraps, []);
  assert.ok(body.credentialId);
  assert.equal(created.awaitsPhone, true);
});

test("a group the key does not hold is refused before anything is sent", async () => {
  const { m, requests } = manager();
  await assert.rejects(m.create({ name: "x", url: "https://hooks.example.test/in", receiverPublicKey: receiver.publicKey, groups: ["sleep"] }), RangeError);
  assert.equal(requests.length, 1);
});

test("actions go to their paths, with the management key", async () => {
  const id = crypto.randomUUID();
  const delivery = crypto.randomUUID();
  const { m, requests } = manager();
  await m.pause(id);
  await m.resume(id);
  await m.ping(id);
  await m.delete(id);
  await m.redeliver(id, delivery);
  assert.deepEqual(requests.map((r) => `${r.method} ${r.url.pathname}`), [
    `POST /api/v1/webhooks/${id}/pause`, `POST /api/v1/webhooks/${id}/resume`, `POST /api/v1/webhooks/${id}/ping`,
    `DELETE /api/v1/webhooks/${id}`, `POST /api/v1/webhooks/${id}/deliveries/${delivery}/redeliver`,
  ]);
  assert.ok(requests.every((r) => r.authorization === `Bearer ${KEY}`));
});
