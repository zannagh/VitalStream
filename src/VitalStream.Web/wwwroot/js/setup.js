// The setup page under phone keys: asks for the account's setup state every few seconds and moves on when the phone has
// enrolled (the page shows it) or finished (the overview). Loaded as a file because the CSP allows no inline script; it
// changes nothing on the server.
"use strict";
(() => {
    const marker = document.getElementById("setup-state");
    if (!marker) {
        return;
    }

    const shown = marker.dataset.state;
    const tick = async () => {
        try {
            const response = await fetch("/account/setup", { credentials: "same-origin", headers: { Accept: "application/json" } });
            if (response.ok) {
                const view = await response.json();
                if (view.state === "ready") {
                    window.location.assign("/");
                    return;
                }

                if (view.state !== shown) {
                    window.location.reload();
                    return;
                }
            }
        } catch {
            // The next tick tries again.
        }

        window.setTimeout(tick, 3000);
    };

    window.setTimeout(tick, 3000);
})();
