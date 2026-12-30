import { paintApprovalCode } from "./approval-qr.js";

const MESSAGES = {
  expired: "This code has ended. Get a new code to try again.",
  gone: "This browser no longer holds this request. Get a new code to try again.",
  offline: "Connection lost. Waiting to check approval again.",
  stale: "Sign out and sign in again to manage browser approvals.",
  signedOut: "Sign in again to manage browser approvals.",
  changed: "This browser did not open your data: the account's identity key is not the one it saved.",
  failed: "The approval could not be checked. Try again.",
  waiting: "Waiting for your iPhone to approve this browser.",
  locked: "This was closed because of a sign-in, or the end of a session, in another tab. Reload the page to continue.",
  left: "This was closed when you left the page. Reload the page to continue.",
  resumed: "This request was started on another page. Scan the code there, or cancel and get a new code here.",
};

export function approvalError(error) {
  if (error?.name === "IdentityChangedError") return MESSAGES.changed;
  if (error?.status === 401) return MESSAGES.signedOut;
  if (error?.status === 403) return MESSAGES.stale;
  if (error?.status === 429) return "Too many requests. Wait up to 15 minutes before trying again.";
  if (error?.name === "ReaderNotKeptError") return "This browser cannot keep the approval. Use another browser, or a window that is not private.";
  if (["NotSupportedError", "ReaderUnsupportedError"].includes(error?.name)) return "This browser does not support secure browser approval.";
  if (error?.name === "GrantRejectedError") return "This browser's approval could not be verified. Your data could not be opened.";
  if (error?.name === "TypeError") return "Check your connection and try again.";
  return MESSAGES.failed;
}

export class ApprovalPanel {
  #page;
  #operation;
  #timer;
  #request;
  #grantId;
  #closed = false;
  #opening = false;
  #confirming = false;

  constructor(root, api, openPage, { paint = paintApprovalCode, win = globalThis } = {}) {
    Object.assign(this, { root, api, openPage, paint, win, userId: root.dataset.userId });
    const panel = root.querySelector("[data-browser-approval]");
    const parts = ["start", "status", "code", "qr", "words", "expiry", "cancel", "retry", "signin", "identity", "identity-words", "renewed", "renewed-words"];
    this.ui = Object.fromEntries(parts.map((part) => [part, panel.querySelector('[data-approval="' + part + '"]')]));
    this.panel = panel;

    this.ui.start.addEventListener("click", () => void this.#requestCode());
    this.ui.cancel.addEventListener("click", () => void this.#cancel());
    this.ui.retry.addEventListener("click", () => void this.open());
    win.addEventListener("pagehide", () => this.clear(MESSAGES.left));
    win.addEventListener("vs-reader-approved", (event) => {
      if (event.detail === this.userId && !this.#grantId && !this.#request) void this.open();
    });
    win.addEventListener("vs-reader-stopped", (event) => {
      if (event.detail !== this.#grantId) return;
      this.#begin();
      this.#page?.clear("This browser's approval was stopped.");
      this.#grantId = undefined;
      this.offer("This browser's approval was stopped.");
    });
  }

  async open() {
    if (this.#closed || this.#opening) return;
    this.#opening = true;
    const signal = this.#begin();
    this.#hideCode();
    this.ui.start.hidden = this.ui.retry.hidden = this.ui.signin.hidden = true;
    this.#showRenewed(null);
    try {
      this.#page = await this.openPage(signal);
      if (signal.aborted) {
        this.#page?.clear();
        return;
      }
      if (!this.#page && this.ui.status.hidden) {
        const pending = await this.api?.pendingApproval(this.userId);
        if (signal.aborted) return;
        if (pending) this.#waitForPhone(pending, signal);
        else this.offer();
      }
    } catch (error) {
      if (!signal.aborted) this.readFailed(error);
    } finally {
      this.#opening = false;
    }
  }

  approved(reader) {
    if (this.#closed) return;
    this.#grantId = reader.grantId;
    this.panel.hidden = false;
    this.ui.start.hidden = this.ui.status.hidden = this.ui.retry.hidden = this.ui.signin.hidden = true;
    this.#showRenewed(null);
    this.ui.identity.hidden = !reader.identityWords?.length;
    this.ui["identity-words"].textContent = reader.identityWords?.join(" ") ?? "";
    if (this.#confirming) {
      this.#confirming = false;
      this.#say("This browser is approved.");
      this.ui.status.focus();
    }
  }

  readFailed(error) {
    if (this.#closed) return;
    this.#grantId = undefined;
    this.ui.identity.hidden = true;
    this.#hideCode();
    if (error?.name === "ReaderClosedError") {
      this.offer("This browser's approval ended or was stopped.");
      return;
    }
    // The pin is never replaced here: only the owner can tell renewed keys from wrong ones, and signing out forgets it.
    const renewed = error?.name === "IdentityChangedError";
    const signIn = renewed || [401, 403].includes(error?.status);
    this.#showRenewed(renewed ? error.identityWords ?? [] : null);
    this.ui.start.hidden = true;
    this.ui.retry.hidden = signIn;
    this.ui.signin.hidden = !signIn;
    this.#say(approvalError(error));
  }

  offer(message = "", expired = false) {
    if (this.#closed || !this.api) return;
    this.#hideCode();
    this.panel.hidden = false;
    this.ui.identity.hidden = this.ui.retry.hidden = this.ui.signin.hidden = true;
    this.#showRenewed(null);
    this.ui.start.textContent = expired ? "Get a new code" : "Approve this browser";
    this.ui.start.hidden = false;
    this.#say(message);
  }

  /**
   * Closes the panel until a reload. A data page says so itself, also one still loading (approved, then cleared by open()
   * once it arrives); without one the panel does.
   */
  clear(message = MESSAGES.locked) {
    if (this.#closed) return;
    this.#closed = true;
    this.#operation?.abort();
    this.win.clearTimeout(this.#timer);
    this.#hideCode();
    this.panel.hidden = true;
    this.ui.start.hidden = this.ui.retry.hidden = this.ui.signin.hidden = this.ui.identity.hidden = true;
    this.ui["identity-words"].textContent = "";
    this.#showRenewed(null);
    this.#page?.clear();
    if (!this.#page && !this.#grantId) this.#say(message);
  }

  #begin() {
    this.#operation?.abort();
    this.win.clearTimeout(this.#timer);
    this.#operation = new AbortController();
    this.ui.status.hidden = true;
    return this.#operation.signal;
  }

  async #requestCode() {
    if (this.#closed || this.#opening) return;
    const signal = this.#begin();
    this.ui.start.hidden = true;
    this.#say("Creating an approval code…");
    this.ui.status.focus();
    try {
      const request = await this.api.requestApproval(this.userId, signal);
      if (signal.aborted) return;
      if (request) this.#waitForPhone(request, signal);
      else await this.open();
    } catch (error) {
      if (signal.aborted) return;
      if ([401, 403].includes(error?.status)) this.readFailed(error);
      else this.offer(approvalError(error));
      if (!this.ui.start.hidden) this.ui.start.focus();
    }
  }

  #waitForPhone({ requestId, expiresAtMs, code, words }, signal) {
    this.#request = requestId;
    this.ui.start.hidden = true;
    this.ui.cancel.hidden = false;
    this.ui.code.hidden = !code;
    if (code) {
      this.paint(this.ui.qr, code);
      this.ui.words.textContent = words.join(" ");
    }
    this.ui.expiry.hidden = !expiresAtMs;
    this.ui.expiry.textContent = expiresAtMs ? "Code valid until " + new Date(expiresAtMs).toLocaleTimeString([], {
      hour: "numeric", minute: "2-digit", timeZoneName: "short",
    }) + "." : "";
    const waiting = code ? MESSAGES.waiting : MESSAGES.resumed;
    this.#say(waiting);
    void this.#poll(requestId, waiting, signal);
  }

  async #poll(requestId, waiting, signal) {
    try {
      const state = await this.api.checkApproval(this.userId, requestId, signal);
      if (signal.aborted) return;
      if (state === "granted") {
        this.#confirming = true;
        this.#hideCode();
        await this.open();
        return;
      }
      if (state === "expired" || state === "gone") {
        this.offer(MESSAGES[state], true);
        return;
      }
      this.#say(waiting);
    } catch (error) {
      if (signal.aborted) return;
      if ([401, 403].includes(error?.status)) {
        this.readFailed(error);
        return;
      }
      this.#say(error?.name === "TypeError" ? MESSAGES.offline : MESSAGES.failed);
    }
    this.#timer = this.win.setTimeout(() => void this.#poll(requestId, waiting, signal), 2500);
  }

  async #cancel() {
    const requestId = this.#request;
    const signal = this.#begin();
    this.#hideCode();
    try {
      const cancelled = await this.api.cancelApproval(this.userId, requestId);
      if (signal.aborted) return;
      if (!cancelled) {
        await this.open();
        return;
      }
      this.offer("The request was cancelled in this browser.", true);
      this.ui.start.focus();
    } catch (error) {
      if (!signal.aborted) this.readFailed(error);
    }
  }

  #hideCode() {
    this.ui.code.hidden = this.ui.expiry.hidden = this.ui.cancel.hidden = true;
    this.ui.qr.width = 0;
    this.ui.words.textContent = "";
    this.#request = undefined;
  }

  // What the owner compares when the account's identity key is not the pinned one; null hides it.
  #showRenewed(words) {
    this.ui.renewed.hidden = !words;
    this.ui["renewed-words"].textContent = words?.join(" ") ?? "";
  }

  #say(message) {
    this.panel.hidden = false;
    this.ui.status.hidden = !message;
    if (this.ui.status.textContent !== message) this.ui.status.textContent = message;
  }
}
