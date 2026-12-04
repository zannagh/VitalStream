// Tells the server the browser's time zone, so that pages can use the viewer's own days. The pages are rendered on the
// server with no connection back, so a cookie carries it: it is there for the first view of a page too, once any page
// has run this. It holds the zone's name only. Without script there is no cookie and the pages use UTC.

export function zoneCookie(zone, secure) {
  // Over https the __Host- prefix keeps other hosts of the domain from setting it; it needs Secure and Path=/.
  const name = secure ? "__Host-vs_zone" : "vs_zone";
  return `${name}=${encodeURIComponent(zone)}; Path=/; Max-Age=2592000; SameSite=Lax${secure ? "; Secure" : ""}`;
}

if (globalThis.document) {
  const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
  if (zone) {
    document.cookie = zoneCookie(zone, location.protocol === "https:");
  }
}
