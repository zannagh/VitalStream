// Runs the compiled tests. Node versions differ in how they read a directory or a glob after --test, so the files are listed here.
import { spawnSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";

const directory = "build/test";
// Only tests whose source still exists: a renamed test leaves its old build behind.
const files = fs.readdirSync(directory)
  .filter((name) => name.endsWith(".test.js") && fs.existsSync(path.join("test", name.replace(/\.js$/, ".ts"))))
  .sort()
  .map((name) => path.join(directory, name));
if (files.length === 0) {
  console.error("No compiled tests found.");
  process.exit(1);
}
const result = spawnSync(process.execPath, ["--test", ...files], { stdio: "inherit" });
process.exit(result.status ?? 1);
