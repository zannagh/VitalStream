// Bundles the browser walk-through (test/browsers) for Node and runs it against the committed files in wwwroot.
import { spawnSync } from "node:child_process";
import path from "node:path";
import { build } from "esbuild";
import { common, root } from "./esbuild-options.mjs";

const outfile = path.join(root, "build", "browsers.mjs");
await build({
  ...common,
  entryPoints: ["test/browsers/run.ts"],
  outfile,
  platform: "node",
  target: "node24",
  external: ["node:*", "playwright-core"],
});
process.exit(spawnSync(process.execPath, [outfile], { stdio: "inherit" }).status ?? 1);
