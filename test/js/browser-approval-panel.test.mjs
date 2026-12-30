import assert from "node:assert/strict";
import { test } from "node:test";
import { ApprovalPanel } from "../../src/VitalStream.Web/wwwroot/js/sealed/approval-panel.js";
import { guard, MESSAGES, start } from "../../src/VitalStream.Web/wwwroot/js/sealed/data.js";
import { FakeElement } from "./fake-dom.mjs";

const settle = () => new Promise((resolve) => setImmediate(resolve));
const pending = { requestId: "request", expiresAtMs: 1798000000000 };
const code = { ...pending, code: "QR fixture", words: ["one", "two", "three", "four", "five", "six", "seven", "eight"] };

async function setup({ resumed = null, responses = [], alreadyApproved = false, requestError, openError, openPage } = {}) {
  const panel = new FakeElement("section");
  const parts = new Map();
  panel.querySelector = (selector) => {
    const name = selector.split('"')[1];
    if (!parts.has(name)) parts.set(name, Object.assign(new FakeElement(name), { hidden: true, focus() { this.focused = true; } }));
    return parts.get(name);
  };
  const root = Object.assign(new FakeElement("section"), { dataset: { userId: "account" }, querySelector: () => panel });
  const timers = new Map();
  let nextTimer = 0;
  const win = Object.assign(new FakeElement("window"), {
    setTimeout: (callback) => (timers.set(++nextTimer, callback), nextTimer),
    clearTimeout: (id) => timers.delete(id),
  });
  const history = [];
  let approved = alreadyApproved;
  const api = {
    pendingApproval: async () => resumed,
    requestApproval: async () => {
      history.push("request");
      if (requestError) throw requestError;
      return code;
    },
    cancelApproval: async () => (history.push("cancel"), true),
    checkApproval: async () => {
      const result = responses.shift() ?? "pending";
      if (result instanceof Error) throw result;
      if (result === "granted") approved = true;
      return result;
    },
  };
  const view = new ApprovalPanel(root, api, async (signal) => {
    if (openPage) return openPage(view, signal);
    if (openError) return view.readFailed(openError), null;
    if (!approved) return null;
    history.push("opened");
    view.approved({ grantId: "approved-grant", identityWords: code.words });
    return { clear: () => history.push("cleared") };
  }, { win, paint: (_canvas, payload) => history.push(payload) });
  const opening = view.open();
  if (openPage) await settle();
  else await opening;
  const part = (name) => parts.get(name);
  const click = async (name) => { part(name).fire("click"); await settle(); };
  const tick = async () => {
    const [timer] = timers;
    timers.delete(timer[0]);
    timer[1]();
    await settle();
  };
  return { part, click, tick, win, history, timers, view };
}

test("approval starts on demand, compares eight words, retries offline, and opens data in place", async () => {
  const h = await setup({ responses: ["pending", new TypeError(), "granted"] });
  assert.equal(h.part("start").textContent, "Approve this browser");
  assert.deepEqual(h.history, []);
  await h.click("start");
  assert.deepEqual(h.history, ["request", "QR fixture"]);
  assert.equal(h.part("words").textContent, code.words.join(" "));
  assert.match(h.part("expiry").textContent, /Code valid until/);
  await h.tick();
  assert.match(h.part("status").textContent, /Connection lost/);
  await h.tick();
  assert.deepEqual(h.history, ["request", "QR fixture", "opened"]);
  assert.equal(h.part("code").hidden, true);
  assert.equal(h.part("identity").hidden, false);
  assert.equal(h.part("identity-words").textContent, code.words.join(" "));
});

test("reopening resumes without a QR; expiry offers a new code, and Cancel stops polling", async () => {
  const h = await setup({ resumed: pending, responses: ["pending", "expired"] });
  await settle();
  assert.match(h.part("status").textContent, /another page/);
  assert.equal(h.part("code").hidden, true);
  await h.tick();
  assert.equal(h.part("start").textContent, "Get a new code");
  await h.click("start");
  await h.click("cancel");
  assert.equal(h.timers.size, 0);
  assert.match(h.part("status").textContent, /cancelled/);
  assert.equal(h.part("start").focused, true);
});

test("a request this browser lost, and a browser that cannot keep one, say so and do not speak of an ended code", async () => {
  const lost = await setup({ responses: ["gone"] });
  await lost.click("start");
  assert.match(lost.part("status").textContent, /no longer holds this request/);
  assert.equal(lost.part("start").textContent, "Get a new code");

  for (const [name, text] of [["ReaderNotKeptError", /cannot keep the approval/], ["ReaderUnsupportedError", /does not support secure/]]) {
    const h = await setup({ requestError: Object.assign(new Error(), { name }) });
    await h.click("start");
    assert.match(h.part("status").textContent, text);
    assert.equal(h.part("code").hidden, true);
  }
});

test("a stale sign-in is surfaced and a local grant is reused until stopped", async () => {
  const stale = await setup({ requestError: Object.assign(new Error(), { status: 403 }) });
  await stale.click("start");
  assert.match(stale.part("status").textContent, /Sign out and sign in again/);
  assert.equal(stale.part("signin").hidden, false);

  const active = await setup({ alreadyApproved: true });
  assert.equal(active.part("start").hidden, true);
  active.win.fire("vs-reader-stopped", { detail: "some-other-grant" });
  assert.deepEqual(active.history, ["opened"]);
  active.win.fire("vs-reader-stopped", { detail: "approved-grant" });
  assert.deepEqual(active.history, ["opened", "cleared"]);
  assert.equal(active.part("start").textContent, "Approve this browser");
  await active.click("start");
  active.win.fire("pagehide");
  assert.equal(active.part("code").hidden, true);
  assert.equal(active.part("qr").width, 0);
  assert.equal(active.timers.size, 0);
});

test("a changed identity key explains itself, shows the new key's words and offers signing out, never a new approval", async () => {
  const openError = Object.assign(new Error(), { name: "IdentityChangedError", identityWords: code.words });
  const h = await setup({ openError });
  assert.match(h.part("status").textContent, /identity key is not the one it saved/);
  assert.deepEqual(["renewed", "signin", "start", "retry", "identity"].map((name) => h.part(name).hidden), [false, false, true, true, true]);
  assert.equal(h.part("renewed-words").textContent, code.words.join(" "));
  assert.deepEqual(h.history, []);

  h.win.fire("pagehide");
  assert.deepEqual([h.part("renewed").hidden, h.part("renewed-words").textContent], [true, ""]);

  const other = await setup({ openError: Object.assign(new Error(), { status: 401 }) });
  assert.deepEqual([other.part("renewed").hidden, other.part("signin").hidden], [true, false]);
});

test("a lock during an approval ends it and says why, and that a reload continues; an open data page says it itself", async () => {
  const channel = {};
  const locked = (h) => {
    guard(h.view, h.win, class { constructor() { return channel; } });
    channel.onmessage();
  };
  const h = await setup();
  await h.click("start");
  assert.equal(h.part("code").hidden, false);
  locked(h);
  assert.deepEqual([h.view.panel.hidden, h.part("status").hidden], [false, false]);
  assert.match(h.part("status").textContent, /sign-in.* in another tab\. Reload the page to continue/);
  const others = ["code", "expiry", "cancel", "start", "retry", "signin", "identity"];
  assert.deepEqual(others.filter((name) => !h.part(name).hidden), []);
  assert.deepEqual([h.part("words").textContent, h.part("qr").width, h.timers.size], ["", 0, 0]);
  await h.view.open();
  assert.match(h.part("status").textContent, /Reload the page/);

  const active = await setup({ alreadyApproved: true });
  locked(active);
  assert.deepEqual([active.history, active.view.panel.hidden], [["opened", "cleared"], true]);
});

test("a page restored after it was left says that a reload continues, and blames no other tab", async () => {
  const h = await setup();
  guard(h.view, h.win);
  h.win.fire("pagehide");
  h.win.fire("pageshow", { persisted: true });
  assert.equal(h.view.panel.hidden, false);
  assert.match(h.part("status").textContent, /when you left the page\. Reload/);
});

test("a lock while an approved data page still loads leaves the closing message to that page alone", async () => {
  const ui = { root: { dataset: { userId: "account" } } };
  for (const name of ["status", "form", "type", "title", "more", "table", "rows"]) ui[name] = new FakeElement(name);
  let finishTypes;
  let closed = 0;
  const reader = {
    grantId: "approved-grant", identityWords: code.words, close: () => closed++,
    json: () => new Promise((resolve) => { finishTypes = resolve; }),
  };
  const h = await setup({ openPage: (view, signal) => start(Object.assign(ui, { approval: view }), { start: async () => reader }, null, signal) });
  assert.equal(typeof finishTypes, "function");
  h.view.clear();
  finishTypes({ types: [] });
  await settle();
  assert.deepEqual([h.view.panel.hidden, h.part("status").hidden], [true, true]);
  assert.deepEqual([ui.status.textContent, ui.status.hidden, closed], [MESSAGES.closed, false, 1]);
});
