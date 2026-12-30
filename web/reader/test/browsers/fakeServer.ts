// The server of the walk-through, answered through Playwright's routes: the pages, the approval request and its state, and
// sealed reads, which it serves only when their signature is right.
import assert from "node:assert/strict";
import type { BrowserContext, Route } from "playwright-core";
import { equalConstantTime, fromBase64, fromBase64Url, toBase64 } from "../../../../clients/typescript/src/crypto/bytes.js";
import { deriveReaderAuthKey, readerRequestMessage, signReaderRequest } from "../../../../clients/typescript/src/grants/readerAuth.js";
import { subtle, USER } from "../fixtures.js";
import { asset, contentSecurityPolicy, dataPage, sessionsPage, signedOutPage } from "./pages.js";
import type { Approval, BrowserRequest, Phone } from "./phone.js";

export const ORIGIN = "https://vitalstream.example";
const FORGET_COOKIE = "__Host-vs_reader_forget";
const DAY = 86_400_000;
const TYPE = "HKQuantityTypeIdentifierStepCount";

export class FakeServer {
  readonly #policy = contentSecurityPolicy();
  #authKey: CryptoKey | null = null;
  #approval: Approval | null = null;
  request: BrowserRequest | null = null;
  requests = 0;
  /** How often the page asked for the request's state. */
  polls = 0;
  /** Sealed reads whose signature was right. */
  reads = 0;
  signedIn = true;
  /** The grant the sign-out form named. */
  signedOutGrant: string | null = null;
  /** The value of the one sample, as the page must show it. */
  readonly value = 4711;

  constructor(readonly phone: Phone) {}

  async serve(context: BrowserContext): Promise<void> {
    await context.route("**/*", (route) => this.#answer(route, context));
  }

  /** The owner approves on the phone. */
  approve(): string {
    assert.ok(this.request, "The browser made no request.");
    this.#approval = this.phone.approve(this.request);
    return this.#approval.grantId;
  }

  async #answer(route: Route, context: BrowserContext): Promise<void> {
    const request = route.request();
    const url = new URL(request.url());
    if (url.origin !== ORIGIN) return route.abort();
    if (url.pathname === "/account/browser-readers/requests") return this.#takeRequest(route);
    if (url.pathname.startsWith("/account/browser-readers/requests/")) return this.#state(route, url.pathname);
    if (url.pathname.startsWith("/account/sealed/")) return this.#sealed(route, url);
    if (request.method() === "POST" && url.pathname === "/sessions") return this.#signOut(route, context);
    const file = asset(url.pathname);
    if (file) return this.#send(route, this.#atItsTime(url.pathname, file.body), file.contentType);
    if (url.pathname === "/favicon.ico") return route.fulfill({ status: 204 });
    if (!this.signedIn) return this.#send(route, signedOutPage());
    return this.#send(route, url.pathname === "/sessions" ? sessionsPage(USER) : dataPage(USER));
  }

  // A phone's approval made for another time is read at that time: the Worker's clock, and nothing else of it, is set.
  #atItsTime(name: string, body: string): string {
    const nowMs = this.phone.fixed?.nowMs;
    return nowMs && name.startsWith("/reader/worker.") ? `Date.now = () => ${nowMs};\n${body}` : body;
  }

  #send(route: Route, body: string, contentType = "text/html"): Promise<void> {
    return route.fulfill({
      body, contentType: `${contentType}; charset=utf-8`,
      headers: { "Content-Security-Policy": this.#policy, "X-Content-Type-Options": "nosniff", "Cache-Control": "no-store" },
    });
  }

  async #takeRequest(route: Route): Promise<void> {
    const body = route.request().postDataJSON() as { publicKey: string; authSecret: string };
    this.requests++;
    this.#approval = null;
    this.request = { requestId: this.phone.requestId, publicKey: fromBase64(body.publicKey) };
    this.#authKey = await deriveReaderAuthKey(subtle, fromBase64(body.authSecret), USER, this.phone.requestId);
    return route.fulfill({ json: this.#view() });
  }

  #state(route: Route, path: string): Promise<void> {
    this.polls++;
    return path.endsWith(`/${this.request?.requestId}`) ? route.fulfill({ json: this.#view() }) : route.fulfill({ status: 404 });
  }

  #view() {
    const view = { requestId: this.request?.requestId, userId: USER, expiresAtMs: Date.now() + 900_000 };
    return this.#approval ? { ...view, state: "granted", grantId: this.#approval.grantId } : { ...view, state: "pending" };
  }

  async #sealed(route: Route, url: URL): Promise<void> {
    const headers = route.request().headers();
    const approval = this.#approval;
    if (!approval || !this.#authKey || headers["x-vs-grant"] !== approval.grantId) return route.fulfill({ status: 404 });
    const message = readerRequestMessage("GET", url.pathname + url.search, approval.grantId, Number(headers["x-vs-time"]));
    const mac = await signReaderRequest(subtle, this.#authKey, message);
    if (!equalConstantTime(mac, fromBase64Url(headers["x-vs-auth"] ?? ""))) return route.fulfill({ status: 404 });
    this.reads++;
    return route.fulfill({ json: this.#sealedAnswer(approval, url.pathname) });
  }

  #sealedAnswer(approval: Approval, path: string): object {
    const startUs = (Math.floor(Date.now() / DAY) * DAY + 1000) * 1000;
    const endUs = startUs + 1_000_000;
    if (path.endsWith("/grant")) return { grant: toBase64(approval.grant), manifest: toBase64(approval.manifest), cache: false };
    if (path.endsWith("/types")) return { types: [{ type: TYPE, latestStartUs: startUs, latestEndUs: endUs }] };
    const payload = JSON.stringify({ value: this.value, unit: "count" });
    return { ...approval.samples(payload, { type: TYPE, startUs, endUs }), nextCursor: null };
  }

  // The real answer is a redirect, which routes cannot give in WebKit: the page it leads to comes at once instead.
  async #signOut(route: Route, context: BrowserContext): Promise<void> {
    this.signedOutGrant = new URLSearchParams(route.request().postData() ?? "").get("ReaderGrant");
    this.signedIn = false;
    await context.addCookies([{ name: FORGET_COOKIE, value: "1", url: ORIGIN, secure: true, sameSite: "Strict" }]);
    return this.#send(route, signedOutPage());
  }
}
