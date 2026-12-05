// The day's points as the page lists them, and what is said about one.

const KINDS = { significantChange: "significant change", visitArrival: "arrived", visitDeparture: "left", wifiChange: "Wi-Fi changed", activity: "track point", regionExit: "left the area", workoutStart: "workout started", workoutEnd: "workout ended" };

/** The points of the page's list, in its (time) order. */
export const readPoints = (items) => [...items].map(({ dataset }) => ({
  latitude: Number(dataset.latitude),
  longitude: Number(dataset.longitude),
  accuracy: dataset.accuracy === "" ? null : Number(dataset.accuracy),
  kind: dataset.kind,
  time: dataset.time,
}));

/** Whether the leg from point `index` to the next one runs between two track points, which the map draws thinner. */
export const isTrackLeg = (points, index) => points[index]?.kind === "activity" && points[index + 1]?.kind === "activity";

export function describe(points, index) {
  const point = points[index];
  const accuracy = point.accuracy === null ? "accuracy unknown" : `within ${Math.round(point.accuracy)} m`;
  return `Point ${index + 1} of ${points.length}: ${point.time}, ${KINDS[point.kind] ?? "other"}, ${accuracy}.`;
}

/** The index of the point drawn nearest to a screen position, within reach, or -1. Later points win a tie: they lie on top. */
export function hit(screen, [x, y], reach = 16) {
  let found = -1;
  let best = reach;
  screen.forEach(([px, py], i) => {
    const distance = Math.hypot(px - x, py - y);
    if (distance <= best) {
      [found, best] = [i, distance];
    }
  });
  return found;
}
