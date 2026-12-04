// The tile images. Each is asked for only when it is on screen, with this site's origin as its only referrer; the
// browser's own cache applies. Nothing is fetched ahead, and a failed one is asked for again only on a retry.

const KEPT = 256;
const PATIENCE = 15000;

export function createLayer(template, tileUrl, changed, createImage = () => new Image(), later = setTimeout) {
  const images = new Map();
  const count = (state) => [...images.values()].filter((entry) => entry.state === state).length;
  const load = (url) => {
    const image = createImage();
    const entry = { image, state: "waiting" };
    const become = (state) => {
      entry.state = state;
      changed();
    };
    // Before the address is set, or the request would follow the page's own policy and carry no referrer at all.
    image.referrerPolicy = "origin";
    image.onload = () => become("loaded");
    image.onerror = () => become("failed");
    later(() => {
      if (entry.state === "waiting") {
        become("failed");
      }
    }, PATIENCE)?.unref?.();
    image.src = url;
    images.set(url, entry);
    while (images.size > KEPT) {
      images.delete(images.keys().next().value);
    }
  };
  return {
    waiting: () => count("waiting"),
    loaded: () => count("loaded"),
    failed: () => count("failed"),
    /** Forgets the failed images, so that the next draw asks for them again. */
    retry() {
      for (const [url, entry] of [...images]) {
        if (entry.state === "failed") {
          images.delete(url);
        }
      }
    },
    /** The loaded image of a tile, or null. With ask, a tile not asked for yet is requested. */
    get(tile, ask) {
      const url = tileUrl(template, tile);
      const entry = images.get(url);
      if (entry === undefined) {
        if (ask) {
          load(url);
        }

        return null;
      }

      images.delete(url);
      images.set(url, entry);
      return entry.state === "loaded" ? entry.image : null;
    },
  };
}
