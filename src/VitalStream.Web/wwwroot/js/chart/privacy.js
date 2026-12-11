// What the page holds of decrypted data goes when it is refused, when another tab says it is locked, and when the page
// is left: a page kept in the back/forward cache must not show it again.

/** Empties every part of the page that holds decrypted data. */
export function wipe(page) {
  for (const node of page.querySelectorAll("[data-decrypted]")) {
    node.replaceChildren();
  }
}

/**
 * Forgets when the page is left, which is how a user gets from here to locking or signing out, and again when it comes
 * back from the back/forward cache, where it then asks to be reloaded. onLock, where the browser can do it, takes what
 * to call once another tab finds the session locked or gone.
 */
export function guard(view, page, explorer, onLock) {
  const clear = () => {
    explorer.forget();
    wipe(page);
  };
  onLock?.(() => {
    clear();
    explorer.say("Signed out in another tab. Sign in with your passkey again, then reload this page.");
  });
  view.addEventListener("pagehide", clear);
  view.addEventListener("pageshow", (event) => {
    if (event.persisted) {
      clear();
      explorer.say("The page was left. Reload it to see your data again.");
    }
  });
}
