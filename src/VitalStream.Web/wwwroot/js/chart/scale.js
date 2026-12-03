// Linear scales and the arithmetic of zooming. A domain is [low, high]; times are microseconds since 1970, UTC.
// Nothing here touches the page.

/** Narrowest time span a view can be zoomed to (one millisecond), and the widest (about 280 years). */
export const MIN_TIME_SPAN = 1000;
export const MAX_TIME_SPAN = 2 ** 53;

export const toPixel = ([low, high], length, value) => ((value - low) / (high - low)) * length;

export const fromPixel = ([low, high], length, pixel) => low + (pixel / length) * (high - low);

/** Scales the domain by factor (below 1 zooms in) so that anchor stays where it is. */
export const zoomAround = ([low, high], anchor, factor) => [anchor + (low - anchor) * factor, anchor + (high - anchor) * factor];

export const zoomCentre = (domain, factor) => zoomAround(domain, (domain[0] + domain[1]) / 2, factor);

/** Moves the domain by a fraction of its span. */
export const shift = ([low, high], fraction) => [low + (high - low) * fraction, high + (high - low) * fraction];

/** The zoom factor of an axis drag: dragging forward by 200 pixels zooms in by e. */
export const dragFactor = (pixels) => Math.exp(-pixels / 200);

/** Keeps a domain finite and its span within bounds, around its middle. A domain that cannot be kept is refused as null. */
export function bounded([low, high], minSpan, maxSpan) {
  if (!Number.isFinite(low) || !Number.isFinite(high) || !Number.isFinite(high - low) || high < low) {
    return null;
  }

  const span = Math.min(maxSpan, Math.max(minSpan, high - low));
  if (span === high - low) {
    return [low, high];
  }

  const middle = low + (high - low) / 2;
  const result = [middle - span / 2, middle + span / 2];
  return result[1] > result[0] ? result : null;
}

export const boundedTime = (domain) => bounded(domain, MIN_TIME_SPAN, MAX_TIME_SPAN);

export function boundedValue(domain) {
  const size = Math.max(Math.abs(domain[0]), Math.abs(domain[1]), 1);
  return bounded(domain, size * 1e-9, 1e301);
}

/** The time range between two pixel positions of the plot, whichever way it was dragged. */
export function selection(domain, width, from, to) {
  const [low, high] = [Math.min(from, to), Math.max(from, to)].map((x) => Math.min(width, Math.max(0, x)));
  return boundedTime([fromPixel(domain, width, low), fromPixel(domain, width, high)]);
}
