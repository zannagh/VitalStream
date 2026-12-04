// The tile images. Each is asked for only when it is on screen, with this site's origin as its only referrer; the
// browser's own cache applies. Nothing is fetched ahead.

const KEPT = 256;

export function createLayer(template, tileUrl, changed, createImage = () => new Image()) {
  const images = new Map();
  let [waiting, loaded, failed] = [0, 0, 0];
  const load = (url) => {
    const image = createImage();
    const entry = { image, ready: false };
    // Before the address is set, or the request would follow the page's own policy and carry no referrer at all.
    image.referrerPolicy = "origin";
    image.onload = () => {
      entry.ready = true;
      waiting--;
      loaded++;
      changed();
    };
    image.onerror = () => {
      waiting--;
      failed++;
      changed();
    };
    waiting++;
    image.src = url;
    images.set(url, entry);
    while (images.size > KEPT) {
      images.delete(images.keys().next().value);
    }
  };
  return {
    waiting: () => waiting,
    loaded: () => loaded,
    failed: () => failed,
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
      return entry.ready ? entry.image : null;
    },
  };
}
