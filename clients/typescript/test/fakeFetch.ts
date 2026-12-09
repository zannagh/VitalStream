// Answers requests in the test with made-up bodies and records what it was sent.
export interface Sent {
  method: string;
  url: URL;
  authorization: string | null;
  headers: Headers;
  body: string | null;
  signal: AbortSignal | null;
}

export interface Answer {
  status: number;
  /** For a 3xx: where it points. Like fetch, the fake refuses to follow unless init.redirect allows it. */
  location?: string | undefined;
  body?: string | undefined;
  retryAfter?: string | undefined;
}

export const ORIGIN = "https://vitalstream.test";

export function fakeFetch(answer: (sent: Sent) => Answer) {
  const requests: Sent[] = [];
  const delays: number[] = [];
  const sleepSignals: (AbortSignal | undefined)[] = [];
  const fetch = async (input: string | URL | Request, init?: RequestInit): Promise<Response> => {
    const headers = new Headers(init?.headers);
    const sent = {
      method: init?.method ?? "GET", url: new URL(String(input)), authorization: headers.get("Authorization"), headers,
      body: (init?.body as string | undefined) ?? null, signal: init?.signal ?? null,
    };
    requests.push(sent);
    if (sent.signal?.aborted) throw sent.signal.reason;
    const { status, body = "", retryAfter, location } = answer(sent);
    if (status >= 300 && status < 400 && location !== undefined) {
      if (init?.redirect === "error") throw new TypeError("fetch failed: redirect mode is error");
      if (init?.redirect !== "manual") return fetch(new URL(location, sent.url), { ...init, method: "GET" });
    }
    const responseHeaders = new Headers({ "Content-Type": "application/json" });
    if (retryAfter !== undefined) responseHeaders.set("Retry-After", retryAfter);
    return new Response(status === 204 ? null : body, { status, headers: responseHeaders });
  };
  const sleep = async (ms: number, signal?: AbortSignal) => {
    delays.push(ms);
    sleepSignals.push(signal);
  };
  return { fetch: fetch as typeof globalThis.fetch, sleep, requests, delays, sleepSignals };
}
