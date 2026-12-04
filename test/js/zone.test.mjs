// The cookie that names the browser's time zone.
import assert from "node:assert/strict";
import { test } from "node:test";
import { oldCookie, zoneCookie } from "../../src/VitalStream.Web/wwwroot/js/zone.js";

test("the cookie holds the zone's name for this site, and over https only where the page is", () => {
  assert.equal(zoneCookie("Europe/Vienna", true), "__Host-vs_zone=Europe%2FVienna; Path=/; Max-Age=2592000; SameSite=Lax; Secure");
  assert.equal(zoneCookie("Etc/GMT+5", false), "vs_zone=Etc%2FGMT%2B5; Path=/; Max-Age=2592000; SameSite=Lax");
});

test("over https the earlier unprefixed cookie is expired; over plain HTTP it is the current one and stays", () => {
  assert.equal(oldCookie(true), "vs_zone=; Path=/; Max-Age=0; SameSite=Lax; Secure");
  assert.equal(oldCookie(false), null);
});
