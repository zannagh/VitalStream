/** An answer other than success. The message names the method, the path and the status: no query, no credential. */
export class VitalStreamApiError extends Error {
  override name = "VitalStreamApiError";

  /**
   * @param status 401: the credential ended, do not retry. 429: still limited after the retries. 0: no answer (network
   *   failure or a redirect, which is never followed); `cause` holds the error of fetch.
   * @param emptyBody The answer had no body, as the API's own 404 has.
   */
  constructor(message: string, readonly status = 0, readonly emptyBody = false, options?: ErrorOptions) {
    super(message, options);
  }
}
