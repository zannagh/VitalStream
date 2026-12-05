// The map's state: the view and the point being read. Tiles are asked for only once the view has rested a moment, so
// zooming through levels does not fetch every level on the way.
import { listen } from "./input.js";
import { createLayer } from "./layer.js";
import { colours, paint } from "./paint.js";
import { describe, hit, readPoints } from "./points.js";
import { describeRoute, readRoutes } from "./routes.js";
import { imageStatus } from "./status.js";
import { fit, pan, projectAll, tileUrl, toScreen, zoomAt } from "./tiles.js";

const REST = 200;

class LocationMap {
  view = null;
  selected = -1;
  size = [1, 1];
  timer = null;

  constructor(parts, points, template, routes = []) {
    this.parts = parts;
    this.points = points;
    this.routes = routes;
    // One projection for both, so that a day across the date line wraps them alike.
    this.everything = [...points, ...routes.flatMap((route) => route.points)];
    const world = projectAll(this.everything);
    this.world = world.slice(0, points.length);
    let at = points.length;
    this.routeWorld = routes.map((route) => world.slice(at, (at += route.points.length)));
    this.template = template;
    this.host = template === "" ? "" : new URL(template).host;
    this.layer = null;
  }

  // Only on the viewer's own tap, anew on every page view: until then no other server hears of the map.
  loadImages() {
    if (this.template !== "" && this.layer === null) {
      this.layer = createLayer(this.template, tileUrl, () => this.draw(false));
      this.moved();
    }
  }

  retryImages() {
    if (this.layer !== null && this.layer.failed() > 0) {
      this.layer.retry();
      this.moved();
    }
  }

  resize() {
    const { canvas } = this.parts;
    const box = canvas.getBoundingClientRect();
    const ratio = window.devicePixelRatio || 1;
    this.size = [Math.max(1, box.width), Math.max(1, box.height)];
    [canvas.width, canvas.height] = this.size.map((length) => Math.round(length * ratio));
    canvas.getContext("2d").setTransform(ratio, 0, 0, ratio, 0, 0);
    this.view ??= fit(this.everything, this.size);
    this.moved();
  }

  moved() {
    clearTimeout(this.timer);
    this.timer = setTimeout(() => this.draw(true), REST);
    this.draw(false);
  }

  screen() {
    return this.world.map((position) => toScreen(this.view, this.size, position));
  }

  // ask: whether tiles missing in this view may be requested now.
  draw(ask) {
    const { canvas, status, retry } = this.parts;
    paint(canvas.getContext("2d"), {
      size: this.size, view: this.view, layer: this.layer, ask, colour: colours(canvas, this.layer !== null),
      points: this.points, screen: this.screen(), selected: this.selected,
      routes: this.routes, routeScreen: this.routeWorld.map((line) => line.map((position) => toScreen(this.view, this.size, position))),
    });
    const text = imageStatus(this.layer, this.host);
    if (text !== null && status.textContent !== text) {
      status.textContent = text;
    }

    if (retry) {
      // Stays in its place once there are images, so that neither the map nor the focus moves.
      retry.hidden = this.layer === null;
      retry.setAttribute("aria-disabled", String(this.layer === null || this.layer.failed() === 0));
    }
  }

  pan(dx, dy) {
    this.view = pan(this.view, dx, dy);
    this.moved();
  }

  zoom(steps, at = [this.size[0] / 2, this.size[1] / 2]) {
    this.view = zoomAt(this.view, this.size, at, steps);
    this.moved();
  }

  fit() {
    this.view = fit(this.everything, this.size);
    this.moved();
  }

  select(index) {
    this.selected = index;
    this.parts.readout.textContent = describe(this.points, index);
    this.draw(false);
  }

  // A tap or the mouse over the map: read the point there, if there is one. Hovering away keeps the last one.
  point(at) {
    const found = hit(this.screen(), at);
    if (found >= 0 && found !== this.selected) {
      this.select(found);
      return;
    }

    const route = hit(this.routeWorld.map((line) => toScreen(this.view, this.size, line[0])), at);
    if (found < 0 && route >= 0) {
      this.parts.readout.textContent = describeRoute(this.routes[route]);
    }
  }

  // The next or previous point in time, brought into view.
  step(direction) {
    if (this.points.length === 0) {
      return;
    }

    const first = direction > 0 ? 0 : this.points.length - 1;
    const next = this.selected < 0 ? first : Math.min(this.points.length - 1, Math.max(0, this.selected + direction));
    const [x, y] = toScreen(this.view, this.size, this.world[next]);
    const outside = x < 24 || y < 24 || x > this.size[0] - 24 || y > this.size[1] - 24;
    this.select(next);
    if (outside) {
      this.view = { ...this.view, x: this.world[next][0], y: this.world[next][1] };
      this.moved();
    }
  }
}

/** Starts the map in root, a section that lists its points and names its tile source (data-tiles, empty for none). */
export function createMap(root) {
  const find = (name) => root.querySelector(`[data-part="${name}"]`);
  const points = readPoints(find("points").children);
  const routes = readRoutes(find("routes")?.children ?? []);
  const parts = { canvas: find("canvas"), readout: find("readout"), status: find("status"), retry: find("retry") };
  const map = new LocationMap(parts, points, root.dataset.tiles ?? "", routes);
  map.resize();
  listen(parts.canvas, root.querySelectorAll("button[data-do]"), map);
  find("load")?.addEventListener("click", () => {
    map.loadImages();
    find("consent").hidden = true;
    parts.canvas.focus({ preventScroll: true });
    find("load").hidden = true;
  });
  find("retry")?.addEventListener("click", () => map.retryImages());
  new ResizeObserver(() => map.resize()).observe(parts.canvas);
  window.matchMedia("(prefers-color-scheme: dark)").addEventListener("change", () => map.draw(false));
  const said = routes.length === 0 ? "" : ` ${routes.length === 1 ? "1 workout route" : `${routes.length} workout routes`}: ${routes.map((r) => r.label).join("; ")}.`;
  parts.readout.textContent = (points.length === 1 ? describe(points, 0) : `${points.length} points. Point at one to read it.`) + said;
  return map;
}
