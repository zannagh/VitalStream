import assert from "node:assert/strict";
import { test } from "node:test";
import { ReceiverKey } from "../src/index.js";
import { hex, load } from "./vectors.js";

const vector = load("vs1/receiver-words.json");

test("receiver words: every key prints the eight words the phone shows for it", () => {
  assert.ok(vector.keys.length > 0);
  for (const entry of vector.keys) {
    const key = ReceiverKey.parse(Buffer.from(hex(entry.private_key)).toString("base64"));
    assert.equal(key.publicKey, Buffer.from(hex(entry.public_key)).toString("base64"));
    assert.deepEqual(key.words(), entry.words);
  }
});
