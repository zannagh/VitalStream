// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

// Passkey ceremonies for the sign-in page. Loaded as a file because the CSP allows no inline script. All text from
// the server is set with textContent, never as HTML.
"use strict";

(() => {
  const $ = (id) => document.getElementById(id);

  const toBytes = (text) => {
    const base64 = text.replace(/-/g, "+").replace(/_/g, "/");
    return Uint8Array.from(atob(base64 + "===".slice((base64.length + 3) % 4)), (c) => c.charCodeAt(0));
  };

  const toText = (buffer) => {
    const bytes = new Uint8Array(buffer);
    let binary = "";
    bytes.forEach((b) => { binary += String.fromCharCode(b); });
    return btoa(binary).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
  };

  const post = async (path, body) => {
    const response = await fetch(path, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(body ?? {}),
      credentials: "same-origin",
    });
    if (!response.ok) {
      throw new Error(`The server refused the request (${response.status}).`);
    }
    return response.status === 204 ? null : response.json();
  };

  const creationOptions = (options) => ({
    ...options,
    challenge: toBytes(options.challenge),
    user: { ...options.user, id: toBytes(options.user.id) },
    excludeCredentials: (options.excludeCredentials ?? []).map((c) => ({ ...c, id: toBytes(c.id) })),
  });

  const requestOptions = (options) => ({
    ...options,
    challenge: toBytes(options.challenge),
    allowCredentials: (options.allowCredentials ?? []).map((c) => ({ ...c, id: toBytes(c.id) })),
  });

  const credentialJson = (credential, fields) => {
    const response = {};
    fields.forEach((name) => {
      const value = credential.response[name];
      response[name] = value ? toText(value) : null;
    });
    return { id: credential.id, rawId: toText(credential.rawId), type: credential.type, response, clientExtensionResults: {} };
  };

  const register = async (path, body) => {
    const started = await post(path, body);
    const credential = await navigator.credentials.create({ publicKey: creationOptions(started.options) });
    await post("/auth/register", {
      ceremony: started.ceremony,
      credential: credentialJson(credential, ["attestationObject", "clientDataJSON"]),
    });
  };

  const login = async () => {
    const started = await post("/auth/login/start");
    const credential = await navigator.credentials.get({ publicKey: requestOptions(started.options) });
    await post("/auth/login", {
      ceremony: started.ceremony,
      credential: credentialJson(credential, ["authenticatorData", "clientDataJSON", "signature", "userHandle"]),
    });
  };

  const revoke = async (id) => {
    await fetch(`/auth/sessions/${encodeURIComponent(id)}`, { method: "DELETE", credentials: "same-origin" });
    await refresh();
  };

  const showSessions = async () => {
    const list = $("sessions");
    list.replaceChildren();
    const sessions = await (await fetch("/auth/sessions", { credentials: "same-origin" })).json();
    sessions.forEach((session) => {
      const item = document.createElement("li");
      item.textContent = `Started ${new Date(session.createdAt).toLocaleString()}${session.current ? " (this one)" : ""} `;
      const button = document.createElement("button");
      button.type = "button";
      button.textContent = "End";
      button.addEventListener("click", () => revoke(session.id));
      item.append(button);
      list.append(item);
    });
  };

  const refresh = async () => {
    const response = await fetch("/auth/me", { credentials: "same-origin" });
    const signedIn = response.ok;
    $("signed-in").hidden = !signedIn;
    $("signed-out").hidden = signedIn;
    if (signedIn) {
      const account = await response.json();
      $("account-name").textContent = account.name;
      $("owner").hidden = !account.isOwner;
      await showSessions();
    }
  };

  const run = (action) => async () => {
    $("status").textContent = "";
    try {
      await action();
      await refresh();
    } catch (error) {
      $("status").textContent = error instanceof Error ? error.message : "Something went wrong.";
    }
  };

  document.addEventListener("DOMContentLoaded", () => {
    $("login").addEventListener("click", run(login));
    $("claim").addEventListener("click", run(() => register("/auth/claim", {
      setupToken: $("setup-token").value.trim(),
      name: $("claim-name").value,
    })));
    $("signup").addEventListener("click", run(() => register("/auth/signup", {
      inviteCode: $("invite-code").value.trim() || null,
      name: $("signup-name").value,
    })));
    $("invite").addEventListener("click", run(async () => {
      $("invite-output").textContent = (await post("/auth/invites")).code;
    }));
    $("logout").addEventListener("click", run(() => post("/auth/logout")));
    refresh();
  });
})();
