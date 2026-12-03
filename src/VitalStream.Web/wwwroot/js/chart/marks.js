// The data marks of the plot, as SVG elements built from numbers only.
import { middle, runs } from "./series.js";

export function element(name, attributes = {}, text) {
  const node = document.createElementNS("http://www.w3.org/2000/svg", name);
  for (const [key, value] of Object.entries(attributes)) {
    node.setAttribute(key, value);
  }

  if (text !== undefined) {
    node.textContent = text;
  }

  return node;
}

const path = (points) => points.map(([x, y], i) => `${i === 0 ? "M" : "L"}${x.toFixed(1)} ${y.toFixed(1)}`).join("");

const dot = (x, y) => element("circle", { class: "chart-dot", cx: x.toFixed(1), cy: y.toFixed(1), r: 3 });

function lineRun(series, run, x, y, dots, low) {
  const line = run.map((item) => [x(middle(series, item, low)), y(item.value)]);
  const result = [];
  if (series.bucketed && run.length > 1) {
    const upper = run.map((item) => [x(middle(series, item)), y(item.max)]);
    const lower = run.map((item) => [x(middle(series, item)), y(item.min)]).reverse();
    result.push(element("path", { class: "chart-band", d: `${path(upper)}${path(lower).replace("M", "L")}Z` }));
  } else if (series.bucketed) {
    const at = x(middle(series, run[0]));
    result.push(element("path", { class: "chart-spread", d: path([[at, y(run[0].min)], [at, y(run[0].max)]]) }));
  }

  if (run.length > 1) {
    result.push(element("path", { class: "chart-line", d: path(line) }));
  }

  if (dots || run.length === 1) {
    result.push(...line.map(([px, py]) => dot(px, py)));
  }

  return result;
}

// A category is a state that lasts: a bar from start to end at its code, or in a bucket the codes it spans.
function bar(series, item, x, y) {
  if (series.bucketed) {
    const top = y(item.max) - 3;
    return element("rect", { class: "chart-bar", x: x(item.at), y: top, width: Math.max(2, x(item.end) - x(item.at) - 1), height: y(item.min) - top + 3 });
  }

  const width = Math.max(3, x(item.end) - x(item.at));
  return element("rect", { class: "chart-bar", x: x(item.at), y: y(item.value) - 4, width, height: 8 });
}

/** The series drawn with the given pixel positions of times and values, in a view that starts at the time low. */
export function marks(series, x, y, low) {
  if (series.category) {
    return series.items.map((item) => bar(series, item, x, y));
  }

  const dots = !series.bucketed && series.items.length <= 120;
  return runs(series).flatMap((run) => lineRun(series, run, x, y, dots, low));
}
