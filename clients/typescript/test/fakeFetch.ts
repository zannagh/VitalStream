// Answers requests in the test with made-up bodies and records what it was sent.
export interface Sent {
  method: string;
  url: URL;
  authorization: string | null;
  body: string | null;
}

export interface Answer {
  status: number;
  body?: string | undefined;
  retryAfter?: string | undefined;
}

export const ORIGIN = "https://vitalstream.test";

export function fakeFetch(answer: (sent: Sent) => Answer) {
  const requests: Sent[] = [];
  const delays: number[] = [];
  const fetch = async (input: string | URL | Request, init?: RequestInit): Promise<Response> => {
    const headers = new Headers(init?.headers);
    const sent = { method: init?.method ?? "GET", url: new URL(String(input)), authorization: headers.get("Authorization"), body: (init?.body as string | undefined) ?? null };
    requests.push(sent);
    const { status, body = "", retryAfter } = answer(sent);
    const responseHeaders = new Headers({ "Content-Type": "application/json" });
    if (retryAfter !== undefined) responseHeaders.set("Retry-After", retryAfter);
    return new Response(status === 204 ? null : body, { status, headers: responseHeaders });
  };
  const sleep = async (ms: number) => {
    delays.push(ms);
  };
  return { fetch: fetch as typeof globalThis.fetch, sleep, requests, delays };
}
