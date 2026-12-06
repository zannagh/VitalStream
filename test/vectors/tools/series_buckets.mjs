// Writes test/vectors/series-buckets.json: how a chart's points are summed up into buckets (SeriesBucketing in C#, the
// reference; web/reader/src/series.ts in the browser's Worker). Both test suites check every case.
// Run from the repository root: node test/vectors/tools/series_buckets.mjs
import fs from "node:fs";
import { bucketsOf, bucketWidth } from "../../../web/reader/src/series.ts";

const DAY = 86_400_000_000;
const points = (list) => list.map(([startUs, value]) => ({ startUs, endUs: startUs, value }));
const spread = (count, step, values) => Array.from({ length: count }, (_, i) => [1_796_000_000_000_000 + i * step, values(i)]);
const cases = [
  ["no points: an empty range has no width and no buckets", 0, []],
  ["every point starts before the floor", 5_000, [[1000, 2], [2000, 4], [4999, 9]]],
  ["category codes, as sleep stages", 1_796_000_000_000_000, spread(900, 30_000_000, (i) => [0, 1, 2, 3, 4, 5][(i * 7) % 6])],
  ["one point", 0, [[1000, 5]]],
  ["two points, the second in the last bucket", 0, [[0, 1], [599, 3]]],
  ["points before the floor count at it", 100, [[-50, 1], [100, 3], [700, 5]]],
  ["a month of half-hourly values", 1_796_000_000_000_000, spread(700, 3_600_000_000, (i) => 60 + (i % 37) / 4)],
  ["31 days, hourly", 1_796_000_000_000_000, spread(744, 3_600_000_000, (i) => (i % 2 === 0 ? 1e300 : -1e300))],
  ["a span that does not divide evenly", 7, spread(640, 1_234_567, (i) => i * 0.5)],
  ["huge numbers keep a finite mean", 0, [[0, Number.MAX_VALUE], [1, Number.MAX_VALUE], [2, -Number.MAX_VALUE]]],
  ["a whole day", -DAY, spread(650, 120_000_000, (i) => (i % 13) - 6.5)],
];

const value = {
  description: "Chart buckets: width = ceil((max(last start, floor) - max(first start, floor) + 1) / 600); each point (oldest "
    + "first) goes into the bucket starting at first + floor((max(start, floor) - first) / width) * width, with its count, "
    + "minimum, maximum and running mean (mean * (n-1)/n + value/n). Written by test/vectors/tools/series_buckets.mjs; "
    + "C# SeriesBucketing is the reference. Without points there is no width (null) and no bucket.",
  cases: cases.map(([name, floorUs, list]) => {
    const pts = points(list);
    const width = pts.length === 0 ? null : bucketWidth(pts, floorUs);
    return { name, floorUs: String(floorUs), points: list.map(([s, v]) => [String(s), v]), width: width === null ? null : String(width),
      buckets: width === null ? [] : bucketsOf(pts, width, floorUs).map((b) => [String(b.startUs), b.count, b.min, b.max, b.mean]) };
  }),
};
fs.writeFileSync("test/vectors/series-buckets.json", JSON.stringify(value) + "\n");
console.log(`${value.cases.length} cases, ${fs.statSync("test/vectors/series-buckets.json").size} bytes`);
