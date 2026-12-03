// The keyboard on the focused plot, and the buttons, which do the same for those who do not drag.
import { boundedTime, boundedValue, shift, zoomCentre } from "./scale.js";

const zoomTime = (chart, factor) => chart.showTime(boundedTime(zoomCentre(chart.time(), factor)), true);
const zoomValue = (chart, factor) => chart.showValue(boundedValue(zoomCentre(chart.value(), factor)));
const pan = (chart, fraction) => chart.showTime(boundedTime(shift(chart.time(), fraction)), true);

export const ACTIONS = {
  "zoom-in": (chart) => zoomTime(chart, 0.5),
  "zoom-out": (chart) => zoomTime(chart, 2),
  earlier: (chart) => pan(chart, -0.5),
  later: (chart) => pan(chart, 0.5),
  reset: (chart) => chart.reset(),
};

/** What a key does, as a function of the chart, or null for a key the chart leaves alone. */
export function keyAction({ key, shiftKey, ctrlKey, metaKey, altKey }) {
  if (ctrlKey || metaKey || altKey) {
    return null;
  }

  const keys = {
    ArrowLeft: shiftKey ? ACTIONS.earlier : (chart) => chart.step(-1),
    ArrowRight: shiftKey ? ACTIONS.later : (chart) => chart.step(1),
    ArrowUp: (chart) => zoomValue(chart, 0.8),
    ArrowDown: (chart) => zoomValue(chart, 1.25),
    "+": ACTIONS["zoom-in"],
    "=": ACTIONS["zoom-in"],
    "-": ACTIONS["zoom-out"],
    0: ACTIONS.reset,
    Enter: (chart) => chart.anchor(),
    Escape: (chart) => chart.mark(null),
  };
  return keys[key] ?? null;
}

export function listenToKeys(parts, buttons, chart) {
  parts.plot.addEventListener("keydown", (event) => {
    const action = keyAction(event);
    if (action !== null && chart.time() !== null) {
      event.preventDefault();
      action(chart);
    }
  });
  for (const button of buttons) {
    const action = ACTIONS[button.dataset.do];
    button.addEventListener("click", () => {
      // Reset also works with nothing loaded: it is how a failed load is tried again.
      if (action === ACTIONS.reset || chart.time() !== null) {
        action(chart);
      }
    });
  }
}
