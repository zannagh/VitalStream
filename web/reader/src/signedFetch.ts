// Every sealed read carries the grant id, the time and an HMAC over method, request target, grant and time (see
// docs/web-reading.md), made with a key this browser cannot export. A clock more than two minutes off gets the server's
// time once; the read is signed again with the browser's offset to it.
import { toBase64 } from "../../../clients/typescript/src/crypto/bytes.js";
import { readerRequestMessage, signReaderRequest } from "../../../clients/typescript/src/grants/readerAuth.js";

export interface SignedFetchEnv {
  subtle: SubtleCrypto;
  fetch: typeof fetch;
  origin: string;
  now: () => number;
}

export class SignedFetcher {
  #offsetMs = 0;

  constructor(private readonly env: SignedFetchEnv, private readonly authKey: CryptoKey, private readonly grantId: string) {}

  async get(path: string): Promise<Response> {
    const first = await this.#send(path);
    const serverTime = Number(first.headers.get("X-VS-Server-Time"));
    if (first.status !== 401 || !Number.isSafeInteger(serverTime)) return first;
    this.#offsetMs = serverTime - this.env.now();
    return this.#send(path);
  }

  async #send(path: string): Promise<Response> {
    const url = new URL(path, this.env.origin);
    if (url.origin !== this.env.origin) throw new TypeError("Sealed reads stay on this site.");
    const target = url.pathname + url.search;
    const at = this.env.now() + this.#offsetMs;
    const mac = await signReaderRequest(this.env.subtle, this.authKey, readerRequestMessage("GET", target, this.grantId, at));
    return this.env.fetch(target, {
      method: "GET",
      credentials: "same-origin",
      cache: "no-store",
      redirect: "error",
      headers: { "X-VS-Grant": this.grantId, "X-VS-Time": String(at), "X-VS-Auth": base64Url(mac) },
    });
  }
}

const base64Url = (bytes: Uint8Array) => toBase64(bytes).replace(/=+$/, "").replaceAll("+", "-").replaceAll("/", "_");
