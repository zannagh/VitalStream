// Copy button for a value that is shown only once. Loaded as a file because the CSP allows no inline script. The
// button stays hidden without script, so the value can still be selected by hand. Nothing is sent anywhere.
"use strict";

(() => {
  document.querySelectorAll("button[data-copy-from]").forEach((button) => {
    const source = document.getElementById(button.dataset.copyFrom);
    const status = document.getElementById(button.dataset.copyStatus);
    if (!source || !navigator.clipboard) {
      return;
    }

    button.hidden = false;
    button.addEventListener("click", async () => {
      try {
        await navigator.clipboard.writeText(source.textContent.trim());
        if (status) { status.textContent = "Copied."; }
      } catch {
        if (status) { status.textContent = "Copying failed. Select the text and copy it by hand."; }
      }
    });
  });
})();
