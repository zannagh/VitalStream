// Turns the data page's chart into the interactive one. Without script, or if the first load fails, the page stays as
// the server drew it.
import { listen } from "../lock.js";
import { createExplorer } from "./explorer.js";
import { guard, wipe } from "./privacy.js";
import { serverSource } from "./source.js";

const root = document.querySelector("[data-explorer]");
const form = document.getElementById("show-form");
const token = form?.querySelector('input[name="__RequestVerificationToken"]')?.value;

if (root && token) {
  const { type, from, before } = root.dataset;
  const bound = (text) => (text === undefined || text === "" ? null : Number(text));
  const source = serverSource({ url: "/account/data/series", type, token, fetch: window.fetch.bind(window) });

  // The table button submits the page's form; it must ask for the charted type, whatever the list shows meanwhile.
  root.querySelector('[data-part="table"]').addEventListener("click", () => {
    for (const choice of form.querySelectorAll('input[name="Type"]')) {
      choice.checked = choice.value === type;
    }
  });

  const explorer = createExplorer(root, source, {
    type,
    range: { fromUs: bound(from), beforeUs: bound(before) },
    loaded: () => document.querySelector("[data-static-chart]")?.setAttribute("hidden", ""),
    refused: () => wipe(document),
  });
  guard(window, document, explorer, window.BroadcastChannel && ((closed) => listen(window.BroadcastChannel, closed)));
}
