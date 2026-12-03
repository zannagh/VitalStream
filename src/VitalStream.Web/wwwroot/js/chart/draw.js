// Draws the plot and its two axes for one state of the view.
import { element, marks } from "./marks.js";
import { emptyText } from "./notes.js";
import { toPixel } from "./scale.js";
import { categoryLabel, middle, overlaps, unloaded } from "./series.js";
import { timeTicks, valueText, valueTicks } from "./ticks.js";

function size(svg) {
  const box = svg.getBoundingClientRect();
  const [width, height] = [Math.max(1, box.width), Math.max(1, box.height)];
  svg.setAttribute("viewBox", `0 0 ${width} ${height}`);
  return [width, height];
}

function yTicks(series, type, value, height) {
  const ticks = valueTicks(value, Math.max(2, Math.floor(height / 45)));
  if (!series.category) {
    return ticks.map((at) => ({ at, label: valueText(at) }));
  }

  return ticks.filter(Number.isInteger).map((at) => ({ at, label: categoryLabel(type, at) ?? valueText(at) }));
}

function drawAxes(parts, series, view, [width, height]) {
  const [yWidth, yHeight] = size(parts.yAxis);
  const values = yTicks(series, view.type, view.value, height);
  const y = (v) => height - toPixel(view.value, height, v);
  parts.yAxis.replaceChildren(...values.map((tick) =>
    element("text", { class: "chart-tick", x: yWidth - 6, y: Math.min(yHeight - 4, Math.max(10, y(tick.at) + 4)), "text-anchor": "end" }, tick.label)));
  size(parts.xAxis);
  const times = timeTicks(view.time, Math.max(2, Math.floor(width / 110)));
  const x = (t) => toPixel(view.time, width, t);
  parts.xAxis.replaceChildren(...times.map((tick) =>
    element("text", { class: "chart-tick", x: Math.min(width - 24, Math.max(24, x(tick.at))), y: 16, "text-anchor": "middle" }, tick.label)));
  return [
    ...values.map((tick) => element("path", { class: "chart-grid", d: `M0 ${y(tick.at)}H${width}` })),
    ...times.map((tick) => element("path", { class: "chart-grid", d: `M${x(tick.at)} 0V${height}` })),
  ];
}

function overlays(series, view, x, y, height) {
  const result = [];
  const item = series.items[view.cursor];
  if (item !== undefined && overlaps(series, item, view.time)) {
    const at = x(middle(series, item, view.time[0]));
    result.push(element("path", { class: "chart-cursor", d: `M${at} 0V${height}` }));
    result.push(element("circle", { class: "chart-pointed", cx: at, cy: y(item.value), r: 5 }));
  }

  if (view.selected !== null) {
    const [from, to] = [Math.min(...view.selected), Math.max(...view.selected)];
    result.push(element("rect", { class: "chart-selection", x: x(from), y: 0, width: Math.max(1, x(to) - x(from)), height }));
  }

  return result;
}

/**
 * Draws series into parts ({ plot, xAxis, yAxis }) for view: { time, value, type, cursor (item index or -1), selected
 * (two times or null) }.
 */
export function draw(parts, series, view) {
  const [width, height] = size(parts.plot);
  const x = (t) => toPixel(view.time, width, t);
  const y = (v) => height - toPixel(view.value, height, v);
  const grid = drawAxes(parts, series, view, [width, height]);
  const shade = unloaded(series, view.time).map(([from, to]) =>
    element("rect", { class: "chart-unloaded", x: x(from), y: 0, width: Math.max(0, x(to) - x(from)), height }));
  const empty = emptyText(series);
  const message = empty === null ? [] : [element("text", { class: "chart-empty", x: width / 2, y: height / 2, "text-anchor": "middle" }, empty)];
  parts.plot.replaceChildren(...shade, ...grid, ...marks(series, x, y, view.time[0]), ...overlays(series, view, x, y, height), ...message);
}
