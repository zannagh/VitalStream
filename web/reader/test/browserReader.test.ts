import assert from "node:assert/strict";
import { test } from "node:test";
import { toBase64 } from "../../../clients/typescript/src/crypto/bytes.js";
import { BrowserReader, ForgetFailedError, MAX_SERIES_ROWS, ReaderClosedError, SeriesTooLargeError, type WorkerLike } from "../src/browserReader.js";
import type { FromWorker, ToWorker } from "../src/protocol.js";
import { MemoryReaderStore } from "../src/readerStore.js";
import { WorkerHost } from "../src/workerHost.js";
import { account, NOW, page, subtle, USER } from "./fixtures.js";

// A Worker that runs the real host in this thread, on the same store.
function worker(store: MemoryReaderStore): WorkerLike {
  const fake: WorkerLike = { onmessage: null, terminate: () => undefined, postMessage: (message: ToWorker) => void host.handle(message) };
  const host = new WorkerHost({
    subtle, store, now: () => NOW, post: (m: FromWorker) => fake.onmessage?.({ data: m }),
    setTimer: () => 0, clearTimer: () => undefined, close: () => undefined,
  });
  return fake;
}

async function setUp(answers: Record<string, Response | (() => Response)>) {
  const a = await account();
  const store = new MemoryReaderStore();
  await store.save(a.stored);
  const asked: string[] = [];
  const env = {
    subtle, store, origin: "https://vs.example", now: () => NOW, makeWorker: () => worker(store),
    fetch: (async (target: string, init?: RequestInit) => {
      asked.push(`${init?.method ?? "GET"} ${target}`);
      const answer = answers[`${init?.method ?? "GET"} ${target.split("?")[0]}`];
      return typeof answer === "function" ? answer() : answer ?? new Response("{}", { status: 500 });
    }) as typeof fetch,
  };
  return { a, store, env, asked };
}

const grantView = (a: Awaited<ReturnType<typeof account>>) => () => Response.json({ grant: toBase64(a.grant), manifest: toBase64(a.manifest) });

test("reader: opens the signed-in account's grant only", async () => {
  const s = await setUp({});
  s.env.fetch = (async () => grantView(s.a)()) as typeof fetch;
  assert.ok(await BrowserReader.start(s.env, USER));
  assert.equal(await BrowserReader.start(s.env, "00000000-0000-4000-8000-000000000002"), null);
});

test("reader: a grant the server refuses (403, 404) is forgotten in this browser", async () => {
  for (const status of [403, 404]) {
    const s = await setUp({ "GET /account/sealed/grant": () => new Response(null, { status, headers: { "X-VS-Reader": "forget" } }) });
    await assert.rejects(BrowserReader.start(s.env, USER), ReaderClosedError);
    assert.equal(await s.store.load(USER), null, String(status));
  }
});

test("reader: a server error keeps the key; forget clears it and checks the server's answer", async () => {
  const s = await setUp({ "GET /account/sealed/grant": () => new Response(null, { status: 503 }) });
  await assert.rejects(BrowserReader.start(s.env, USER));
  assert.ok(await s.store.load(USER));

  for (const [status, fails] of [[204, false], [404, false], [500, true]] as const) {
    const t = await setUp({ "GET /account/sealed/grant": grantView((await setUp({})).a) });
    t.env.fetch = (async (target: string, init?: RequestInit) =>
      init?.method === "DELETE" ? new Response(null, { status }) : grantView(t.a)()) as typeof fetch;
    const reader = await BrowserReader.start(t.env, USER);
    assert.ok(reader);
    const forgetting = reader.forget();
    if (fails) await assert.rejects(forgetting, ForgetFailedError);
    else await forgetting;
    assert.equal(await t.store.load(USER), null, String(status));
  }
});

test("reader: a 403 or 404 on a later read closes the reader and forgets the key", async () => {
  for (const status of [403, 404]) {
    const s = await setUp({});
    let refuse = false;
    s.env.fetch = (async (target: string) =>
      refuse && target.startsWith("/account/sealed/types") ? new Response(null, { status, headers: { "X-VS-Reader": "forget" } }) : grantView(s.a)()) as typeof fetch;
    const reader = await BrowserReader.start(s.env, USER);
    assert.ok(reader);
    refuse = true;
    await assert.rejects(reader.json("/account/sealed/types"), ReaderClosedError);
    assert.equal(await s.store.load(USER), null, String(status));
    await assert.rejects(reader.read("/account/sealed/samples?type=a&fromUs=0&toUs=1"), ReaderClosedError);
  }
});

test("reader: a series reads every page by its cursor, and refuses a range with too many samples", async () => {
  const s = await setUp({});
  const asked: string[] = [];
  let records = 2;
  s.env.fetch = (async (target: string) => {
    if (target.startsWith("/account/sealed/grant")) return grantView(s.a)();
    asked.push(target);
    const second = target.includes("cursor=");
    return Response.json({ keys: {}, records: Array.from({ length: records }, () => ({})), nextCursor: second ? null : "c+1" });
  }) as typeof fetch;
  const reader = await BrowserReader.start(s.env, USER);
  assert.ok(reader);
  const answer = await reader.series({ type: "HKQuantityTypeIdentifierStepCount", fromUs: 0, beforeUs: 86_400_000_000 });
  assert.equal(asked.length, 2);
  assert.ok(asked[1]?.endsWith("&cursor=c%2B1"));
  assert.equal(answer.mode, "raw");

  records = MAX_SERIES_ROWS;
  await assert.rejects(reader.series({ type: "HKQuantityTypeIdentifierStepCount", fromUs: 0, beforeUs: 1 }), SeriesTooLargeError);
});

test("reader: a 403 without the forget mark (a group the grant does not open) keeps the key", async () => {
  const s = await setUp({});
  s.env.fetch = (async (target: string) =>
    target.startsWith("/account/sealed/samples") ? new Response(null, { status: 403 }) : grantView(s.a)()) as typeof fetch;
  const reader = await BrowserReader.start(s.env, USER);
  assert.ok(reader);
  await assert.rejects(reader.read("/account/sealed/samples?type=a&fromUs=0&toUs=1"), (error: Error & { status?: number }) => error.name === "ReadFailedError" && error.status === 403);
  assert.ok(await s.store.load(USER));
});

test("reader: switching the chart mid-read stops the old read, and the new one sees only its own samples", async () => {
  const s = await setUp({});
  let release: () => void = () => undefined;
  let reached: () => void = () => undefined;
  const held = new Promise<void>((resolve) => { release = resolve; });
  const atSecondPage = new Promise<void>((resolve) => { reached = resolve; });
  s.env.fetch = (async (target: string) => {
    if (target.startsWith("/account/sealed/grant")) return grantView(s.a)();
    const old = target.includes("fromUs=0&");
    if (old && target.includes("cursor=")) {
      reached();
      await held;
    }
    const values = old ? (target.includes("cursor=") ? ['{"value":2}'] : ['{"value":1}']) : ['{"value":7}'];
    return Response.json({ ...page(s.a, "activity", values), nextCursor: old && !target.includes("cursor=") ? "next" : null });
  }) as typeof fetch;
  const reader = await BrowserReader.start(s.env, USER);
  assert.ok(reader);

  const stop = new AbortController();
  const first = reader.series({ type: "HKQuantityTypeIdentifierStepCount", fromUs: 0, beforeUs: 10 }, stop.signal);
  // Checked from the start, so its rejection is never left unhandled, however fast the abort lands.
  const stopped = assert.rejects(first, (error: Error) => error.name === "AbortError");
  // The old read has sent its first page to the Worker and waits for its second when the chart switches.
  await atSecondPage;
  stop.abort();
  const second = await reader.series({ type: "HKQuantityTypeIdentifierHeartRate", fromUs: 1, beforeUs: 10 });
  release();

  await stopped;
  assert.deepEqual(second.points.map((p) => p.value), [7]);
  const again = await reader.series({ type: "HKQuantityTypeIdentifierHeartRate", fromUs: 1, beforeUs: 10 });
  assert.deepEqual(again.points.map((p) => p.value), [7]);
});

test("reader: the groups it offers the page are the checked grant's, and a forget mark on a 2xx answer is ignored", async () => {
  const s = await setUp({});
  s.env.fetch = (async (target: string) =>
    target.startsWith("/account/sealed/types")
      ? Response.json({ types: [] }, { headers: { "X-VS-Reader": "forget" } })
      : grantView(s.a)()) as typeof fetch;
  const reader = await BrowserReader.start(s.env, USER);
  assert.ok(reader);
  assert.deepEqual(reader.groups, ["activity"]);
  assert.deepEqual(await reader.json("/account/sealed/types"), { types: [] });
  assert.ok(await s.store.load(USER));
});
