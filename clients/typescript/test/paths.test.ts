import assert from "node:assert/strict";
import fs from "node:fs";
import { test } from "node:test";
import { fileURLToPath } from "node:url";
import { ApiCredential, ManagementKey, ReceiverKey, VitalStreamClient, WebhookManagementClient } from "../src/index.js";
import { fakeFetch, ORIGIN } from "./fakeFetch.js";

// Every request the clients make goes to a path and method that docs/openapi/v1.json lists. All values are made up.
const document = JSON.parse(fs.readFileSync(fileURLToPath(new URL("../../../../docs/openapi/v1.json", import.meta.url)), "utf8"));
const listed = new Set(Object.entries(document.paths as Record<string, object>).flatMap(([path, item]) => Object.keys(item).map((m) => `${m.toUpperCase()} ${path}`)));
const SECRET = `vsw_${"0".repeat(32)}_${"A".repeat(43)}`;
const answer = { types: [], groups: [], records: [], keys: null, nextCursor: "c", hasMore: false, id: crypto.randomUUID(), secret: SECRET, expiresAt: null };

test("every path the clients call is in the API document", async () => {
  const fake = fakeFetch(({ url }) => (url.pathname.endsWith("/keys") ? { status: 200, body: JSON.stringify({ ...answer, groups: [] }) } : { status: 200, body: JSON.stringify(answer) }));
  const options = { fetch: fake.fetch, sleep: fake.sleep };
  const key = ReceiverKey.generate();
  const id = crypto.randomUUID();
  const reader = new VitalStreamClient(ORIGIN, ApiCredential.parse(`vs_${"1".repeat(32)}_${"A".repeat(43)}`), key, options);
  const manager = new WebhookManagementClient(ORIGIN, ManagementKey.parse(`vsm_${"2".repeat(32)}_${"A".repeat(43)}`), key, options);
  await reader.me();
  await reader.types();
  await reader.syncStatus();
  await reader.samplePage({ type: "t" });
  await reader.sample(id);
  await reader.changesPage();
  await reader.write({ idempotencyKey: "k", type: "t", startUs: 0, endUs: 1, value: 1, unit: null });
  await reader.getWrite(id);
  await reader.deleteSample(id);
  await manager.list();
  await manager.get(id);
  await manager.create({ name: "x", url: "https://hooks.example.test/in", receiverPublicKey: key.publicKey, groups: [] });
  await manager.rotate(id, key.publicKey, []);
  await manager.pause(id);
  await manager.resume(id);
  await manager.ping(id);
  await manager.delete(id);
  await manager.deliveries(id);
  await manager.redeliver(id, id);
  const called = fake.requests.map((r) => `${r.method} ${r.url.pathname.replaceAll(id, "{id}")}`);
  const unlisted = called.filter((c) => ![...listed].some((l) => l.replace(/\{[^}]+\}/g, "{id}") === c));
  assert.deepEqual(unlisted, []);
  assert.equal(new Set(called).size, 20);
});
