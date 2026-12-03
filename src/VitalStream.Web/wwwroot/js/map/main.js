// Draws the map of the context page. Without script the page's table holds the same positions.
import { createMap } from "./map.js";

const root = document.querySelector("[data-map]");
if (root) {
  createMap(root);
}
