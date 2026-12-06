import { VitalStreamApiError } from "./apiError.js";
import { ChangeCursorExpiredError } from "./changeCursorExpiredError.js";
import { delayFor, type ResolvedOptions } from "./options.js";

/** Sends requests under /api/v1 with the bearer token, and retries a 429 with a growing delay. */
export class Transport {
  readonly #root: string;
  readonly #token: string;
  readonly #options: ResolvedOptions;

  constructor(baseAddress: string | URL, token: string, options: ResolvedOptions) {
    this.#root = new URL(baseAddress).href.replace(/\/+$/, "") + "/api/v1/";
    this.#token = token;
    this.#options = options;
  }

  async json<T>(method: string, path: string, body?: unknown, signal?: AbortSignal): Promise<T> {
    const response = await this.#send(method, path, body, signal);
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

  async #send(method: string, path: string, body: unknown, signal?: AbortSignal): Promise<Response> {
    const headers: Record<string, string> = { Authorization: `Bearer ${this.#token}`, Accept: "application/json" };
    if (body !== undefined) headers["Content-Type"] = "application/json";
    for (let attempt = 0; ; attempt++) {
      const init: RequestInit = { method, headers, redirect: "error" };
      if (body !== undefined) init.body = JSON.stringify(body);
      if (signal) init.signal = signal;
      const response = await this.#options.fetch(this.#root + path, init);
      if (response.ok) return response;
      const text = await response.text();
      if (response.status !== 429 || attempt >= this.#options.maxRetries) throw failure(method, path, response.status, text.length === 0);
      await this.#options.sleep(delayFor(this.#options, attempt, response.headers.get("Retry-After")), signal);
    }
  }
}

const shown = (path: string): string => path.split("?")[0] ?? "";

function failure(method: string, path: string, status: number, emptyBody: boolean): VitalStreamApiError {
  const message = `VitalStream answered ${status} to ${method} /api/v1/${shown(path)}.`;
  return status === 410 && shown(path) === "changes" ? new ChangeCursorExpiredError(message) : new VitalStreamApiError(message, status, emptyBody);
}
