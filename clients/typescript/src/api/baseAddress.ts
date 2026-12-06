import { FormatError } from "../crypto/bytes.js";

const LOOPBACK = new Set(["localhost", "127.0.0.1", "[::1]"]);

/**
 * The root of /api/v1 under the server's address. Refused: anything but https (plain http only for localhost), a
 * query, a fragment, or a user name or password in the address, since the credential goes along with every request.
 */
export function apiRoot(baseAddress: string | URL): string {
  let url: URL;
  try {
    url = new URL(baseAddress);
  } catch {
    throw new FormatError("The server address is not an absolute URL.");
  }
  if (url.protocol !== "https:" && !(url.protocol === "http:" && LOOPBACK.has(url.hostname))) {
    throw new FormatError("The server address must use https (plain http only for localhost).");
  }
  if (/[?#]/.test(String(baseAddress)) || url.username || url.password) {
    throw new FormatError("The server address may not hold a query, a fragment, a user name or a password.");
  }
  return url.href.replace(/\/+$/, "") + "/api/v1/";
}
