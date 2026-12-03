// The interactive chart: the state of the view, and what pointer, keys and loading do to it. It gets its data from a
// source function and knows nothing else about where it comes from.
import { draw } from "./draw.js";
import { listenToKeys } from "./keys.js";
import { createLoader } from "./loader.js";
import { describe, emptyText, notes } from "./notes.js";
import { listenToPointer } from "./pointer.js";
import { clipped, holds, middle, nearest, overlaps, timeDomain, toSeries, valueDomain } from "./series.js";
import { errorText, rangeOf } from "./source.js";
import { timeText } from "./ticks.js";

const KEY_PAUSE = 400;

class Explorer {
  series = null;
  view = { time: null, value: null, fixedValue: null, cursor: -1, selected: null, type: "" };
  anchored = null;
  refit = true;

  constructor(parts, source, range, type, loaded) {
    this.parts = parts;
    this.initial = range;
    this.view.type = type;
    this.loaded = loaded;
    this.loader = createLoader(source, { done: (answer) => this.receive(answer), failed: (error) => this.fail(error) });
  }

  time() { return this.series === null ? null : this.view.time; }

  value() { return this.series === null ? null : this.view.value; }

  start() { this.fetch(this.initial); }

  fetch(range, delay = 0) {
    this.parts.status.textContent = "Loading…";
    this.loader.request(range, delay);
  }

  receive(answer) {
    this.series = toSeries(answer);
    if (this.refit) {
      this.view.time = timeDomain(this.series);
      this.refit = false;
    }

    this.view.cursor = -1;
    this.parts.status.textContent = "";
    this.parts.readout.textContent = "";
    this.render();
    this.loaded?.();
    this.loaded = null;
  }

  fail(error) {
    const kept = this.series === null ? "" : " The chart still shows what was loaded before; shaded areas were not loaded.";
    this.parts.status.textContent = errorText(error.status) + kept;
    this.parts.chart.hidden = this.series === null;
    this.parts.root.hidden = false;
  }

  render() {
    if (this.series === null) {
      return;
    }

    this.view.value = this.view.fixedValue ?? valueDomain(this.series, this.view.time);
    draw(this.parts, this.series, this.view);
    const outside = this.view.fixedValue === null ? 0 : clipped(this.series, this.view.time, this.view.value);
    this.parts.notes.replaceChildren(...notes(this.series, outside).map((text) => {
      const line = document.createElement("li");
      line.textContent = text;
      return line;
    }));
    const [from, to] = this.view.time.map(timeText);
    const unit = this.series.unit === "" ? "" : ` Values in ${this.series.unit}.`;
    this.parts.shown.textContent = `Showing ${from} to ${to} UTC.${unit}`;
    const range = rangeOf(this.view.time);
    this.parts.table.value = `${range.fromUs}:${range.beforeUs}`;
  }

  previewTime(domain) {
    if (domain !== null) {
      this.view.time = domain;
      this.render();
    }
  }

  // Shows a new time range and loads it, unless every one of its samples is here already.
  showTime(domain, fromKeys = false) {
    if (domain === null) {
      return;
    }

    this.refit = false;
    this.previewTime(domain);
    const range = rangeOf(domain);
    if (holds(this.series, range)) {
      this.loader.cancel();
      this.parts.status.textContent = "";
    } else {
      this.fetch(range, fromKeys ? KEY_PAUSE : 0);
    }
  }

  showValue(domain) {
    this.view.fixedValue = domain;
    this.render();
  }

  // Back to the range of the page's form, with both scales fitted.
  reset() {
    this.refit = true;
    this.view.fixedValue = null;
    this.mark(null);
    this.fetch(this.initial);
  }

  pointAt(time) {
    this.pointItem(nearest(this.series, time));
  }

  pointItem(index, announce = false) {
    this.view.cursor = index;
    const item = this.series.items[this.view.cursor];
    this.parts.readout.setAttribute("aria-live", announce ? "polite" : "off");
    this.parts.readout.textContent = item === undefined ? emptyText(this.series) : describe(this.series, this.view.type, item);
    if (this.anchored !== null && item !== undefined) {
      this.view.selected = [this.anchored, middle(this.series, item)];
    }

    this.render();
  }

  step(direction) {
    const { items } = this.series;
    if (items.length === 0) {
      return;
    }

    const seen = (index) => items[index] !== undefined && overlaps(this.series, items[index], this.view.time);
    const centre = (this.view.time[0] + this.view.time[1]) / 2;
    const next = seen(this.view.cursor) ? this.view.cursor + direction : nearest(this.series, centre);
    this.pointItem(seen(next) ? next : this.view.cursor, true);
  }

  mark(times) {
    this.view.selected = times;
    if (times === null) {
      this.anchored = null;
    }

    this.render();
  }

  // Enter once marks where a selection starts, Enter again selects up to the pointed item.
  anchor() {
    const item = this.series.items[this.view.cursor];
    if (item === undefined) {
      return;
    }

    if (this.anchored === null) {
      this.anchored = middle(this.series, item);
      this.parts.status.textContent = "Start of the range marked. Move to its end and press Enter again.";
      return;
    }

    const ends = [this.anchored, middle(this.series, item)].sort((a, b) => a - b);
    this.mark(null);
    this.parts.status.textContent = "";
    if (ends[1] > ends[0]) {
      this.showTime([ends[0], ends[1] + 1]);
    }
  }
}

/**
 * Starts an explorer in root, whose children carry data-part names. source(range, signal) returns a series answer;
 * range is { fromUs, beforeUs }, either null for open. loaded() runs after the first answer.
 */
export function createExplorer(root, source, { range, type, loaded }) {
  const find = (name) => root.querySelector(`[data-part="${name}"]`);
  const parts = Object.fromEntries(["chart", "plot", "xAxis", "yAxis", "readout", "status", "notes", "shown", "table"].map((n) => [n, find(n)]));
  parts.root = root;
  const explorer = new Explorer(parts, source, range, type, () => {
    parts.chart.hidden = false;
    loaded?.();
  });
  listenToPointer(parts, explorer);
  listenToKeys(parts, root.querySelectorAll("button[data-do]"), explorer);
  new ResizeObserver(() => explorer.render()).observe(parts.plot);
  root.hidden = false;
  parts.chart.hidden = false;
  explorer.start();
  return explorer;
}
