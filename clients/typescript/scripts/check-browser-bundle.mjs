// Bundles the built package for the browser: it fails when anything pulls in a Node built-in.
import { build } from "esbuild";

const result = await build({
  entryPoints: ["dist/index.js"],
  bundle: true,
  platform: "browser",
  format: "esm",
  write: false,
  metafile: true,
  logLevel: "error",
});
const inputs = Object.keys(result.metafile.inputs);
console.log(`browser bundle: ${inputs.length} modules, ${result.outputFiles[0].contents.length} bytes`);
