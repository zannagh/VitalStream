// The owner's setting for this browser's sealed cache, on the data page: off unless turned on. Changing it needs a sign-in
// of the last 12 hours, as every reader setting does. Text only.
export const CACHE_MESSAGES = {
  on: "This browser keeps a sealed copy of what it read.",
  off: "This browser keeps no copy of what it read.",
  saving: "Saving…",
  stale: "Sign in again to change this: settings of this browser need a sign-in of the last 12 hours.",
  failed: "The setting could not be saved. Try again.",
};

/** Shows the setting with the reader's state and saves a change through the reader. */
export function cacheSetting(ui, reader, signal) {
  if (!ui.cache || !ui.cacheOn || !ui.cacheStatus) return;
  ui.cacheOn.checked = reader.cacheOn === true;
  ui.cacheOn.disabled = false;
  ui.cacheStatus.textContent = ui.cacheOn.checked ? CACHE_MESSAGES.on : CACHE_MESSAGES.off;
  ui.cache.hidden = false;
  ui.cacheOn.addEventListener("change", async () => {
    const on = ui.cacheOn.checked === true;
    ui.cacheOn.disabled = true;
    ui.cacheStatus.textContent = CACHE_MESSAGES.saving;
    let status = 0;
    try {
      status = await reader.setCache(on);
    } catch {
      status = 0;
    }
    if (signal?.aborted) return;
    ui.cacheOn.disabled = false;
    if (status !== 204) ui.cacheOn.checked = !on;
    // 401: the session ended; 403: the sign-in is older than 12 hours. Either way a new sign-in lets the owner change it.
    const signIn = status === 401 || status === 403;
    ui.cacheStatus.textContent = status === 204 ? (on ? CACHE_MESSAGES.on : CACHE_MESSAGES.off) : signIn ? CACHE_MESSAGES.stale : CACHE_MESSAGES.failed;
  }, { signal });
}
