// Tells the browser's other tabs that a page came up locked, or without a session, so that what they hold of decrypted
// data goes at once and not only at their next load. The message says nothing else, and stays inside this browser and
// origin. A session that ends without a page, such as by idling, is still noticed at the next load.

// A page without a session deletes nothing: the browser reader (web/reader, database "vs-reader") outlives a session that
// ended by itself. Only the server's one-time cookie (ReaderForgetSignal, set by the answer to a sign-out of this
// browser, or once the account is deleted) deletes the database, for every account. A link cannot set it, and it is
// cleared once the database is gone.

export const CHANNEL = "vs-lock";
export const FORGET_CHANNEL = "vs-reader-forget";
export const READER_DATABASE = "vs-reader";
export const FORGET_COOKIE = "__Host-vs_reader_forget";

function send(Channel, name, message) {
  const channel = new Channel(name);
  channel.postMessage(message);
  channel.close();
}

/** Tells the other tabs when the page's header says the data is closed, or when the server ended this browser's reader. */
export function announce(page, Channel, databases, now = Date.now()) {
  const forget = (page.cookie ?? "").split("; ").includes(FORGET_COOKIE + "=1");
  if (forget || page.querySelector('header[data-lock="closed"]')) send(Channel, CHANNEL, "closed");
  if (!forget) return;
  // The other tabs delete too (web/reader/src/reader.ts), after closing their readers: a write of theirs still under way
  // could bring the database back. The time lets a tab that slept through this leave a newer reader alone.
  send(Channel, FORGET_CHANNEL, now);
  forgetReader(page, databases);
}

// The cookie stays until the database is gone, so the next page tries again if this one is left or fails. Deleting a
// database that does not exist creates nothing.
function forgetReader(page, databases) {
  const done = () => { page.cookie = FORGET_COOKIE + "=; Max-Age=0; Path=/; Secure; SameSite=Strict"; };
  if (databases) databases.deleteDatabase(READER_DATABASE).onsuccess = done;
  else done();
}

/** Calls closed() whenever another tab sends the message. */
export function listen(Channel, closed) {
  const channel = new Channel(CHANNEL);
  channel.onmessage = () => closed();
  return channel;
}

if (globalThis.document?.querySelector && globalThis.BroadcastChannel) {
  announce(document, BroadcastChannel, globalThis.indexedDB);
}
