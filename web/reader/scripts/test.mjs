// Bundles each test for Node (sources import the TypeScript client's sources) and runs them with node --test.
import { spawnSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { build } from "esbuild";
import { common, root } from "./esbuild-options.mjs";

const tests = fs.readdirSync(path.join(root, "test")).filter((name) => name.endsWith(".test.ts")).sort();
const outdir = path.join(root, "build");
await build({
  ...common,
  entryPoints: tests.map((name) => path.join("test", name)),
  outdir,
  outExtension: { ".js": ".mjs" },
  platform: "node",
  target: "node24",
  external: ["node:*"],
});
const files = tests.map((name) => path.join(outdir, name.replace(/\.ts$/, ".mjs")));
const result = spawnSync(process.execPath, ["--test", ...files], { stdio: "inherit" });
process.exit(result.status ?? 1);
