import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { test } from "node:test";
import { bucketsOf, bucketWidth } from "../src/series.js";

// test/vectors/series-buckets.json, whose reference is the server's SeriesBucketing (SeriesBucketVectorTests in C#).
const vector = JSON.parse(fs.readFileSync(path.join(process.cwd(), "../../test/vectors/series-buckets.json"), "utf8"));

test("bucketing: every case of the shared vector, to the bit", () => {
  for (const entry of vector.cases) {
    const floor = Number(entry.floorUs);
    const points = entry.points.map(([start, value]: [string, number]) => ({ startUs: Number(start), endUs: Number(start), value }));
    if (entry.width === null) {
      assert.deepEqual([points.length, bucketsOf(points, 1, floor).length, entry.buckets.length], [0, 0, 0], entry.name);
      continue;
    }
    const width = bucketWidth(points, floor);
    assert.equal(width, Number(entry.width), entry.name);
    const buckets = bucketsOf(points, width, floor).map((b) => [String(b.startUs), b.count, b.min, b.max, b.mean]);
    assert.deepEqual(buckets, entry.buckets, entry.name);
  }
});
