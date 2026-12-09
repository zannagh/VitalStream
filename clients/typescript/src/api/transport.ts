import { VitalStreamApiError } from "./apiError.js";
import { ChangeCursorExpiredError } from "./changeCursorExpiredError.js";
import { apiRoot } from "./baseAddress.js";
import { delayFor, type ResolvedOptions } from "./options.js";

/** Sends requests under /api/v1 with the bearer token, and retries a 429 with a growing delay. */
export class Transport {
  readonly #root: string;
  readonly #token: string;
  readonly #options: ResolvedOptions;

  constructor(baseAddress: string | URL, token: string, options: ResolvedOptions) {
    this.#root = apiRoot(baseAddress);
    this.#token = token;
    this.#options = options;
  }

  async json<T>(method: string, path: string, body?: unknown, signal?: AbortSignal, extra?: Record<string, string>): Promise<T> {
    const response = await this.#send(method, path, body, signal, extra);
    const text = await response.text();
    try {
      return JSON.parse(text) as T;
    } catch {
      throw new VitalStreamApiError(`VitalStream answered ${response.status} to ${method} /api/v1/${shown(path)} without JSON.`, response.status);
    }
  }

  async empty(method: string, path: string, signal?: AbortSignal): Promise<void> {
    const response = await this.#send(method, path, undefined, signal);
    await response.body?.cancel();
  }

  async #send(method: string, path: string, body: unknown, signal?: AbortSignal, extra?: Record<string, string>): Promise<Response> {
    const headers: Record<string, string> = { ...extra, Authorization: `Bearer ${this.#token}`, Accept: "application/json" };
    if (body !== undefined) headers["Content-Type"] = "application/json";
    for (let attempt = 0; ; attempt++) {
      const init: RequestInit = { method, headers, redirect: "error" };
      if (body !== undefined) init.body = JSON.stringify(body);
      if (signal) init.signal = signal;
      const response = await this.#fetch(method, path, init, signal);
      if (response.ok) return response;
      const text = await response.text();
      if (response.status !== 429 || attempt >= this.#options.maxRetries) throw failure(method, path, response.status, text.length === 0);
      await this.#options.sleep(delayFor(this.#options, attempt, response.headers.get("Retry-After")), signal);
    }
  }

  // A network failure, or a redirect (never followed), becomes a VitalStreamApiError with status 0; an abort stays one.
  async #fetch(method: string, path: string, init: RequestInit, signal?: AbortSignal): Promise<Response> {
    try {
      return await this.#options.fetch(this.#root + path, init);
    } catch (error) {
      if (signal?.aborted) throw signal.reason;
      throw new VitalStreamApiError(`No answer from VitalStream to ${method} /api/v1/${shown(path)}: the request failed or was redirected.`, 0, false, { cause: error });
    }
  }
}

const shown = (path: string): string => path.split("?")[0] ?? "";

function failure(method: string, path: string, status: number, emptyBody: boolean): VitalStreamApiError {
  const message = `VitalStream answered ${status} to ${method} /api/v1/${shown(path)}.`;
  return status === 410 && shown(path) === "changes" ? new ChangeCursorExpiredError(message) : new VitalStreamApiError(message, status, emptyBody);
}
