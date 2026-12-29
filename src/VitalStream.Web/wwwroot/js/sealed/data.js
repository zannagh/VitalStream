// The data page for an account whose phone holds the keys: the browser reader (globalThis.vitalStreamReader) opens the
// account's records in its Worker, and this fills the page with textContent only. Ranges are at most 31 days. Everything
// shown goes when the data closes (the lock broadcast) and when the page comes back from the back-forward cache.
import { createExplorer } from "../chart/explorer.js";
import { sealedSource } from "../chart/source.js";
import { ApprovalPanel } from "./approval-panel.js";
import { cacheSetting } from "./cache.js";
import { contentText, timeText, valueText } from "./format.js";
import { typeName } from "./typeNames.js";

export const MAX_DAYS = 31;
export const PAGE = 200;
const DAY_US = 86_400_000_000;
const COMMON = ["HKQuantityTypeIdentifierHeartRate", "HKQuantityTypeIdentifierStepCount", "HKQuantityTypeIdentifierActiveEnergyBurned"];

export const MESSAGES = {
  opening: "Opening your data in this browser…",
  notApproved: "This browser is not approved to read your data. Approve it with your phone.",
  ended: "This browser's approval has ended or was stopped. Approve it again with your phone.",
  failed: "Your data could not be opened here. Reload the page to try again.",
  changed: "Your data was not opened in this browser.",
  empty: "No samples yet. They appear here after your phone uploads them.",
  closed: "Your data was closed in this browser. Reload the page to read it again.",
  range: `Choose a type, a last day and 1 to ${MAX_DAYS} days.`,
};

/** The query of one type's samples over `days` days up to and including `lastDay` (yyyy-MM-dd, UTC); null if invalid. */
export function samplesPath(type, lastDay, days) {
  const end = Date.parse(`${lastDay}T00:00:00Z`);
  if (!type || !Number.isFinite(end) || !Number.isInteger(days) || days < 1 || days > MAX_DAYS) return null;
  const toUs = end * 1000 + DAY_US;
  const fromUs = toUs - days * DAY_US;
  return `/account/sealed/samples?type=${encodeURIComponent(type)}&fromUs=${fromUs}&toUs=${toUs}&limit=${PAGE}`;
}

/** The type the page opens with: a common one if the account has it, else the one with the newest sample. */
export function firstType(types) {
  return COMMON.find((c) => types.some((t) => t.type === c)) ?? [...types].sort((a, b) => b.latestEndUs - a.latestEndUs)[0]?.type;
}

/** One table row of an opened record, its cells as text. Deleted records have none. */
export function rowCells(opened, decode = (bytes) => new TextDecoder("utf-8", { fatal: true }).decode(bytes)) {
  if (opened.status === "deleted" || !opened.record) return null;
  const times = [timeText(opened.record.startUs), timeText(opened.record.endUs)];
  if (opened.status === "unavailable") return [...times, "This sample is too large to show here."];
  let text = null;
  try {
    text = opened.status === "opened" && opened.payload ? decode(opened.payload) : null;
  } catch {
    text = null;
  }
  return text === null ? [...times, "This sample could not be read."] : [...times, valueText(text), contentText(text)];
}

/** What the page says when the reader did not open. */
export function failure(error) {
  if (error?.name === "IdentityChangedError") return MESSAGES.changed;
  return error?.name === "ReaderClosedError" ? MESSAGES.ended : MESSAGES.failed;
}

/** Wires the page: `ui` holds the page's parts, `api` is the reader bundle's API. */
export async function start(ui, api, doc, signal) {
  const say = (text) => { ui.status.textContent = text; ui.status.hidden = false; };
  say(MESSAGES.opening);
  let reader;
  try {
    reader = api ? await api.start(ui.root.dataset.userId) : null;
  } catch (error) {
    if (signal?.aborted) return null;
    say(failure(error));
    ui.approval?.readFailed(error);
    return null;
  }
  if (signal?.aborted) {
    reader?.close();
    return null;
  }
  if (!reader) {
    say(MESSAGES.notApproved);
    return null;
  }
  const page = new SealedDataPage(ui, reader, doc, say, signal);
  ui.activePage = page;
  ui.approval?.approved(reader);
  cacheSetting(ui, reader, signal);
  await page.loadTypes();
  return page;
}

export class SealedDataPage {
  #revision = 0;

  constructor(ui, reader, doc, say, signal) {
    Object.assign(this, { ui, reader, doc, say, signal });
    ui.form.addEventListener("submit", (event) => {
      event.preventDefault();
      void this.show();
    }, { signal });
  }

  async loadTypes() {
    let types = (await this.#guard(() => this.reader.json("/account/sealed/types")))?.types;
    if (!Array.isArray(types)) return;
    // The phone's hourly summaries feed long charts; they are not a type to browse.
    types = types.filter((t) => !String(t.type).startsWith("VitalStreamSummary"));
    if (types.length === 0) return this.say(MESSAGES.empty);
    const sorted = [...types].sort((a, b) => typeName(a.type).localeCompare(typeName(b.type)));
    this.ui.type.replaceChildren(...sorted.map((t) => this.#option(t.type)));
    const first = firstType(types);
    this.ui.type.value = first;
    const chosen = types.find((t) => t.type === first);
    const newest = chosen?.latestStartUs ?? chosen?.latestEndUs ?? 0;
    this.ui.day.value = timeText(newest).slice(0, 10);
    this.ui.days.value = "1";
    this.ui.form.hidden = false;
    this.ui.status.hidden = true;
    await this.show();
  }

  async show() {
    const path = samplesPath(this.ui.type.value, this.ui.day.value, Number(this.ui.days.value));
    if (!path) return this.say(MESSAGES.range);
    const records = await this.#guard(() => this.reader.read(path));
    if (!records) return;
    const rows = records.map((r) => rowCells(r)).filter(Boolean).map((cells) => this.#row(cells));
    this.ui.rows.replaceChildren(...rows);
    this.ui.title.textContent = `${typeName(this.ui.type.value)}: ${rows.length === 1 ? "1 sample" : `${rows.length} samples`}`;
    this.ui.more.hidden = records.length < PAGE;
    for (const part of [this.ui.title, this.ui.table]) part.hidden = false;
    this.ui.status.hidden = true;
    this.#chart(path);
  }

  // The chart of the same type and days, from the reader's series; the explorer is made once and reset for each choice.
  #chart(path) {
    if (!this.ui.explorer) return;
    const query = new URL(path, "https://x.invalid").searchParams;
    const range = { fromUs: Number(query.get("fromUs")), beforeUs: Number(query.get("toUs")) };
    this.chartType = this.ui.type.value;
    if (!this.ui.chart) {
      this.ui.explorer.querySelector?.('[data-part="table"]')?.setAttribute("hidden", "");
      const source = sealedSource({
        reader: { series: (...args) => this.ui.activePage.reader.series(...args) },
        type: () => this.ui.activePage.chartType,
      });
      this.ui.chart = createExplorer(this.ui.explorer, source, {
        type: this.chartType, range, refused: (status) => this.ui.activePage.#chartRefused(status),
      });
      return;
    }
    this.ui.explorer.hidden = false;
    this.ui.chart.initial = range;
    this.ui.chart.view.type = this.chartType;
    this.ui.chart.reset();
  }

  #chartRefused(status) {
    this.clear(status === 410 ? MESSAGES.ended : MESSAGES.closed);
    if (status === 410 || status === 401) {
      this.ui.approval?.readFailed(status === 410 ? { name: "ReaderClosedError" } : { status });
    }
  }

  /** Drops everything shown and the reader's keys. */
  clear(message = MESSAGES.closed) {
    this.#revision++;
    this.ui.chart?.forget();
    if (this.ui.explorer) this.ui.explorer.hidden = true;
    this.ui.rows.replaceChildren();
    this.ui.type.replaceChildren();
    for (const part of [this.ui.title, this.ui.table, this.ui.more, this.ui.form]) part.hidden = true;
    if (this.ui.cache) this.ui.cache.hidden = true;
    this.ui.title.textContent = "";
    this.reader.close();
    this.say(message);
  }

  async #guard(read) {
    const revision = this.#revision;
    try {
      const result = await read();
      return this.signal?.aborted || revision !== this.#revision ? null : result;
    } catch (error) {
      if (this.signal?.aborted || revision !== this.#revision) return null;
      this.clear(error?.name === "ReaderClosedError" ? MESSAGES.ended : MESSAGES.failed);
      this.ui.approval?.readFailed(error);
      return null;
    }
  }

  #option(type) {
    const option = this.doc.createElement("option");
    option.value = type;
    option.textContent = typeName(type);
    return option;
  }

  #row(cells) {
    const tr = this.doc.createElement("tr");
    const tds = cells.map((text) => {
      const td = this.doc.createElement("td");
      td.textContent = text;
      return td;
    });
    if (tds.length === 3) tds[2].setAttribute("colspan", "2");
    tr.replaceChildren(...tds);
    return tr;
  }
}

/** Clears the page (anything with clear()) on the lock broadcast and when it is restored from the back-forward cache. */
export function guard(page, win, Channel) {
  if (typeof Channel === "function") new Channel("vs-lock").onmessage = () => page.clear();
  win.addEventListener("pageshow", (event) => {
    if (event.persisted) page.clear();
  });
}

const root = globalThis.document?.querySelector?.("[data-sealed-data]");
if (root) {
  // The page's own parts are "sealed-…": the chart inside it has parts of its own (status, table, …).
  const part = (name) => root.querySelector(`[data-part="sealed-${name}"]`);
  const ui = { root, status: part("status"), form: part("form"), type: part("type"), day: part("day"), days: part("days"),
    title: part("title"), more: part("more"), table: part("table"), rows: part("rows"), explorer: root.querySelector("[data-explorer]"),
    cache: part("cache"), cacheOn: part("cache-on"), cacheStatus: part("cache-status") };
  // The clears listen before anything is read, so a lock while the reader opens still empties the page.
  const api = globalThis.vitalStreamReader;
  const approval = new ApprovalPanel(root, api, (signal) => start(ui, api, document, signal));
  ui.approval = approval;
  guard(approval, globalThis, globalThis.BroadcastChannel);
  await approval.open();
}
