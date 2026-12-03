// Just enough of the page for the chart to run without a browser: elements, listeners and a fixed size.
export class FakeElement {
  attributes = new Map();
  children = [];
  listeners = {};
  dataset = {};
  textContent = "";
  value = "";
  hidden = false;

  constructor(name) { this.name = name; }

  setAttribute(key, value) { this.attributes.set(key, String(value)); }

  getBoundingClientRect() { return { left: 0, top: 0, width: 1000, height: 200 }; }

  replaceChildren(...children) { this.children = children; }

  addEventListener(type, listener) { (this.listeners[type] ??= []).push(listener); }

  setPointerCapture() {}

  fire(type, event = {}) {
    for (const listener of this.listeners[type] ?? []) {
      listener({ button: 0, isPrimary: true, pointerId: 1, clientX: 0, clientY: 0, preventDefault() {}, ...event });
    }
  }
}

/** The explorer's frame, with its parts by name and its buttons. */
export function fakeFrame() {
  const parts = {};
  const buttons = ["zoom-in", "zoom-out", "earlier", "later", "reset"].map((name) => Object.assign(new FakeElement("button"), { dataset: { do: name } }));
  const root = new FakeElement("section");
  root.querySelector = (selector) => (parts[selector.match(/data-part="(\w+)"/)[1]] ??= new FakeElement("part"));
  root.querySelectorAll = () => buttons;
  return { root, parts, buttons };
}

export function installDom() {
  globalThis.document = {
    createElement: (name) => new FakeElement(name),
    createElementNS: (_, name) => new FakeElement(name),
  };
  globalThis.ResizeObserver = class { observe() {} };
}
