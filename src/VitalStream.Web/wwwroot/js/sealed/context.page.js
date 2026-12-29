// The location page for an account whose phone holds the keys: the browser reader reads one day of location and
// device records, and this draws the timeline and the map with the same texts as the server's page (context.js). Days
// and times are in the browser's zone. The day's workout routes are drawn too when this browser may read them. Only the
// newest day asked for is shown. Everything shown goes on the lock broadcast and when the page comes back from the
// back-forward cache.
import { createMap } from "../map/map.js";
import { RUNNING, WALKING } from "../map/routes.js";
import { startMap } from "../map/status.js";
import { ApprovalPanel } from "./approval-panel.js";
import { LOCATION_TYPES, MAX_RECORDS, readDay, TYPES } from "./context.day.js";
import { guard, MESSAGES } from "./data.js";
import { labelOf, pathOf, ROUTE_TYPE, WORKOUT_TYPE } from "./routes.js";
import { workoutRows } from "./workouts.js";
import { browserZone, dayOf, dayRange, zoneText } from "./zones.js";

export { eventOf, LOCATION_TYPES, MAX_RECORDS, TYPES } from "./context.day.js";
const SVG = "http://www.w3.org/2000/svg";
/** The group each type the page reads belongs to (vs1-type-groups.json). */
const GROUPS = Object.fromEntries([...LOCATION_TYPES.map((t) => [t, "location"]), ...TYPES.filter((t) => !LOCATION_TYPES.includes(t)).map((t) => [t, "device"]),
  [ROUTE_TYPE, "routes"], [WORKOUT_TYPE, "workouts"]]);
const ICONS = { "workout-start": ["Running figure", RUNNING], "workout-end": ["Walking figure", WALKING] };

export const CONTEXT_MESSAGES = {
  nothingYet: "Nothing recorded yet, so there is no map. Points appear here after your phone records and uploads them.",
  nothing: "Nothing was recorded on this day.",
  noPoints: "No location points on this day, so there is no map.",
  off: "Context data is off for this account.",
  more: `Incomplete: only ${MAX_RECORDS} records of each kind of this day are shown.`,
  day: "Choose a day.",
  notApproved: "This browser is not approved for location. To read it here, approve this browser again on your phone with location ticked.",
  route: "A workout route is the thick dashed line, from the running figure where the workout started to the walking figure where it ended.",
  routesIncomplete: "Incomplete: some points of this day's workout routes are not on the map.",
};

/** The day before or after a "yyyy-MM-dd" day. */
export function stepDay(day, step) {
  const ms = Date.parse(`${day}T00:00:00Z`);
  return Number.isFinite(ms) ? new Date(ms + step * 86_400_000).toISOString().slice(0, 10) : day;
}

/** The day the page opens on: the newest position's (a route's too), else the newest event's. */
export function firstDay(types, zone) {
  const newest = (names) => Math.max(...types.filter((t) => names.includes(t.type)).map((t) => t.latestStartUs ?? t.latestEndUs));
  const us = [newest([...LOCATION_TYPES, ROUTE_TYPE]), newest(TYPES)].find((value) => Number.isFinite(value));
  return us === undefined ? null : dayOf(us, zone);
}

export class SealedContextPage {
  constructor(ui, reader, doc, zone = browserZone(), signal) {
    Object.assign(this, { ui, reader, doc, zone, signal, readable: [], shown: 0 });
    ui.zone.textContent = zone;
    ui.form.addEventListener("submit", (event) => {
      event.preventDefault();
      void this.show(ui.day.value);
    }, { signal });
    for (const button of ui.steps) {
      button.addEventListener("click", () => void this.show(stepDay(ui.day.value, Number(button.dataset.step))), { signal });
    }
  }

  say(text) {
    this.ui.status.textContent = text;
    this.ui.status.hidden = false;
  }

  /** Opens on the newest day with a position, or says there is nothing. */
  async open() {
    const types = (await this.#guard(() => this.reader.json("/account/sealed/types")))?.types;
    if (!Array.isArray(types)) return;
    // What the signed grant opens, as the Worker checked it, decides what is read; the server's list only what exists.
    const groups = this.reader.groups ?? [];
    const opens = (type) => groups.includes(GROUPS[type]) && types.some((t) => t.type === type);
    this.readable = [...TYPES, ROUTE_TYPE, WORKOUT_TYPE].filter(opens);
    this.approved = groups.includes("location");
    if (!this.approved && !this.readable.some((type) => type !== WORKOUT_TYPE)) return this.say(CONTEXT_MESSAGES.notApproved);
    const day = firstDay(types, this.zone);
    if (day === null) return this.say(CONTEXT_MESSAGES.nothingYet);
    this.ui.form.hidden = false;
    await this.show(day);
  }

  async show(day) {
    const range = dayRange(day, this.zone);
    if (!range || range.beforeUs === null) return this.say(CONTEXT_MESSAGES.day);
    this.ui.day.value = day;
    // Only the newest day asked for is shown: an older read that ends later is dropped, its error too.
    const asked = ++this.shown;
    const read = await this.#guard(() => readDay(this.reader, range, this.readable), () => asked === this.shown);
    if (!read || asked !== this.shown) return;
    this.#render(read);
  }

  #render({ events, points, unreadable, more, routes }) {
    const rows = workoutRows(events, routes, points, this.zone);
    this.ui.rows.replaceChildren(...rows.map((row) => this.#row(row)));
    const workouts = routes.routes.length === 0 ? "" : `, ${routes.routes.length === 1 ? "1 workout" : `${routes.routes.length} workouts`}`;
    this.ui.summary.textContent = `What happened ${events.length === 1 ? "1 event" : `${events.length} events`}${workouts}, times in ${this.zone}`;
    this.ui.events.hidden = rows.length === 0;
    const notes = [this.approved ? "" : CONTEXT_MESSAGES.notApproved,
      unreadable > 0 ? `${unreadable} location ${unreadable === 1 ? "record" : "records"} could not be read and ${unreadable === 1 ? "is" : "are"} not on the map.` : "",
      more ? CONTEXT_MESSAGES.more : ""];
    this.ui.note.textContent = notes.filter(Boolean).join(" ");
    this.ui.note.hidden = this.ui.note.textContent === "";
    this.#map(points, routes);
    const empty = events.length === 0 && routes.routes.length === 0;
    this.ui.status.hidden = !empty;
    if (empty) this.say(CONTEXT_MESSAGES.nothing);
  }

  // A fresh copy of the map's frame for each day, its points and routes as the server's page lists them, drawn by the
  // map script. Inside a workout's window its route takes precedence over the phone's points.
  #map(points, routes) {
    this.ui.slot.replaceChildren();
    const shown = points.filter((p) => routes.holdingBack(p) < 0);
    if (shown.length === 0 && routes.routes.length === 0) {
      if (this.ui.note.hidden) this.ui.note.textContent = CONTEXT_MESSAGES.noPoints;
      this.ui.note.hidden = false;
      return;
    }
    const frame = this.ui.template.content.firstElementChild.cloneNode(true);
    this.#notes(frame, points.length - shown.length, routes);
    frame.querySelector('[data-part="routes"]').replaceChildren(...routes.routes.map((route) => {
      const item = this.doc.createElement("li");
      item.setAttribute("data-label", labelOf(route, this.zone));
      item.setAttribute("data-path", pathOf(route));
      return item;
    }));
    const list = frame.querySelector('[data-part="points"]');
    list.replaceChildren(...shown.map((p) => {
      const item = this.doc.createElement("li");
      for (const [name, value] of [["latitude", p.latitude], ["longitude", p.longitude], ["accuracy", p.accuracy ?? ""], ["kind", p.kind],
        ["time", `${zoneText(p.atUs, this.zone)} ${this.zone}`]]) item.setAttribute(`data-${name}`, String(value));
      return item;
    }));
    this.ui.slot.replaceChildren(frame);
    startMap(frame, createMap);
  }

  // The map's notes, as the server's map writes them: the route line, the points it hides, what is missing.
  #notes(frame, hidden, routes) {
    const texts = [routes.routes.length > 0 ? CONTEXT_MESSAGES.route : "",
      hidden > 0 ? `${hidden} phone ${hidden === 1 ? "point" : "points"} hidden during the workout: its route takes precedence there.` : "",
      routes.incomplete ? CONTEXT_MESSAGES.routesIncomplete : ""];
    const notes = texts.filter(Boolean).map((text) => {
      const p = this.doc.createElement("p");
      if (text === CONTEXT_MESSAGES.route) p.setAttribute("class", "meta");
      p.textContent = text;
      return p;
    });
    const help = frame.querySelector("details");
    for (const note of notes) help.before(note);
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
    // A read still under way is no longer the newest: what it brings is dropped.
    this.shown++;
    this.ui.rows.replaceChildren();
    this.ui.slot.replaceChildren();
    this.ui.summary.textContent = "";
    for (const part of [this.ui.events, this.ui.note, this.ui.form]) part.hidden = true;
    this.reader.close();
    this.say(message);
  }

  async #guard(read, current = () => true) {
    try {
      const result = await read();
      return this.signal?.aborted ? null : result;
    } catch (error) {
      if (this.signal?.aborted || !current()) return null;
      if (error?.status === 423) {
        this.say(CONTEXT_MESSAGES.off);
        return null;
      }
      this.clear(error?.name === "ReaderClosedError" ? MESSAGES.ended : MESSAGES.failed);
      this.ui.approval?.readFailed(error);
      return null;
    }
  }
}

/** Opens the reader and the page; the clears listen before (see data.js). */
export async function start(ui, api, doc, zone, signal) {
  ui.status.textContent = MESSAGES.opening;
  let reader;
  try {
    reader = api ? await api.start(ui.root.dataset.userId) : null;
  } catch (error) {
    if (signal?.aborted) return null;
    ui.status.textContent = error?.name === "ReaderClosedError" ? MESSAGES.ended : MESSAGES.failed;
    ui.approval?.readFailed(error);
    return null;
  }
  if (signal?.aborted) {
    reader?.close();
    return null;
  }
  if (!reader) {
    ui.status.textContent = MESSAGES.notApproved;
    return null;
  }
  const page = new SealedContextPage(ui, reader, doc, zone, signal);
  ui.approval?.approved(reader);
  await page.open();
  return page;
}

const root = globalThis.document?.querySelector?.("[data-sealed-context]");
if (root) {
  const part = (name) => root.querySelector(`[data-part="sealed-${name}"]`);
  const ui = { root, status: part("status"), form: part("form"), day: part("day"), zone: part("zone"), steps: [...root.querySelectorAll("[data-step]")],
    note: part("note"), template: part("map"), slot: part("slot"), events: part("events"), summary: part("summary"), rows: part("rows") };
  const api = globalThis.vitalStreamReader;
  const approval = new ApprovalPanel(root, api, (signal) => start(ui, api, document, undefined, signal));
  ui.approval = approval;
  guard(approval, globalThis, globalThis.BroadcastChannel);
  await approval.open();
}
