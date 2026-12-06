import assert from "node:assert/strict";
import { test } from "node:test";
import { hmac } from "@noble/hashes/hmac.js";
import { sha256 } from "@noble/hashes/sha2.js";
import { readerRequestMessage } from "../../../clients/typescript/src/grants/readerAuth.js";
import { SignedFetcher } from "../src/signedFetch.js";
import { subtle } from "./fixtures.js";

const GRANT = "00000000-0000-4000-8000-0000000000b1";

async function setUp(answers: Response[]) {
  const raw = crypto.getRandomValues(new Uint8Array(32));
  const key = await subtle.importKey("raw", raw, { name: "HMAC", hash: "SHA-256" }, false, ["sign"]);
  const sent: { target: string; headers: Record<string, string> }[] = [];
  const fetcher = new SignedFetcher({
    subtle, origin: "https://vs.example", now: () => 1_000_000,
    fetch: (async (target: string, init: RequestInit) => {
      sent.push({ target, headers: init.headers as Record<string, string> });
      return answers.shift() ?? new Response("{}");
    }) as typeof fetch,
  }, key, GRANT);
  return { raw, fetcher, sent };
}

const mac = (raw: Uint8Array, target: string, at: number) =>
  Buffer.from(hmac(sha256, raw, readerRequestMessage("GET", target, GRANT, at))).toString("base64url");

test("signed fetch: signs the target as sent, with the grant and time", async () => {
  const { raw, fetcher, sent } = await setUp([]);
  await fetcher.get("/account/sealed/samples?type=a&cursor=a%2Bb");
  const [request] = sent;
  assert.equal(request?.target, "/account/sealed/samples?type=a&cursor=a%2Bb");
  assert.equal(request?.headers["X-VS-Grant"], GRANT);
  assert.equal(request?.headers["X-VS-Time"], "1000000");
  assert.equal(request?.headers["X-VS-Auth"], mac(raw, "/account/sealed/samples?type=a&cursor=a%2Bb", 1_000_000));
  await assert.rejects(fetcher.get("https://elsewhere.example/account/sealed/types"));
});

test("signed fetch: a clock that is off signs once more with the server's time", async () => {
  const { raw, fetcher, sent } = await setUp([new Response("{}", { status: 401, headers: { "X-VS-Server-Time": "1500000" } })]);
  const response = await fetcher.get("/account/sealed/types");
  assert.equal(response.status, 200);
  assert.equal(sent.length, 2);
  assert.equal(sent[1]?.headers["X-VS-Time"], "1500000");
  assert.equal(sent[1]?.headers["X-VS-Auth"], mac(raw, "/account/sealed/types", 1_500_000));
});
