// Builds the reader into src/VitalStream.Web/wwwroot/reader: worker.<hash>.js, reader.<hash>.js (which names the
// Worker) and reader-assets.json with each file's path and SHA-384 integrity, which the server puts on the script tag.
// The files are named by their content, so they can be cached for good. With --check it builds in memory and fails
// unless the committed files are exactly these (CI runs it, so what is served is what the sources build).
import { createHash } from "node:crypto";
import fs from "node:fs";
import path from "node:path";
import { build } from "esbuild";
import { common, root } from "./esbuild-options.mjs";

const out = path.resolve(root, "../../src/VitalStream.Web/wwwroot/reader");
const options = { ...common, platform: "browser", target: "es2022", minify: true, write: false };

async function bundle(entry, define = {}) {
  const result = await build({ ...options, entryPoints: [entry], define });
  return result.outputFiles[0].contents;
}

function asset(prefix, bytes) {
  const name = `${prefix}.${createHash("sha256").update(bytes).digest("hex").slice(0, 16)}.js`;
  return { name, bytes, path: `/reader/${name}`, integrity: `sha384-${createHash("sha384").update(bytes).digest("base64")}` };
}

const worker = asset("worker", await bundle("src/worker.ts"));
const reader = asset("reader", await bundle("src/reader.ts", { READER_WORKER_URL: JSON.stringify(worker.path) }));
const manifest = JSON.stringify({
  reader: { path: reader.path, integrity: reader.integrity },
  worker: { path: worker.path, integrity: worker.integrity },
}, null, 2) + "\n";
const files = new Map([[worker.name, worker.bytes], [reader.name, reader.bytes], ["reader-assets.json", Buffer.from(manifest)]]);

if (process.argv.includes("--check")) {
  const present = fs.existsSync(out) ? fs.readdirSync(out).sort() : [];
  const same = present.join() === [...files.keys()].sort().join()
    && [...files].every(([name, bytes]) => Buffer.compare(fs.readFileSync(path.join(out, name)), Buffer.from(bytes)) === 0);
  if (!same) {
    console.error("wwwroot/reader is not what the sources build; run npm run build in web/reader and commit it.");
    process.exit(1);
  }
  console.log(`reader assets current: ${reader.path}, ${worker.path}`);
} else {
  fs.mkdirSync(out, { recursive: true });
  for (const name of fs.readdirSync(out)) {
    if (!files.has(name)) fs.unlinkSync(path.join(out, name));
  }
  for (const [name, bytes] of files) fs.writeFileSync(path.join(out, name), bytes);
  console.log(`built ${reader.path} (${reader.bytes.length} bytes), ${worker.path} (${worker.bytes.length} bytes)`);
}
