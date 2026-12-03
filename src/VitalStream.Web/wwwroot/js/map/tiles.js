// The maths of a Web Mercator tile map. A world position is [x, y] with the whole world in [0, 1] both ways; a view
// is { x, y, zoom }: the world position in the middle and the zoom, where the world is 256 * 2^zoom pixels wide.

export const TILE = 256;
export const MIN_ZOOM = 1;
export const MAX_ZOOM = 19;
const FIT_ZOOM = 16;
const EDGE = 85.05112878;
const EQUATOR_METRES = 40075016.686;

const clamp = (value, low, high) => Math.min(high, Math.max(low, value));

export function project(latitude, longitude) {
  const sine = Math.sin((clamp(latitude, -EDGE, EDGE) * Math.PI) / 180);
  return [(longitude + 180) / 360, 0.5 - Math.log((1 + sine) / (1 - sine)) / (4 * Math.PI)];
}

export const latitudeOf = (y) => (Math.atan(Math.sinh(Math.PI * (1 - 2 * y))) * 180) / Math.PI;

export const worldPixels = (zoom) => TILE * 2 ** zoom;

export function metresPerPixel(latitude, zoom) {
  return (EQUATOR_METRES * Math.cos((clamp(latitude, -EDGE, EDGE) * Math.PI) / 180)) / worldPixels(zoom);
}

/** The world positions of points, kept together across the date line: east of it they continue past 1. */
export function projectAll(points) {
  const world = points.map((p) => project(p.latitude, p.longitude));
  const xs = world.map(([x]) => x);
  const wraps = xs.length > 0 && Math.max(...xs) - Math.min(...xs) > 0.5;
  return wraps ? world.map(([x, y]) => [x < 0.5 ? x + 1 : x, y]) : world;
}

export const toScreen = (view, [width, height], [x, y]) => {
  const scale = worldPixels(view.zoom);
  return [(x - view.x) * scale + width / 2, (y - view.y) * scale + height / 2];
};

export const toWorld = (view, [width, height], [px, py]) => {
  const scale = worldPixels(view.zoom);
  return [view.x + (px - width / 2) / scale, view.y + (py - height / 2) / scale];
};

/** The view that shows every point, with the accuracy around it (up to 5 km), as close as street level. */
export function fit(points, size, padding = 32) {
  const world = projectAll(points);
  let [left, top, right, bottom] = [Infinity, Infinity, -Infinity, -Infinity];
  world.forEach(([x, y], i) => {
    const around = Math.min(points[i].accuracy ?? 0, 5000) / (EQUATOR_METRES * Math.cos((points[i].latitude * Math.PI) / 180) || 1);
    [left, top] = [Math.min(left, x - around), Math.min(top, y - around)];
    [right, bottom] = [Math.max(right, x + around), Math.max(bottom, y + around)];
  });
  if (world.length === 0) {
    return { x: 0.5, y: 0.5, zoom: MIN_ZOOM };
  }

  const room = size.map((length) => Math.max(1, length - 2 * padding));
  const zooms = [right - left, bottom - top].map((span, i) => (span > 0 ? Math.log2(room[i] / (span * TILE)) : FIT_ZOOM));
  return { x: (left + right) / 2, y: (top + bottom) / 2, zoom: clamp(Math.min(...zooms), MIN_ZOOM, FIT_ZOOM) };
}

export const pan = (view, dx, dy) => {
  const scale = worldPixels(view.zoom);
  return { ...view, x: view.x - dx / scale, y: clamp(view.y - dy / scale, 0, 1) };
};

/** Zooms by steps (one doubles) keeping the world position under a screen point where it is. */
export function zoomAt(view, size, screen, steps) {
  const zoom = clamp(view.zoom + steps, MIN_ZOOM, MAX_ZOOM);
  const [x, y] = toWorld(view, size, screen);
  const scale = worldPixels(zoom);
  return { zoom, x: x - (screen[0] - size[0] / 2) / scale, y: clamp(y - (screen[1] - size[1] / 2) / scale, 0, 1) };
}

/** The tiles a view shows, and only those: each with its address numbers and its place on the screen. */
export function visibleTiles(view, size) {
  const z = clamp(Math.round(view.zoom), 0, MAX_ZOOM);
  const count = 2 ** z;
  const side = worldPixels(view.zoom) / count;
  const [left, top] = toWorld(view, size, [0, 0]).map((value) => Math.floor(value * count));
  const [right, bottom] = toWorld(view, size, size).map((value) => Math.ceil(value * count) - 1);
  const tiles = [];
  for (let row = Math.max(0, top); row <= Math.min(count - 1, bottom); row++) {
    for (let column = left; column <= right; column++) {
      const [screenX, screenY] = toScreen(view, size, [column / count, row / count]);
      tiles.push({ z, x: ((column % count) + count) % count, y: row, left: screenX, top: screenY, side });
    }
  }

  return tiles;
}

export const tileUrl = (template, { z, x, y }) => template.replace("{z}", z).replace("{x}", x).replace("{y}", y);

/** A round distance that fits in at most the given pixels, as { pixels, text }. */
export function scaleBar(latitude, zoom, longest = 120) {
  const per = metresPerPixel(latitude, zoom);
  const most = per * longest;
  const power = 10 ** Math.floor(Math.log10(most));
  const metres = ([5, 2, 1].find((m) => m * power <= most) ?? 1) * power;
  return { pixels: metres / per, text: metres >= 1000 ? `${metres / 1000} km` : `${Number(metres.toPrecision(1))} m` };
}
