import assert from "node:assert/strict";
import { test } from "node:test";
import { sleep } from "../src/api/options.js";
import { ApiCredential, FormatError, ReceiverKey, VitalStreamApiError, VitalStreamClient, type ClientOptions } from "../src/index.js";
import { fakeFetch, ORIGIN, type Answer } from "./fakeFetch.js";
import { apiVector } from "./vectors.js";

// Every credential and address here is made up.
const TOKEN = `vs_${"1".repeat(32)}_${"A".repeat(43)}`;
const key = ReceiverKey.parse(apiVector.privateKey);

function client(answer: () => Answer, options: ClientOptions = {}, base = ORIGIN) {
  const fake = fakeFetch(answer);
  return { c: new VitalStreamClient(base, ApiCredential.parse(TOKEN), key, { fetch: fake.fetch, sleep: fake.sleep, ...options }), ...fake };
}

test("a redirect is refused and never followed, so the credential stays with the server", async () => {
  const { c, requests } = client(() => ({ status: 302, location: "https://elsewhere.example.test/api/v1/me" }));
  await assert.rejects(c.me(), (e: unknown) => e instanceof VitalStreamApiError && e.status === 0 && e.cause instanceof TypeError);
  assert.deepEqual(requests.map((r) => r.url.host), ["vitalstream.test"]);
});

test("a network failure is a VitalStreamApiError with the fetch error as cause", async () => {
  const failing = (async () => {
    throw new TypeError("fetch failed");
  }) as unknown as typeof fetch;
  const c = new VitalStreamClient(ORIGIN, ApiCredential.parse(TOKEN), key, { fetch: failing });
  await assert.rejects(c.types(), (e: unknown) => e instanceof VitalStreamApiError && e.status === 0 && (e.cause as Error).message === "fetch failed");
});

test("the abort signal reaches fetch and the wait between retries, and an abort stays an abort", async () => {
  let calls = 0;
  const { c, requests, sleepSignals } = client(() => (++calls < 2 ? { status: 429 } : { status: 200, body: '{"types":[]}' }));
  const controller = new AbortController();
  await c.types(controller.signal);
  assert.ok(requests.every((r) => r.signal === controller.signal));
  assert.deepEqual(sleepSignals, [controller.signal]);
  controller.abort(new Error("stopped by the test"));
  await assert.rejects(c.types(controller.signal), { message: "stopped by the test" });
});

test("sleep removes its abort listener after a normal wait, and rejects on abort", async () => {
  const added: unknown[] = [];
  const removed: unknown[] = [];
  const signal = {
    aborted: false,
    reason: undefined,
    addEventListener: (_: string, listener: unknown) => added.push(listener),
    removeEventListener: (_: string, listener: unknown) => removed.push(listener),
  } as unknown as AbortSignal;
  await sleep(1, signal);
  assert.equal(added.length, 1);
  assert.deepEqual(removed, added);
  const controller = new AbortController();
  const waiting = sleep(60_000, controller.signal);
  controller.abort(new Error("stop"));
  await assert.rejects(waiting, { message: "stop" });
});

for (const base of ["http://vitalstream.test", "https://vitalstream.test/?x=1", "https://vitalstream.test/#top", "https://vitalstream.test?", "https://user:pw@vitalstream.test", "ftp://vitalstream.test", "not a url"]) {
  test(`the server address ${base} is refused`, () => {
    assert.throws(() => client(() => ({ status: 200 }), {}, base), FormatError);
  });
}

for (const base of ["https://vitalstream.test", "https://vitalstream.test/base/", "http://localhost:5000", "http://127.0.0.1:8080", "http://[::1]:8080"]) {
  test(`the server address ${base} is accepted`, async () => {
    const { c, requests } = client(() => ({ status: 200, body: "{}" }), {}, base);
    await c.me();
    assert.equal(requests[0]?.url.href, `${base.replace(/\/$/, "")}/api/v1/me`);
  });
}

test("retry delays above an hour are refused", () => {
  assert.throws(() => client(() => ({ status: 200 }), { maxRetryDelayMs: 3_600_001 }), RangeError);
  assert.throws(() => client(() => ({ status: 200 }), { firstRetryDelayMs: 3_600_001 }), RangeError);
  assert.doesNotThrow(() => client(() => ({ status: 200 }), { maxRetryDelayMs: 3_600_000 }));
});

test("an empty sample type is refused before anything is sent", async () => {
  const { c, requests } = client(() => ({ status: 200, body: "{}" }));
  await assert.rejects(c.samplePage({ type: "" }), TypeError);
  await assert.rejects(c.samples(" ").next(), TypeError);
  assert.equal(requests.length, 0);
});
