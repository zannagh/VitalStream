// The create-account button of the sign-in page on an invite-only server.
import assert from "node:assert/strict";
import fs from "node:fs";
import { test } from "node:test";
import { fileURLToPath } from "node:url";
import vm from "node:vm";

const source = fs.readFileSync(
  fileURLToPath(new URL("../../src/VitalStream.Web/wwwroot/js/passkeys.js", import.meta.url)), "utf8");

const element = (attributes = {}, value = "") => {
  const listeners = {};
  return {
    value,
    disabled: "disabled" in attributes,
    dataset: "data-needs" in attributes ? { needs: attributes["data-needs"] } : {},
    addEventListener: (type, listener) => { listeners[type] = listener; },
    type(text) {
      this.value = text;
      listeners.input?.();
    },
  };
};

// Runs the page script against the given elements, as the browser does once the page is parsed.
const load = (elements) => {
  let ready;
  const document = {
    getElementById: (id) => elements[id] ?? null,
    addEventListener: (_, listener) => { ready = listener; },
  };
  vm.runInNewContext(source, { document });
  ready();
};

const inviteOnly = (typed = "") => ({
  signup: element({ disabled: "", "data-needs": "invite-code" }),
  "invite-code": element({}, typed),
});

test("the button waits until an invite code is typed", () => {
  const page = inviteOnly();
  load(page);
  assert.equal(page.signup.disabled, true);

  page["invite-code"].type("abc");
  assert.equal(page.signup.disabled, false);

  page["invite-code"].type("   ");
  assert.equal(page.signup.disabled, true);
});

test("a code the browser filled in already enables the button", () => {
  const page = inviteOnly("abc");
  load(page);
  assert.equal(page.signup.disabled, false);
});

test("with open sign-up the button never waits", () => {
  const page = { signup: element(), "invite-code": element() };
  load(page);
  page["invite-code"].type("");
  assert.equal(page.signup.disabled, false);
});
