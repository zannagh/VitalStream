// A source of series: a function from a range and an abort signal to an answer. This one asks the server, which
// decrypts there; a source that decrypts in the browser can take its place without the chart noticing.

export class SourceError extends Error {
  constructor(status) {
    super("The series could not be loaded.");
    this.status = status;
  }
}

const TEXTS = {
  400: "The page is out of date. Reload it and try again.",
  401: "Your session has ended. Sign in again.",
  403: "The session is locked. Unlock, then try again.",
  429: "Too many requests. Wait a minute, then try again.",
  503: "The server is busy, or the range took too long. Try again, or select a shorter range.",
};

export const errorText = (status) => TEXTS[status] ?? "That did not work. Check the connection and try again.";

const whole = (us, round) => (us === null ? null : Math.min(Number.MAX_SAFE_INTEGER, Math.max(Number.MIN_SAFE_INTEGER, round(us))));

/** A time domain as a request's range, in whole microseconds. */
export const rangeOf = ([low, high]) => ({ fromUs: whole(low, Math.floor), beforeUs: whole(high, Math.ceil) });

/** The server's series of one type. Type and range travel in the body of a POST, never in an address. */
export function serverSource({ url, type, token, fetch }) {
  return async ({ fromUs, beforeUs }, signal) => {
    const response = await fetch(url, {
      method: "POST",
      credentials: "same-origin",
      cache: "no-store",
      redirect: "error",
      headers: { "Content-Type": "application/json", "X-CSRF-TOKEN": token },
      body: JSON.stringify({ type, fromUs, beforeUs }),
      signal,
    });
    if (!response.ok) {
      throw new SourceError(response.status);
    }

    return response.json();
  };
}
