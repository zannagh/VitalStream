// The day's workout routes: each its own layer, a thick dashed line from a running figure at its start to a walking
// figure at its end, with its label beside the start. The figures are the timeline's (Maps/WorkoutIcons.cs).

export const RUNNING = "M17 4a2 2 0 1 1-4 0a2 2 0 1 1 4 0ZM14 7l-3 6M7 9l4-2l3 3l3 1M11 13l4 3l-1 5M11 13l-3 4H4";
export const WALKING = "M15 4a2 2 0 1 1-4 0a2 2 0 1 1 4 0ZM13 7v7M9 12l4-4l3 4M13 14l-3 7M13 14l3 7";

/** The routes of the page's list: a label and "latitude,longitude" pairs separated by spaces. Unusable pairs are left out. */
export const readRoutes = (items) => [...items].map(({ dataset }) => ({
  label: dataset.label,
  points: dataset.path.split(" ").map((pair) => pair.split(",").map(Number))
    .filter(([latitude, longitude]) => Number.isFinite(latitude) && Number.isFinite(longitude))
    .map(([latitude, longitude]) => ({ latitude, longitude, accuracy: null })),
})).filter((route) => route.points.length > 0);

/** What the readout says of a route's start, for a hit on it. */
export const describeRoute = (route) => `Workout route: ${route.label}, ${route.points.length} points. Running figure: start; walking figure: end.`;

/** The figure a phone's workout event is drawn with, or null for any other kind. */
export const figureOf = (kind) => ({ workoutStart: RUNNING, workoutEnd: WALKING })[kind] ?? null;

/** A figure on a disc, centred on the point. */
export function figure(context, path, [x, y], colour) {
  context.beginPath();
  context.arc(x, y, 13, 0, 2 * Math.PI);
  context.fillStyle = colour.halo;
  context.fill();
  context.lineWidth = 2;
  context.strokeStyle = colour.route;
  context.stroke();
  context.save();
  context.translate(x - 9, y - 9);
  context.scale(0.75, 0.75);
  context.lineWidth = 2.5;
  context.lineCap = "round";
  context.lineJoin = "round";
  context.stroke(new Path2D(path));
  context.restore();
}

/** scene: { routes, routeScreen (each route's screen positions), colour }. */
export function paintRoutes(context, { routes, routeScreen, colour }) {
  routeScreen.forEach((screen, r) => {
    context.lineCap = "round";
    context.lineJoin = "round";
    for (const [style, width, dash] of [[colour.halo, 7, []], [colour.route, 4, [10, 6]]]) {
      context.setLineDash(dash);
      context.strokeStyle = style;
      context.lineWidth = width;
      context.beginPath();
      screen.forEach((at, i) => (i === 0 ? context.moveTo(...at) : context.lineTo(...at)));
      context.stroke();
    }

    context.setLineDash([]);
    figure(context, WALKING, screen[screen.length - 1], colour);
    figure(context, RUNNING, screen[0], colour);
    const [x, y] = screen[0];
    context.font = "12px system-ui, sans-serif";
    context.lineWidth = 3;
    context.strokeStyle = colour.halo;
    context.strokeText(routes[r].label, x + 16, y - 10);
    context.fillStyle = colour.ink;
    context.fillText(routes[r].label, x + 16, y - 10);
  });
}
