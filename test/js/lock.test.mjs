// A lock or sign-out in one tab reaching the others. All numbers are made up.
import assert from "node:assert/strict";
import { test } from "node:test";
import { announce, listen } from "../../src/VitalStream.Web/wwwroot/js/lock.js";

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

const page = (state) => ({ querySelector: (selector) => (selector === `header[data-lock="${state}"]` ? {} : null) });

test("only a page that came up closed tells the other tabs, and forgets the browser reader keys", () => {
  const Channel = browser();
  let heard = 0;
  const deleted = [];
  const databases = { deleteDatabase: (name) => deleted.push(name) };
  listen(Channel, () => heard++);
  announce(page("reader"), Channel, databases);
  assert.deepEqual([heard, deleted], [0, []]);
  announce(page("closed"), Channel, databases);
  assert.deepEqual([heard, deleted], [1, ["vs-reader"]]);
});
