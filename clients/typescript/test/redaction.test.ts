import assert from "node:assert/strict";
import { test } from "node:test";
import { inspect } from "node:util";
import { FormatError, ReceiverKey, WebhookSecret } from "../src/index.js";

// Every value here is made up.
const SECRET_PART = "Zcanaryq8Zcanaryq8Zcanaryq8Zcanaryq8ZcanarA";
const SECRET = `vsw_0123456789abcdef0123456789abcdef_${SECRET_PART}`;

const shown = (value: unknown) => [String(value), inspect(value), JSON.stringify(value), JSON.stringify({ value })].join("\n");

test("a webhook secret shows only its id, wherever it is printed", () => {
  const secret = WebhookSecret.parse(SECRET);
  assert.ok(!shown(secret).includes("Zcanaryq8"));
  assert.ok(shown(secret).includes("01234567-89ab-cdef-0123-456789abcdef"));
  assert.equal(secret.reveal(), SECRET);
});

for (const text of [SECRET + "x", `vs_0123456789abcdef0123456789abcdef_${SECRET_PART}`, `vsw_0123456789ABCDEF0123456789abcdef_${SECRET_PART}`,
  "vsw_0123456789abcdef0123456789abcdef_Zcanaryq8Zcanaryq8Zcanaryq8Zcanaryq8Zcanary"]) {
  test(`a malformed secret is not repeated in the error (${text.length} characters)`, () => {
    assert.throws(() => WebhookSecret.parse(text), (error: unknown) => error instanceof FormatError && !inspect(error).includes("Zcanaryq8"));
  });
}

test("a receiver key shows only its public key", () => {
  const key = ReceiverKey.generate();
  assert.ok(!shown(key).includes(key.exportPrivateKey()));
  assert.ok(shown(key).includes(key.publicKey));
  assert.equal(ReceiverKey.parse(key.exportPrivateKey()).publicKey, key.publicKey);
});

for (const text of ["not base64 Zcanaryq8", "Zcanaryq8Zcanary"]) {
  test(`a malformed private key is not repeated in the error: ${text.length}`, () => {
    assert.throws(() => ReceiverKey.parse(text), (error: unknown) => error instanceof FormatError && !inspect(error).includes("Zcanaryq8"));
  });
}

test("toString, toJSON and inspect of every key type show no secret", async () => {
  const { ApiCredential, ManagementKey } = await import("../src/index.js");
  const values = [
    WebhookSecret.parse(SECRET),
    ApiCredential.parse(`vs_0123456789abcdef0123456789abcdef_${SECRET_PART}`),
    ManagementKey.parse(`vsm_0123456789abcdef0123456789abcdef_${SECRET_PART}`),
  ];
  for (const value of values) {
    for (const text of [value.toString(), JSON.stringify(value.toJSON()), inspect(value), inspect({ nested: [value] }), `${value}`]) {
      assert.ok(!text.includes("Zcanaryq8"), text);
    }
  }
  const key = ReceiverKey.generate();
  for (const text of [key.toString(), JSON.stringify(key.toJSON()), inspect(key)]) assert.ok(!text.includes(key.exportPrivateKey()));
});

for (const [why, text] of [
  ["padding", `vsw_0123456789abcdef0123456789abcdef_${SECRET_PART.slice(0, 42)}=`],
  ["a space inside", `vsw_0123456789abcdef 0123456789abcdef_${SECRET_PART}`],
  ["standard base64 characters", `vsw_0123456789abcdef0123456789abcdef_${SECRET_PART.slice(0, 42)}+`],
  ["42 characters", `vsw_0123456789abcdef0123456789abcdef_${SECRET_PART.slice(0, 42)}`],
  ["31 hex", `vsw_0123456789abcdef0123456789abcde_${SECRET_PART}`],
  ["non-canonical last character", `vsw_0123456789abcdef0123456789abcdef_${SECRET_PART.slice(0, 42)}B`],
] as const) {
  test(`a secret with ${why} is refused`, () => {
    assert.throws(() => WebhookSecret.parse(text), (e: unknown) => e instanceof FormatError && !inspect(e).includes("Zcanaryq8"));
  });
}

test("parsePayload refuses text that is not JSON without repeating it", async () => {
  const { parsePayload } = await import("../src/index.js");
  assert.throws(() => parsePayload({ payload: new TextEncoder().encode("{Zcanaryq8") }), (e: unknown) => e instanceof FormatError && !inspect(e).includes("Zcanaryq8"));
  assert.deepEqual(parsePayload({ payload: new TextEncoder().encode('{"v":1}') }), { v: 1 });
});
