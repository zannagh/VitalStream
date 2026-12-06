import assert from "node:assert/strict";
import { test } from "node:test";
import { inspect } from "node:util";
import { ApiCredential, ChangeCursorExpiredError, ReceiverKey, VitalStreamApiError, VitalStreamClient, type ClientOptions } from "../src/index.js";
import { fakeFetch, ORIGIN, type Answer } from "./fakeFetch.js";
import { apiVector, pages, utf8 } from "./vectors.js";

// Every credential here is made up.
const SECRET_PART = "Zcanaryq8Zcanaryq8Zcanaryq8Zcanaryq8ZcanarA";
const [first, second] = pages();
const TOKEN = `vs_${String(first?.keys.credentialId).replaceAll("-", "")}_${SECRET_PART}`;
const raw: string[] = apiVector.pages;

function client(answer: (sent: { url: URL; body: string | null }) => Answer, options: ClientOptions = {}) {
  const fake = fakeFetch(answer);
  const c = new VitalStreamClient(ORIGIN, ApiCredential.parse(TOKEN), ReceiverKey.parse(apiVector.privateKey), { fetch: fake.fetch, sleep: fake.sleep, ...options });
  return { c, ...fake };
}

const changes = (next: string | null, more: boolean) => JSON.stringify({ keys: second?.keys, records: second?.records, nextCursor: next, hasMore: more });

test("samples follow the cursor and open every page", async () => {
  const { c, requests } = client(({ url }) => ({ status: 200, body: url.searchParams.has("cursor") ? raw[1] : raw[0] }));
  const opened: string[] = [];
  for await (const record of c.samples(apiVector.type)) opened.push(utf8(record.payload));
  assert.deepEqual(opened, apiVector.payloads);
  assert.ok(requests.every((r) => r.authorization === `Bearer ${TOKEN}`));
  assert.equal(requests[0]?.url.pathname + (requests[0]?.url.search ?? ""), "/api/v1/samples?type=HKQuantityTypeIdentifierStepCount&limit=500");
  assert.equal(requests[1]?.url.searchParams.get("cursor"), first?.nextCursor);
});

test("sample paging throws when the cursor does not advance", async () => {
  const { c, requests } = client(() => ({ status: 200, body: raw[0] }));
  await assert.rejects(async () => {
    for await (const record of c.samples(apiVector.type)) assert.ok(record);
  }, VitalStreamApiError);
  assert.equal(requests.length, 2);
});

test("the change feed carries the cursor until nothing is left", async () => {
  const { c, requests } = client(({ url }) => ({ status: 200, body: url.searchParams.get("cursor") === "c1" ? changes("c2", false) : changes("c1", true) }));
  const cursors: string[] = [];
  for await (const page of c.changes()) {
    cursors.push(page.nextCursor);
    assert.deepEqual(page.records.map((r) => r.status), ["opened"]);
  }
  assert.deepEqual(cursors, ["c1", "c2"]);
  assert.equal(requests[1]?.url.search, "?limit=500&cursor=c1");
});

for (const next of [null, "c0"]) {
  test(`the change feed throws when more is promised with ${next === null ? "no" : "the same"} cursor`, async () => {
    const { c, requests } = client(({ url }) => ({ status: 200, body: url.searchParams.has("cursor") ? changes(next, true) : changes("c0", true) }));
    await assert.rejects(async () => {
      for await (const page of c.changes()) assert.ok(page);
    }, VitalStreamApiError);
    assert.equal(requests.length, 2);
  });
}

test("a 429 is retried until it passes, and thrown after the retries", async () => {
  let calls = 0;
  const passing = client(() => (++calls < 3 ? { status: 429 } : { status: 200, body: raw[0] }));
  assert.equal((await passing.c.samplePage({ type: apiVector.type })).records.length, 2);
  assert.equal(calls, 3);
  const failing = client(() => ({ status: 429 }));
  await assert.rejects(failing.c.types(), (e: unknown) => e instanceof VitalStreamApiError && e.status === 429);
  assert.equal(failing.requests.length, 5);
});

for (const [retryAfter, ms] of [["86400", 60_000], ["3", 3000], ["-5", 2000], [undefined, 2000]] as const) {
  test(`Retry-After ${retryAfter ?? "missing"} waits ${ms} ms`, async () => {
    let calls = 0;
    const { c, delays } = client(() => (++calls < 2 ? { status: 429, ...(retryAfter ? { retryAfter } : {}) } : { status: 200, body: raw[0] }));
    await c.samplePage({ type: apiVector.type });
    assert.deepEqual(delays, [ms]);
  });
}

test("without Retry-After the wait doubles and stops at the cap", async () => {
  const { c, delays, requests } = client(() => ({ status: 429 }), { maxRetries: 10, firstRetryDelayMs: 10_000 });
  await assert.rejects(c.types());
  assert.deepEqual(delays, [10, 20, 40, 60, 60, 60, 60, 60, 60, 60].map((s) => s * 1000));
  assert.equal(requests.length, 11);
});

test("options that could overflow the backoff are refused", () => {
  for (const options of [{ maxRetries: 11 }, { maxRetries: -1 }, { maxRetries: 1.5 }, { firstRetryDelayMs: 0 }, { maxRetryDelayMs: -1 }, { firstRetryDelayMs: Infinity }]) {
    assert.throws(() => client(() => ({ status: 200 }), options), RangeError);
  }
});

test("a 401 is not retried and names no secret", async () => {
  const { c, requests } = client(() => ({ status: 401, body: "{}" }));
  await assert.rejects(c.me(), (e: unknown) => e instanceof VitalStreamApiError && e.message === "VitalStream answered 401 to GET /api/v1/me." && !inspect(e).includes("Zcanaryq8"));
  assert.equal(requests.length, 1);
  const credential = ApiCredential.parse(TOKEN);
  assert.ok(![String(credential), inspect(credential), JSON.stringify({ credential })].join().includes("Zcanaryq8"));
  assert.throws(() => ApiCredential.parse(TOKEN + "x"), (e: unknown) => !inspect(e).includes("Zcanaryq8"));
});

test("an expired change cursor is its own error, without the cursor", async () => {
  const { c } = client(() => ({ status: 410, body: "{}" }));
  await assert.rejects(c.changesPage("old-cursor-Zcanaryq8"), (e: unknown) => e instanceof ChangeCursorExpiredError && !inspect(e).includes("Zcanaryq8"));
});

test("a missing sample is null only for the API's own empty 404", async () => {
  assert.equal(await client(() => ({ status: 404 })).c.sample(crypto.randomUUID()), null);
  await assert.rejects(client(() => ({ status: 404, body: "<html>not here</html>" })).c.sample(crypto.randomUUID()), (e: unknown) => e instanceof VitalStreamApiError && e.status === 404);
  await assert.rejects(client(() => ({ status: 200 })).c.sample("../me"), TypeError);
});

test("a write sends the request with unit, null for a category", async () => {
  const answer = { id: crypto.randomUUID(), operation: "insert", type: "t", tier: "low", status: "Pending", createdAt: "2026-01-01T00:00:00Z", expiresAt: "2026-01-02T00:00:00Z", appliedAt: null, verified: false, sampleUuid: null };
  const { c, requests } = client(() => ({ status: 202, body: JSON.stringify(answer) }));
  const write = await c.write({ idempotencyKey: "synthetic-1", type: "HKQuantityTypeIdentifierStepCount", startUs: 0, endUs: 1_000_000, value: 12, unit: "count" });
  await c.write({ idempotencyKey: "synthetic-2", type: "HKCategoryTypeIdentifierMindfulSession", startUs: 0, endUs: 1, value: 0, unit: null });
  assert.equal(write.status, "Pending");
  assert.equal(requests[0]?.body, '{"idempotencyKey":"synthetic-1","type":"HKQuantityTypeIdentifierStepCount","startUs":0,"endUs":1000000,"value":12,"unit":"count"}');
  assert.ok(requests[1]?.body?.includes('"unit":null'));
});
