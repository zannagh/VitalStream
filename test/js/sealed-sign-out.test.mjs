// The sign-out form names the reader this browser holds, so the server can stop it. Made-up ids.
import assert from "node:assert/strict";
import { test } from "node:test";
import { nameReader } from "../../src/VitalStream.Web/wwwroot/js/sealed/sign-out.js";
import { FakeElement } from "./fake-dom.mjs";

const settle = () => new Promise((resolve) => setImmediate(resolve));

function signOutForm() {
  const field = new FakeElement("input");
  const form = Object.assign(new FakeElement("form"), {
    dataset: { userId: "u1" }, querySelector: (selector) => (selector === '[name="ReaderGrant"]' ? field : null),
  });
  return { field, form };
}

test("sign-out names this account's reader, follows a later approval, and never touches the submit", async () => {
  const { field, form } = signOutForm();
  const win = new FakeElement("window");
  let grant = null;
  const asked = [];
  await nameReader(form, { heldGrant: async (userId) => (asked.push(userId), grant) }, win);
  assert.equal(field.value, "");
  grant = "grant-1";
  win.fire("vs-reader-approved");
  await settle();
  assert.equal(field.value, "grant-1");
  assert.deepEqual(asked, ["u1", "u1"]);
  assert.equal(form.listeners.submit, undefined);
});

test("sign-out without a reader bundle or a readable store names nothing", async () => {
  const { field, form } = signOutForm();
  await nameReader(form, undefined, new FakeElement("window"));
  assert.equal(field.value, "");
  await nameReader(form, { heldGrant: async () => { throw new Error("no store"); } }, new FakeElement("window"));
  assert.equal(field.value, "");
});
