import assert from "node:assert/strict";
import { test } from "node:test";
import { workerScriptUrl } from "../src/trustedTypes.js";

test("trusted types: the policy makes only the reader Worker's URL", () => {
  const made: string[] = [];
  (globalThis as { trustedTypes?: unknown }).trustedTypes = {
    createPolicy: (name: string, rules: { createScriptURL: (input: string) => string }) => {
      assert.equal(name, "vs-reader");
      return { createScriptURL: (input: string) => (made.push(rules.createScriptURL(input)), `trusted:${input}`) };
    },
  };
  assert.equal(workerScriptUrl("/reader/worker.abc.js"), "trusted:/reader/worker.abc.js");
  assert.throws(() => workerScriptUrl("/evil.js"), TypeError);
  assert.deepEqual(made, ["/reader/worker.abc.js"]);
  delete (globalThis as { trustedTypes?: unknown }).trustedTypes;
});
