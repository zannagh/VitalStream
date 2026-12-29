// The sign-out form names the reader this browser holds, so the server can stop it with the session. It is filled in ahead
// of time and again when it may have changed: the submit itself never waits for anything.

/** Keeps the form's hidden field on the grant this browser holds for the account, or empty. */
export function nameReader(form, api, win) {
  const field = form.querySelector('[name="ReaderGrant"]');
  const fill = async () => {
    try {
      field.value = (await api?.heldGrant(form.dataset.userId)) ?? "";
    } catch {
      field.value = "";
    }
  };
  for (const event of ["focus", "pageshow", "vs-reader-approved"]) win.addEventListener(event, () => void fill());
  return fill();
}

const form = globalThis.document?.querySelector?.("form[data-sign-out]");
if (form) await nameReader(form, globalThis.vitalStreamReader, globalThis);
