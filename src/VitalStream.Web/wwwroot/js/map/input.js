// Mouse, pen, touch, wheel and keys on the map, and its buttons.

const STEP = 80;

export const ACTIONS = {
  "zoom-in": (map) => map.zoom(1),
  "zoom-out": (map) => map.zoom(-1),
  fit: (map) => map.fit(),
  next: (map) => map.step(1),
  previous: (map) => map.step(-1),
};

const KEYS = {
  ArrowLeft: (map) => map.pan(STEP, 0),
  ArrowRight: (map) => map.pan(-STEP, 0),
  ArrowUp: (map) => map.pan(0, STEP),
  ArrowDown: (map) => map.pan(0, -STEP),
  "+": ACTIONS["zoom-in"],
  "=": ACTIONS["zoom-in"],
  "-": ACTIONS["zoom-out"],
  0: ACTIONS.fit,
  n: ACTIONS.next,
  p: ACTIONS.previous,
};

export const keyAction = ({ key, ctrlKey, metaKey, altKey }) => (ctrlKey || metaKey || altKey ? null : KEYS[key] ?? null);

const at = (canvas, event) => {
  const box = canvas.getBoundingClientRect();
  return [event.clientX - box.left, event.clientY - box.top];
};

const middle = ([a, b]) => [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2];
const apart = ([a, b]) => Math.max(1, Math.hypot(a[0] - b[0], a[1] - b[1]));

// One finger or the mouse drags, two fingers pinch; a press that did not move is a tap.
function pointers(canvas, map) {
  const held = new Map();
  let moved = 0;
  const lift = (event, tap) => {
    if (held.delete(event.pointerId) && held.size === 0 && tap && moved < 6) {
      map.point(at(canvas, event));
    }
  };
  canvas.addEventListener("pointerdown", (event) => {
    if (event.button === 0) {
      moved = held.size === 0 ? 0 : Infinity;
      held.set(event.pointerId, at(canvas, event));
      canvas.setPointerCapture(event.pointerId);
    }
  });
  canvas.addEventListener("pointermove", (event) => {
    const before = held.get(event.pointerId);
    if (before === undefined) {
      if (event.pointerType === "mouse") {
        map.point(at(canvas, event), true);
      }

      return;
    }

    const were = [...held.values()];
    const now = at(canvas, event);
    held.set(event.pointerId, now);
    moved += Math.hypot(now[0] - before[0], now[1] - before[1]);
    const are = [...held.values()];
    if (are.length === 1) {
      map.pan(now[0] - before[0], now[1] - before[1]);
    } else if (are.length === 2) {
      const [from, to] = [middle(were), middle(are)];
      map.pan(to[0] - from[0], to[1] - from[1]);
      map.zoom(Math.log2(apart(are) / apart(were)), to);
    }
  });
  canvas.addEventListener("pointerup", (event) => lift(event, true));
  canvas.addEventListener("pointercancel", (event) => lift(event, false));
}

export function listen(canvas, buttons, map) {
  pointers(canvas, map);
  canvas.addEventListener("dblclick", (event) => map.zoom(1, at(canvas, event)));
  // The plain wheel scrolls the page past the map. A pinch on a trackpad arrives as a wheel with Ctrl.
  canvas.addEventListener("wheel", (event) => {
    if (!event.ctrlKey && !event.metaKey) {
      return;
    }

    event.preventDefault();
    const pixels = event.deltaMode === 0 ? event.deltaY : event.deltaY * 30;
    map.zoom(Math.max(-1, Math.min(1, -pixels / 200)), at(canvas, event));
  }, { passive: false });
  canvas.addEventListener("keydown", (event) => {
    const action = keyAction(event);
    if (action !== null) {
      event.preventDefault();
      action(map);
    }
  });
  for (const button of buttons) {
    button.addEventListener("click", () => ACTIONS[button.dataset.do](map));
  }
}
