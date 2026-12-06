// The location page for an account whose phone holds the keys: the browser reader reads one day of location and
// device records, and this draws the timeline and the map with the same texts as the server's page (context.js). Days
// and times are in the browser's zone. Workout routes are not drawn here yet. Everything shown goes on the lock
// broadcast and when the page comes back from the back-forward cache.
import { createMap } from "../map/map.js";
import { RUNNING, WALKING } from "../map/routes.js";
import { startMap } from "../map/status.js";
import { pointOf, timelineRows, timeOf } from "./context.js";
import { guard, MESSAGES } from "./data.js";
import { browserZone, dayOf, dayRange, zoneText } from "./zones.js";

/** The types the page reads, positions first, as the server's page does. */
export const LOCATION_TYPES = ["VitalStreamContextVisit", "VitalStreamContextWorkout", "VitalStreamContextLocation", "VitalStreamContextTrack"];
export const TYPES = [...LOCATION_TYPES, "VitalStreamContextWifi", "VitalStreamContextCharging"];
/** The most records of one day the page reads, as the server's map (10 pages of 200). */
export const MAX_RECORDS = 2000;
const SVG = "http://www.w3.org/2000/svg";
const ICONS = { "workout-start": ["Running figure", RUNNING], "workout-end": ["Walking figure", WALKING] };
const decoder = new TextDecoder("utf-8", { fatal: true });

export const CONTEXT_MESSAGES = {
  nothingYet: "Nothing recorded yet, so there is no map. Points appear here after your phone records and uploads them.",
  nothing: "Nothing was recorded on this day.",
  noPoints: "No location points on this day, so there is no map.",
  off: "Context data is off for this account.",
  more: `Incomplete: only ${MAX_RECORDS} records of each kind of this day are shown.`,
  day: "Choose a day.",
};

/** The day before or after a "yyyy-MM-dd" day. */
export function stepDay(day, step) {
  const ms = Date.parse(`${day}T00:00:00Z`);
  return Number.isFinite(ms) ? new Date(ms + step * 86_400_000).toISOString().slice(0, 10) : day;
}

/** The day the page opens on: the newest position's, else the newest event's. */
export function firstDay(types, zone) {
  const newest = (names) => Math.max(...types.filter((t) => names.includes(t.type)).map((t) => t.latestStartUs ?? t.latestEndUs));
  const us = [newest(LOCATION_TYPES), newest(TYPES)].find((value) => Number.isFinite(value));
  return us === undefined ? null : dayOf(us, zone);
}

/** One opened record as the texts take it: its payload as text (null when it did not open) and its start. */
export function eventOf(opened) {
  if (opened.status === "deleted" || !opened.record) return null;
  let payload = null;
  try {
    payload = opened.status === "opened" && opened.payload ? decoder.decode(opened.payload) : null;
  } catch {
    payload = null;
  }
  return { payload, startUs: opened.record.startUs, type: opened.record.type };
}

export class SealedContextPage {
  constructor(ui, reader, doc, zone = browserZone()) {
    Object.assign(this, { ui, reader, doc, zone, readable: [] });
    ui.zone.textContent = zone;
    ui.form.addEventListener("submit", (event) => {
      event.preventDefault();
      void this.show(ui.day.value);
    });
    for (const button of ui.steps) button.addEventListener("click", () => void this.show(stepDay(ui.day.value, Number(button.dataset.step))));
  }

  say(text) {
    this.ui.status.textContent = text;
    this.ui.status.hidden = false;
  }

  /** Opens on the newest day with a position, or says there is nothing. */
  async open() {
    const types = (await this.#guard(() => this.reader.json("/account/sealed/types")))?.types;
    if (!Array.isArray(types)) return;
    this.readable = TYPES.filter((type) => types.some((t) => t.type === type));
    const day = firstDay(types, this.zone);
    if (day === null) return this.say(CONTEXT_MESSAGES.nothingYet);
    this.ui.form.hidden = false;
    await this.show(day);
  }

  async show(day) {
    const range = dayRange(day, this.zone);
    if (!range || range.beforeUs === null) return this.say(CONTEXT_MESSAGES.day);
    this.ui.day.value = day;
    const read = await this.#guard(() => this.#readDay(range));
    if (!read) return;
    this.#render(read);
  }

  async #readDay({ fromUs, beforeUs }) {
    const events = [];
    let more = false;
    for (const type of this.readable) {
      const part = await this.reader.readAll(type, fromUs, beforeUs, MAX_RECORDS);
      more ||= part.more;
      events.push(...part.records.map(eventOf).filter(Boolean));
    }
    events.sort((a, b) => (timeOf(a.payload) ?? a.startUs) - (timeOf(b.payload) ?? b.startUs));
    const points = events.filter((e) => LOCATION_TYPES.includes(e.type)).map((e) => pointOf(e.payload, e.startUs)).filter(Boolean)
      .sort((a, b) => a.atUs - b.atUs);
    const unreadable = events.filter((e) => LOCATION_TYPES.includes(e.type)).length - points.length;
    return { events, points, unreadable, more };
  }

  #render({ events, points, unreadable, more }) {
    const rows = timelineRows(events, this.zone);
    this.ui.rows.replaceChildren(...rows.map((row) => this.#row(row)));
    this.ui.summary.textContent = `What happened ${events.length === 1 ? "1 event" : `${events.length} events`}, times in ${this.zone}`;
    this.ui.events.hidden = events.length === 0;
    const notes = [unreadable > 0 ? `${unreadable} location ${unreadable === 1 ? "record" : "records"} could not be read and ${unreadable === 1 ? "is" : "are"} not on the map.` : "", more ? CONTEXT_MESSAGES.more : ""];
    this.ui.note.textContent = notes.filter(Boolean).join(" ");
    this.ui.note.hidden = this.ui.note.textContent === "";
    this.#map(points);
    this.ui.status.hidden = events.length > 0;
    if (events.length === 0) this.say(CONTEXT_MESSAGES.nothing);
  }

  // A fresh copy of the map's frame for each day, its points as the server's page lists them, drawn by the map script.
  #map(points) {
    this.ui.slot.replaceChildren();
    if (points.length === 0) {
      if (this.ui.note.hidden) this.ui.note.textContent = CONTEXT_MESSAGES.noPoints;
      this.ui.note.hidden = false;
      return;
    }
    const frame = this.ui.template.content.firstElementChild.cloneNode(true);
    const list = frame.querySelector('[data-part="points"]');
    list.replaceChildren(...points.map((p) => {
      const item = this.doc.createElement("li");
      for (const [name, value] of [["latitude", p.latitude], ["longitude", p.longitude], ["accuracy", p.accuracy ?? ""], ["kind", p.kind],
        ["time", `${zoneText(p.atUs, this.zone)} ${this.zone}`]]) item.setAttribute(`data-${name}`, String(value));
      return item;
    }));
    this.ui.slot.replaceChildren(frame);
    startMap(frame, createMap);
  }

  #row(line) {
    const item = this.doc.createElement("li");
    item.setAttribute("class", `is-${line.style}`);
    const time = this.doc.createElement("span");
    time.setAttribute("class", "timeline-time");
    time.textContent = line.time;
    const what = this.doc.createElement("div");
    what.setAttribute("class", "timeline-what");
    const parts = [];
    if (ICONS[line.style]) parts.push(this.#icon(...ICONS[line.style]));
    const title = this.doc.createElement("strong");
    title.textContent = line.title;
    parts.push(title);
    if (line.detail) parts.push(line.isPlace ? this.#place(line) : this.#meta(line.detail));
    what.replaceChildren(...parts);
    item.replaceChildren(time, what);
    return item;
  }

  #meta(text) {
    const span = this.doc.createElement("span");
    span.setAttribute("class", "meta");
    span.textContent = text;
    return span;
  }

  // A position is shown only on request, as on the server's page.
  #place(line) {
    const details = this.doc.createElement("details");
    details.setAttribute("class", "quiet");
    const summary = this.doc.createElement("summary");
    summary.textContent = "Position";
    details.replaceChildren(summary, this.#meta(line.detail));
    return details;
  }

  #icon(label, path) {
    const svg = this.doc.createElementNS(SVG, "svg");
    for (const [name, value] of [["class", "workout-icon"], ["viewBox", "0 0 24 24"], ["role", "img"], ["aria-label", label]]) svg.setAttribute(name, value);
    const shape = this.doc.createElementNS(SVG, "path");
    shape.setAttribute("d", path);
    svg.replaceChildren(shape);
    return svg;
  }

  /** Drops the timeline, the map and the reader's keys. */
  clear(message = MESSAGES.closed) {
    this.ui.rows.replaceChildren();
    this.ui.slot.replaceChildren();
    this.ui.summary.textContent = "";
    for (const part of [this.ui.events, this.ui.note, this.ui.form]) part.hidden = true;
    this.reader.close();
    this.say(message);
  }

  async #guard(read) {
    try {
      return await read();
    } catch (error) {
      if (error?.status === 423) {
        this.say(CONTEXT_MESSAGES.off);
        return null;
      }
      this.clear(error?.name === "ReaderClosedError" ? MESSAGES.ended : MESSAGES.failed);
      return null;
    }
  }
}

/** Opens the reader and the page; the clears listen before (see data.js). */
export async function start(ui, api, doc, zone) {
  ui.status.textContent = MESSAGES.opening;
  let reader;
  try {
    reader = api ? await api.start(ui.root.dataset.userId) : null;
  } catch (error) {
    ui.status.textContent = error?.name === "ReaderClosedError" ? MESSAGES.ended : MESSAGES.failed;
    return null;
  }
  if (!reader) {
    ui.status.textContent = MESSAGES.notApproved;
    return null;
  }
  const page = new SealedContextPage(ui, reader, doc, zone);
  await page.open();
  return page;
}

const root = globalThis.document?.querySelector?.("[data-sealed-context]");
if (root) {
  const part = (name) => root.querySelector(`[data-part="sealed-${name}"]`);
  const ui = { root, status: part("status"), form: part("form"), day: part("day"), zone: part("zone"), steps: [...root.querySelectorAll("[data-step]")],
    note: part("note"), template: part("map"), slot: part("slot"), events: part("events"), summary: part("summary"), rows: part("rows") };
  const closer = { page: null, closed: false, clear() { this.closed = true; this.page?.clear(); } };
  guard(closer, globalThis, globalThis.BroadcastChannel);
  closer.page = await start(ui, globalThis.vitalStreamReader, document);
  if (closer.closed) closer.page?.clear();
}
