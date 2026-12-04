// What the page says about the map itself: whether it started, and whether its background images came.

/** A short text (the page keeps two lines free for it) about the background images, or null on a server without any, where the page has said so itself. */
export function imageStatus(layer, host) {
  if (layer === null) {
    return host === "" ? null : "Background images are off, so the points are on a plain surface.";
  }

  if (layer.waiting() > 0) {
    return "Loading map images…";
  }

  if (layer.failed() === 0) {
    return "Background images are on.";
  }

  return layer.loaded() === 0
    ? "No map images could be loaded. They may be blocked."
    : "Some map images could not be loaded.";
}

/** Shows the map in place of the message that stands there without script. A map that cannot start says why. */
export function startMap(root, create) {
  const find = (name) => root.querySelector(`[data-part="${name}"]`);
  const [fallback, body] = [find("fallback"), find("body")];
  body.hidden = false;
  try {
    create(root);
    fallback.hidden = true;
  } catch (error) {
    body.hidden = true;
    fallback.textContent = `The map could not start (${error.message}). The list below holds the same points.`;
  }
}
