// A lock or sign-out in one tab reaching the others. All numbers are made up.
import assert from "node:assert/strict";
import { test } from "node:test";
import { announce, FORGET_CHANNEL, FORGET_COOKIE, listen, SIGNED_IN_COOKIE } from "../../src/VitalStream.Web/wwwroot/js/lock.js";

// Channels of one browser: a message reaches every other open channel of the same name.
function browser() {
  const open = new Set();
  return class {
    constructor(name) {
      this.name = name;
      open.add(this);
    }

    postMessage(data) {
      for (const other of open) {
        if (other !== this && other.name === this.name) {
          other.onmessage?.({ data });
        }
      }
    }

    close() { open.delete(this); }
  };
}

// A page whose cookies are kept as a browser does: a write with Max-Age=0 removes one.
function page(state, cookies = {}) {
  const jar = new Map(Object.entries(cookies));
  return {
    querySelector: (selector) => (selector === `header[data-lock="${state}"]` ? {} : null),
    get cookie() { return [...jar].map((c) => c.join("=")).join("; "); },
    set cookie(line) {
      assert.match(line, /; Max-Age=0; Path=\/; Secure; SameSite=Strict$/);
      jar.delete(line.split("=")[0]);
    },
  };
}

function databases() {
  const requests = [];
  return { requests, deleteDatabase: (name) => (requests.push({ name }), requests.at(-1)) };
}

function heard(Channel) {
  const messages = [];
  listen(Channel, () => messages.push("closed"));
  new Channel(FORGET_CHANNEL).onmessage = ({ data }) => messages.push(data);
  return messages;
}

test("a page that came up closed, such as after an idle hour, only tells the other tabs; the reader stays", () => {
  const Channel = browser();
  const messages = heard(Channel);
  const kept = databases();
  announce(page("reader", { other: "1" }), Channel, kept);
  assert.deepEqual(messages, []);
  // A cookie of another name or value is not the server's signal.
  announce(page("closed", { other: "1", "x__Host-vs_reader_forget": "1", [FORGET_COOKIE]: "0" }), Channel, kept);
  assert.deepEqual([messages, kept.requests], [["closed"], []]);
});

test("the server's one-time cookie deletes the reader and tells the other tabs, and goes once the database is gone", () => {
  for (const state of ["closed", "reader"]) {
    const Channel = browser();
    const messages = heard(Channel);
    const gone = databases();
    const signedOut = page(state, { other: "1", [FORGET_COOKIE]: "1" });
    announce(signedOut, Channel, gone, 1234);
    assert.deepEqual([messages, gone.requests.map((r) => r.name)], [["closed", 1234], ["vs-reader"]]);
    assert.equal(signedOut.cookie, `other=1; ${FORGET_COOKIE}=1`);
    gone.requests[0].onsuccess();
    assert.equal(signedOut.cookie, "other=1");
    announce(signedOut, Channel, gone, 1235);
    assert.equal(gone.requests.length, 1);
  }
});

test("a completed sign-in closes what other tabs opened, once, and keeps the reader", () => {
  const Channel = browser();
  const messages = heard(Channel);
  const kept = databases();
  const signedIn = page("reader", { [SIGNED_IN_COOKIE]: "1" });
  announce(signedIn, Channel, kept);
  announce(signedIn, Channel, kept);
  assert.deepEqual([messages, kept.requests, signedIn.cookie], [["closed"], [], ""]);
});
