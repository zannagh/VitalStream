// Mouse, pen and touch: drag an axis to scale it, drag in the plot to select a time range, point to read a value.
import { boundedTime, boundedValue, dragFactor, fromPixel, selection, zoomAround } from "./scale.js";

const SLOP = 5;

const position = (surface, event) => {
  const box = surface.getBoundingClientRect();
  return { x: event.clientX - box.left, y: event.clientY - box.top, width: box.width, height: box.height };
};

// One drag at a time per surface, from pointer down to up. A cancelled one (the page scrolled) leaves nothing behind.
function dragging(surface, { start, move, end, cancel, hover }) {
  let drag = null;
  surface.addEventListener("pointerdown", (event) => {
    if (event.button !== 0 || !event.isPrimary) {
      return;
    }

    drag = start(position(surface, event));
    if (drag !== null) {
      surface.setPointerCapture(event.pointerId);
    }
  });
  surface.addEventListener("pointermove", (event) => {
    if (drag !== null) {
      move(drag, position(surface, event));
    } else {
      hover?.(position(surface, event));
    }
  });
  surface.addEventListener("pointerup", (event) => {
    if (drag !== null) {
      end(drag, position(surface, event));
      drag = null;
    }
  });
  surface.addEventListener("pointercancel", () => {
    if (drag !== null) {
      cancel(drag);
      drag = null;
    }
  });
}

function timeAxis(surface, chart) {
  dragging(surface, {
    start: (at) => (chart.time() === null ? null : { x: at.x, domain: chart.time(), anchor: fromPixel(chart.time(), at.width, at.x) }),
    move: (drag, at) => chart.previewTime(boundedTime(zoomAround(drag.domain, drag.anchor, dragFactor(at.x - drag.x)))),
    end: (drag, at) => {
      if (Math.abs(at.x - drag.x) >= SLOP) {
        chart.showTime(boundedTime(zoomAround(drag.domain, drag.anchor, dragFactor(at.x - drag.x))));
      } else {
        chart.previewTime(drag.domain);
      }
    },
    cancel: (drag) => chart.previewTime(drag.domain),
  });
  surface.addEventListener("dblclick", () => chart.reset());
}

function valueAxis(surface, chart) {
  const scaled = (drag, at) => boundedValue(zoomAround(drag.domain, drag.anchor, dragFactor(drag.y - at.y)));
  dragging(surface, {
    start: (at) => (chart.value() === null ? null : { y: at.y, domain: chart.value(), anchor: fromPixel(chart.value(), at.height, at.height - at.y) }),
    move: (drag, at) => chart.showValue(scaled(drag, at)),
    end: () => {},
    cancel: (drag) => chart.showValue(drag.domain),
  });
  surface.addEventListener("dblclick", () => chart.showValue(null));
}

function plotArea(surface, chart) {
  const point = (at) => chart.pointAt(fromPixel(chart.time(), at.width, at.x));
  dragging(surface, {
    start: (at) => (chart.time() === null ? null : { x: at.x }),
    move: (drag, at) => {
      if (Math.abs(at.x - drag.x) >= SLOP) {
        chart.mark([drag.x, at.x].map((x) => fromPixel(chart.time(), at.width, Math.min(at.width, Math.max(0, x)))));
      }
    },
    end: (drag, at) => {
      chart.mark(null);
      if (Math.abs(at.x - drag.x) >= SLOP) {
        chart.showTime(selection(chart.time(), at.width, drag.x, at.x));
      } else {
        point(at);
      }
    },
    cancel: () => chart.mark(null),
    hover: (at) => {
      if (chart.time() !== null) {
        point(at);
      }
    },
  });
  surface.addEventListener("dblclick", () => chart.reset());
}

export function listenToPointer(parts, chart) {
  timeAxis(parts.xAxis, chart);
  valueAxis(parts.yAxis, chart);
  plotArea(parts.plot, chart);
}
