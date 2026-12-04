// Draws the map of the context page. Without script the page's table holds the same positions.
import { createMap } from "./map.js";
import { startMap } from "./status.js";

const root = document.querySelector("[data-map]");
if (root) {
  startMap(root, createMap);
}
