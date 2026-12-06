// Tells the browser's other tabs that a page came up locked, or without a session, so that what they hold of decrypted
// data goes at once and not only at their next load. Locking and signing out both end on such a page. The message says
// nothing else, and stays inside this browser and origin. A session that ends without a page, such as by idling, is
// still noticed at the next load.

// A closed page also deletes this browser's reader keys (web/reader, database "vs-reader"), for every account, so
// signing out leaves no browser reader behind. Deleting a database that does not exist creates nothing.

export const CHANNEL = "vs-lock";

export const READER_DATABASE = "vs-reader";

/** Sends the message, and forgets the browser reader keys, when the page's header says the data is closed. */
export function announce(page, Channel, databases) {
  if (page.querySelector('header[data-lock="closed"]')) {
    databases?.deleteDatabase(READER_DATABASE);
    const channel = new Channel(CHANNEL);
    channel.postMessage("closed");
    channel.close();
  }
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
