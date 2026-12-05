// Draws the map on a canvas: tiles or a plain surface, the accuracy circles, the line in time order and the points.
import { isTrackLeg } from "./points.js";
import { figure, figureOf, paintRoutes } from "./routes.js";
import { latitudeOf, metresPerPixel, scaleBar, visibleTiles } from "./tiles.js";

const ON_TILES = { surface: "#e8eeee", ink: "#102326", halo: "#ffffff", line: "#0b4f8a", significantChange: "#0b4f8a", visitArrival: "#116b2b", visitDeparture: "#a34100", wifiChange: "#6b2d91", activity: "#0b4f8a", regionExit: "#a34100", other: "#444444", route: "#a3156b" };

/** The colours: fixed ones on tiles, which are light in either theme, else the theme's own. */
export function colours(canvas, tiled) {
  if (tiled) {
    return ON_TILES;
  }

  const style = getComputedStyle(canvas);
  const named = (name) => style.getPropertyValue(name).trim();
  const accent = named("--accent");
  return { ...ON_TILES, surface: named("--surface"), ink: named("--ink"), halo: named("--surface"), line: accent, significantChange: accent, visitArrival: named("--ok-ink"), visitDeparture: named("--danger"), wifiChange: named("--ink"), activity: accent, regionExit: named("--danger"), other: named("--muted"), route: named("--route") };
}

const SHAPES = {
  significantChange: (c, x, y) => c.arc(x, y, 5, 0, 2 * Math.PI),
  visitArrival: (c, x, y) => c.rect(x - 5, y - 5, 10, 10),
  visitDeparture: (c, x, y) => {
    c.moveTo(x, y - 7);
    c.lineTo(x + 6.5, y + 5);
    c.lineTo(x - 6.5, y + 5);
    c.closePath();
  },
  wifiChange: (c, x, y) => {
    c.moveTo(x, y - 7);
    c.lineTo(x + 7, y);
    c.lineTo(x, y + 7);
    c.lineTo(x - 7, y);
    c.closePath();
  },
  activity: (c, x, y) => c.arc(x, y, 2.5, 0, 2 * Math.PI),
  regionExit: (c, x, y) => {
    c.moveTo(x, y + 7);
    c.lineTo(x + 6.5, y - 5);
    c.lineTo(x - 6.5, y - 5);
    c.closePath();
  },
  other: (c, x, y) => c.arc(x, y, 3.5, 0, 2 * Math.PI),
};

function background(context, scene) {
  const { size, view, layer, colour } = scene;
  context.fillStyle = colour.surface;
  context.fillRect(0, 0, ...size);
  if (layer === null) {
    return;
  }

  for (const tile of visibleTiles(view, size)) {
    const image = layer.get(tile, scene.ask);
    if (image !== null) {
      context.drawImage(image, tile.left, tile.top, tile.side + 0.5, tile.side + 0.5);
    }
  }
}

function circles(context, scene) {
  const { points, screen, selected, view, colour } = scene;
  points.forEach((point, i) => {
    const radius = (point.accuracy ?? 0) / metresPerPixel(point.latitude, view.zoom);
    if (radius > 6) {
      context.beginPath();
      context.arc(...screen[i], radius, 0, 2 * Math.PI);
      context.globalAlpha = i === selected ? 0.22 : 0.06;
      context.fillStyle = colour.line;
      context.fill();
      context.globalAlpha = i === selected ? 0.9 : 0.3;
      context.strokeStyle = colour.line;
      context.lineWidth = 1;
      context.stroke();
      context.globalAlpha = 1;
    }
  });
}

// A small head in the middle of a leg that is long enough, pointing the way time went.
function arrow(context, [ax, ay], [bx, by]) {
  if (Math.hypot(bx - ax, by - ay) < 48) {
    return;
  }

  const angle = Math.atan2(by - ay, bx - ax);
  const [x, y] = [(ax + bx) / 2, (ay + by) / 2];
  context.beginPath();
  for (const turn of [2.6, -2.6]) {
    context.moveTo(x, y);
    context.lineTo(x + 8 * Math.cos(angle + turn), y + 8 * Math.sin(angle + turn));
  }

  context.stroke();
}

// The line in time order; legs between two track points are thinner and carry no arrow.
function track(context, { points, screen, colour }) {
  context.lineCap = "round";
  for (const [style, width, thin] of [[colour.halo, 5, 3], [colour.line, 2, 1]]) {
    context.strokeStyle = style;
    screen.slice(1).forEach((to, i) => {
      context.lineWidth = isTrackLeg(points, i) ? thin : width;
      context.beginPath();
      context.moveTo(...screen[i]);
      context.lineTo(...to);
      context.stroke();
    });
  }

  screen.slice(1).forEach((to, i) => isTrackLeg(points, i) || arrow(context, screen[i], to));
}

function markers(context, { points, screen, selected, colour }) {
  const order = points.map((_, i) => i).filter((i) => i !== selected);
  for (const i of selected >= 0 ? [...order, selected] : order) {
    if (figureOf(points[i].kind) !== null) {
      figure(context, figureOf(points[i].kind), screen[i], colour);
      continue;
    }

    context.beginPath();
    (SHAPES[points[i].kind] ?? SHAPES.other)(context, ...screen[i]);
    context.fillStyle = colour[points[i].kind] ?? colour.other;
    context.fill();
    context.strokeStyle = i === selected ? colour.ink : colour.halo;
    context.lineWidth = i === selected ? 3 : 1.5;
    context.stroke();
  }
}

function ruler(context, { size, view, colour }) {
  const { pixels, text } = scaleBar(latitudeOf(view.y), view.zoom);
  const y = size[1] - 12;
  context.fillStyle = colour.halo;
  context.fillRect(6, y - 18, Math.max(pixels, 44) + 12, 24);
  context.fillStyle = colour.ink;
  context.fillRect(12, y, pixels, 2);
  context.font = "12px system-ui, sans-serif";
  context.fillText(text, 12, y - 5);
}

/** scene: { size, view, layer (or null), ask, colour, points, screen (their screen positions), selected, and the routes' (see routes.js) }. */
export function paint(context, scene) {
  background(context, scene);
  circles(context, scene);
  track(context, scene);
  markers(context, scene);
  if (scene.routes?.length > 0) {
    paintRoutes(context, scene);
  }

  ruler(context, scene);
}
