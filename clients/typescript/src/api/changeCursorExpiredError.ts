import { VitalStreamApiError } from "./apiError.js";

/** A change cursor older than the 30 days deletions are kept (410). Start again without a cursor. */
export class ChangeCursorExpiredError extends VitalStreamApiError {
  override name = "ChangeCursorExpiredError";

  constructor(message = "The change cursor expired; start again without one.") {
    super(message, 410);
  }
}
