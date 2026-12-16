import assert from "node:assert/strict";
import { test } from "node:test";
import { inspect } from "node:util";
import { ManagementKey, ReceiverKey, WebhookManagementClient, type ManagementKeys } from "../src/index.js";
import { fakeFetch, ORIGIN } from "./fakeFetch.js";

// Keys, groups and secrets here are made up.
const KEY = "vsm_00000000000000000000000000000001_Zcanaryq8Zcanaryq8Zcanaryq8Zcanaryq8ZcanarA";
const SECRET = "vsw_00000000000000000000000000000002_Ycanaryq8Ycanaryq8Ycanaryq8Ycanaryq8YcanarA";
const agent = ReceiverKey.generate();
const receiver = ReceiverKey.generate();
const keys: ManagementKeys = { userId: crypto.randomUUID(), credentialId: crypto.randomUUID(), keyEpoch: 1, groups: [], awaitsPhone: true };

function manager(webhookId = crypto.randomUUID(), held: ManagementKeys = keys) {
  const fake = fakeFetch(({ method, url }) =>
    method === "GET" ? { status: 200, body: JSON.stringify(held) }
      : /\/webhooks$/.test(url.pathname)
        ? { status: 200, body: JSON.stringify({ id: webhookId, secret: SECRET, expiresAt: null, awaitsPhone: held.awaitsPhone }) }
        : { status: 204 });
  return { m: new WebhookManagementClient(ORIGIN, ManagementKey.parse(KEY), agent, { fetch: fake.fetch, sleep: fake.sleep }), ...fake };
}

test("create makes the webhook without wraps, and it waits for the phone", async () => {
  const id = crypto.randomUUID();
  const { m, requests } = manager(id);
  const created = await m.create({ name: "Synthetic hook", url: "https://hooks.example.test/in", receiverPublicKey: receiver.publicKey, groups: ["sleep"] });
  const body = JSON.parse(requests[1]?.body ?? "{}");
  assert.deepEqual(body.wraps, []);
  assert.ok(body.credentialId);
  assert.equal(body.expiresInDays, null);
  assert.equal(created.awaitsPhone, true);
  assert.equal(created.id, id);
  assert.equal(created.secret.reveal(), SECRET);
  assert.ok(!inspect(created).includes("Ycanaryq8") && !JSON.stringify(created).includes("Ycanaryq8"));
  assert.ok(!inspect(ManagementKey.parse(KEY)).includes("Zcanaryq8"));
});

test("a server that does not say the phone holds the keys gets nothing sent", async () => {
  const { m, requests } = manager(crypto.randomUUID(), { ...keys, awaitsPhone: false });
  await assert.rejects(m.create({ name: "x", url: "https://hooks.example.test/in", receiverPublicKey: receiver.publicKey, groups: ["sleep"] }), Error);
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
