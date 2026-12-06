// What every build of the reader shares: pinned noble packages from this folder, wherever an import comes from (the
// TypeScript client's sources too), so the output does not depend on another node_modules.
import path from "node:path";
import { fileURLToPath } from "node:url";

export const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");

export const common = {
  absWorkingDir: root,
  bundle: true,
  format: "esm",
  charset: "utf8",
  legalComments: "none",
  logLevel: "error",
  alias: Object.fromEntries(["ciphers", "curves", "hashes"].map((name) => [`@noble/${name}`, path.join(root, "node_modules", "@noble", name)])),
};
