// The cookie that names the browser's time zone.
import assert from "node:assert/strict";
import { test } from "node:test";
import { zoneCookie } from "../../src/VitalStream.Web/wwwroot/js/zone.js";

test("the cookie holds the zone's name for this site, and over https only where the page is", () => {
  assert.equal(zoneCookie("Europe/Vienna", true), "vs_zone=Europe%2FVienna; Path=/; Max-Age=2592000; SameSite=Lax; Secure");
  assert.ok(!zoneCookie("Etc/GMT+5", false).includes("Secure"));
});
