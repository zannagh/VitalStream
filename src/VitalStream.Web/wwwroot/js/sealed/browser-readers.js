import { approvalError } from "./approval-panel.js";

const ENDPOINT = "/account/browser-readers";
const UUID = /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/;
const date = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });

export function readerState(reader, now = Date.now()) {
  if (reader.stoppedAt) return "Stopped";
  return Date.parse(reader.expiresAt) <= now ? "Expired" : "Approved";
}

function readerRow(doc, reader, stop) {
  if (!UUID.test(reader.id)) throw new Error("The reader list could not be checked.");
  const state = readerState(reader);
  const item = doc.createElement("li");
  const title = doc.createElement("strong");
  title.textContent = "Browser approved " + date.format(new Date(reader.createdAt));
  const details = doc.createElement("p");
  details.className = "meta";
  details.textContent = state + " · Expires " + date.format(new Date(reader.expiresAt)) + " · Groups: " + reader.groups.join(", ");
  item.replaceChildren(title, details);
  if (state === "Approved") {
    const button = doc.createElement("button");
    button.type = "button";
    button.textContent = "Stop";
    button.setAttribute("aria-label", "Stop " + title.textContent.toLowerCase());
    button.addEventListener("click", () => void stop(reader, button));
    item.append(button);
  }
  return item;
}

export async function listReaders(root, api, doc, get = fetch) {
  const part = (name) => root.querySelector('[data-part="' + name + '"]');
  const status = part("status");
  const list = part("list");
  const signIn = part("signin");
  const retry = part("retry");

  function failure(error) {
    signIn.hidden = ![401, 403].includes(error?.status);
    retry.hidden = !signIn.hidden;
    status.textContent = approvalError(error);
  }

  async function load() {
    retry.hidden = signIn.hidden = true;
    try {
      const response = await get(ENDPOINT, { credentials: "same-origin", cache: "no-store", redirect: "error" });
      if (!response.ok) throw new ListError(response.status);
      const readers = await response.json();
      list.replaceChildren(...readers.map((reader) => readerRow(doc, reader, stop)));
      status.textContent = readers.length ? "" : "No browsers have been approved.";
    } catch (error) {
      list.replaceChildren();
      failure(error);
    }
  }

  async function stop(reader, button) {
    button.disabled = true;
    try {
      const response = await get(ENDPOINT + "/" + reader.id, { method: "DELETE", credentials: "same-origin", redirect: "error" });
      if (response.status !== 204) throw new ListError(response.status);
    } catch (error) {
      button.disabled = false;
      failure(error);
      return;
    }
    let message = "Browser approval stopped.";
    try {
      await api?.forgetStopped(root.dataset.userId, reader.id);
    } catch {
      message = "Browser approval stopped. This browser could not clear its saved reader.";
    }
    await load();
    if (!status.textContent) status.textContent = message;
    status.focus();
  }

  retry.addEventListener("click", () => void load());
  await load();
}

class ListError extends Error {
  constructor(status) {
    super("The web reader request failed.");
    this.status = status;
  }
}

const root = globalThis.document?.querySelector?.("[data-browser-readers]");
if (root) await listReaders(root, globalThis.vitalStreamReader, document);
