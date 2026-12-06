/**
 * A signed read the server answered with an error status it did not mark with "X-VS-Reader: forget": for example 401,
 * 403 for a group the grant does not open, 410 for a changes cursor too old, 423, 429 or 503. The reader keeps its key.
 */
export class ReadFailedError extends Error {
  override name = "ReadFailedError";

  constructor(readonly status: number) {
    super(`The sealed read failed (${status}).`);
  }
}
