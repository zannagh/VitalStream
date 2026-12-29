import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import { readFileSync } from "node:fs";
import { test } from "node:test";
import { qrMatrix } from "../../src/VitalStream.Web/wwwroot/js/sealed/approval-qr.js";

const { accepted } = JSON.parse(readFileSync(new URL("../vectors/vs1/browser-qr.json", import.meta.url)));

// Independent reference bitmaps from libqrencode, byte mode, level L, normalized to mask 0.
const symbols = [
  [accepted[0].payload, 57, "fcb77da8b7dbb9bc399ee95478c718f54f9533bcc0461513437b02c75234f0e3"],
  ["a".repeat(272), 85, "4fe751a93cbe114c5c7f746340222d5a93f8b9b34dcd305937532165372915c6"],
  ["b".repeat(1024), 109, "a1c87c71c863bc6146a73cbf5dd54da5644782896446ea46ec12271c5e8f38b8"],
];

test("approval QR matches independent Model 2 bitmaps in all supported versions", () => {
  for (const [source, width, expected] of symbols) {
    const grid = qrMatrix(source);
    assert.equal(grid.length, width);
    const modules = Buffer.from(grid.flatMap((row) => Array.from(row)));
    assert.equal(createHash("sha256").update(modules).digest("hex"), expected);
  }
  assert.throws(() => qrMatrix("x".repeat(1092)), RangeError);
});
