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
  403: "This server cannot open your data. Approve this browser on your iPhone to read it here.",
  410: "This browser's approval has ended or was stopped. Approve it again with your phone.",
  413: "This range holds too many samples. Select a shorter range.",
  416: "Select a range of at most 31 days, or of a year for numbers such as heart rate or steps.",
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

/** The longest range a browser reader charts from samples alone: 31 days. */
export const MAX_SEALED_US = 31 * 86_400_000_000;

/** The longest range charted with the phone's hourly summaries, for quantity types: a year. */
export const MAX_SUMMARY_US = 366 * 86_400_000_000;

/**
 * The series of an account whose phone holds the keys: the browser reader reads the samples signed and sums them up in
 * its Worker. type() names the charted type. Past 31 days a quantity type's older part comes from the phone's hourly
 * summaries, up to a year. Open ranges and anything longer are refused here (416), before anything is read.
 */
export function sealedSource({ reader, type }) {
  return async ({ fromUs, beforeUs }, signal) => {
    const longest = type().startsWith("HKQuantityTypeIdentifier") ? MAX_SUMMARY_US : MAX_SEALED_US;
    if (fromUs === null || beforeUs === null || beforeUs - fromUs > longest) {
      throw new SourceError(416);
    }

    try {
      // A newer wish aborts this read: the reader stops and drops what it read so far.
      return await reader.series({ type: type(), fromUs, beforeUs }, signal);
    } catch (error) {
      if (error?.name === "AbortError") throw error;
      // A read the server refused keeps its status (401 clears the chart, 429 asks to wait); an ended grant is 410.
      const status = error?.name === "ReaderClosedError" ? 410
        : error?.name === "SeriesTooLargeError" ? 413
        : Number.isInteger(error?.status) ? error.status
        : 0;
      throw new SourceError(status);
    }
  };
}
