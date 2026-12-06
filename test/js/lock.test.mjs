// A lock or sign-out in one tab reaching a chart in another. All numbers are made up.
import assert from "node:assert/strict";
import { test } from "node:test";
import { createExplorer } from "../../src/VitalStream.Web/wwwroot/js/chart/explorer.js";
import { guard } from "../../src/VitalStream.Web/wwwroot/js/chart/privacy.js";
import { announce, listen } from "../../src/VitalStream.Web/wwwroot/js/lock.js";
import { fakeFrame, installDom } from "./fake-dom.mjs";

installDom();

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
  announce(page("open"), Channel, databases);
  assert.deepEqual([heard, deleted], [0, []]);
  announce(page("closed"), Channel, databases);
  assert.deepEqual([heard, deleted], [1, ["vs-reader"]]);
});

test("a chart forgets at once, before any load, when another tab is locked", async () => {
  const Channel = browser();
  const frame = fakeFrame();
  let loads = 0;
  const source = async () => {
    loads++;
    return {
      mode: "raw", fromUs: 0, beforeUs: 2000e6, unit: "count", category: false, rows: 1, points: [{ startUs: 500e6, endUs: 500e6, value: 7 }],
      buckets: [], bucketUs: 0, omitted: { unreadable: 0, tooLarge: 0, noNumber: 0, otherUnit: 0 }, limit: null, coveredFromUs: null, startedBefore: 0,
    };
  };
  const explorer = createExplorer(frame.root, source, { type: "made-up", range: { fromUs: 0, beforeUs: 2000e6 } });
  await new Promise((resolve) => setTimeout(resolve, 5));
  assert.notEqual(explorer.series, null);
  let emptied = 0;
  const decrypted = { querySelectorAll: () => [{ replaceChildren: () => emptied++ }] };
  guard({ addEventListener() {} }, decrypted, explorer, (closed) => listen(Channel, closed));

  announce(page("closed"), Channel);

  assert.equal(explorer.series, null);
  assert.equal(frame.parts.plot.children.length, 0);
  assert.equal(frame.parts.chart.hidden, true);
  assert.deepEqual([emptied, loads], [1, 1]);
  assert.match(frame.parts.status.textContent, /another tab/);
});
