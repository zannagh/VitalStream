// The QR secret lives only on the page that shows it. A reopened page can still check whether the phone answered.
import { toBase64 } from "../../../clients/typescript/src/crypto/bytes.js";
import { fingerprintWords } from "../../../clients/typescript/src/crypto/receiverWords.js";
import { deriveReaderAuthKey, SECRET_SIZE } from "../../../clients/typescript/src/grants/readerAuth.js";
import { bindKey, makeKeptKey } from "./keptKey.js";
import type { ReaderStore } from "./readerStore.js";
import { ReadFailedError } from "./readFailedError.js";

export interface ApprovalEnv {
  subtle: SubtleCrypto;
  random: (bytes: Uint8Array) => Uint8Array;
  fetch: typeof fetch;
  store: ReaderStore;
  now: () => number;
}

interface RequestView {
  requestId: string;
  userId: string;
  expiresAtMs: number;
  state: string;
  grantId?: string;
}

export interface PendingApproval {
  requestId: string;
  expiresAtMs: number;
  code?: string;
  words?: string[];
}

const UUID = /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/;
const base64url = (bytes: Uint8Array) => toBase64(bytes).replace(/=+$/, "").replaceAll("+", "-").replaceAll("/", "_");

export function approvalCode(server: string, account: string, request: string, key: Uint8Array, secret: Uint8Array): string {
  const origin = new URL(server);
  if (origin.protocol !== "https:" || origin.origin !== server || !UUID.test(account) || !UUID.test(request)
      || key.length !== 32 || secret.length !== 16) throw new Error("The approval code could not be made.");
  const code = JSON.stringify({ v: 1, type: "vs-browser-reader", server, account, request, key: base64url(key), secret: base64url(secret) });
  if (new TextEncoder().encode(code).length > 1024) throw new Error("The approval code is too long.");
  return code;
}

export async function requestApproval(
  env: ApprovalEnv, userId: string, origin: string, signal?: AbortSignal,
): Promise<PendingApproval | null> {
  if (new URL(origin).protocol !== "https:") throw new Error("Browser approval needs HTTPS.");
  const current = await env.store.load(userId);
  if (current?.grantId) return null;
  if (current) return { requestId: current.requestId, expiresAtMs: current.expiresAtMs ?? 0 };

  const createdAtMs = env.now();
  const pair = await makeKeptKey(env.subtle, (key) => env.store.trial(key), userId);
  const qrSecret = env.random(new Uint8Array(16));
  const authSecret = env.random(new Uint8Array(SECRET_SIZE));
  try {
    const secretHash = new Uint8Array(await env.subtle.digest("SHA-256", qrSecret as BufferSource));
    const body = JSON.stringify({ publicKey: toBase64(pair.publicKey), secretHash: toBase64(secretHash), authSecret: toBase64(authSecret) });
    const response = await env.fetch("/account/browser-readers/requests", {
      method: "POST", credentials: "same-origin", headers: { "Content-Type": "application/json" }, body, signal: signal ?? null, redirect: "error",
    });
    if (!response.ok) throw new ReadFailedError(response.status);
    const view = (await response.json()) as RequestView;
    if (view.userId !== userId || view.state !== "pending" || !Number.isSafeInteger(view.expiresAtMs) || view.expiresAtMs <= 0) {
      throw new Error("The approval request could not be verified.");
    }
    const code = approvalCode(origin, userId, view.requestId, pair.publicKey, qrSecret);
    const authKey = await deriveReaderAuthKey(env.subtle, authSecret, userId, view.requestId);
    const privateKey = await bindKey(env.subtle, pair.privateKey, userId, view.requestId);
    signal?.throwIfAborted();
    const saved = await env.store.replace(userId, null, { userId, requestId: view.requestId, expiresAtMs: view.expiresAtMs, createdAtMs,
      privateKey, publicKey: pair.publicKey, authKey });
    if (!saved) throw new Error("The approval request changed.");
    return { requestId: view.requestId, expiresAtMs: view.expiresAtMs, code, words: fingerprintWords("browser-reader", pair.publicKey) };
  } finally {
    authSecret.fill(0);
    qrSecret.fill(0);
  }
}

export async function pendingApproval(store: ReaderStore, userId: string): Promise<PendingApproval | null> {
  const stored = await store.load(userId);
  return stored && !stored.grantId ? { requestId: stored.requestId, expiresAtMs: stored.expiresAtMs ?? 0 } : null;
}

/** Returns false when another page already received this request's grant. */
export async function cancelApproval(store: ReaderStore, userId: string, requestId: string): Promise<boolean> {
  const stored = await store.load(userId);
  if (stored?.requestId !== requestId) return true;
  return !stored.grantId && await store.replace(userId, stored, null);
}

/**
 * Checks one request. "expired" is the server's word; "gone" means this browser no longer holds the request, as after a
 * cancel or a sign-out in another tab. The grant id is only a locator until the Worker verifies the signed grant.
 */
export async function checkApproval(
  env: ApprovalEnv, userId: string, requestId: string, signal?: AbortSignal,
): Promise<"pending" | "granted" | "expired" | "gone"> {
  const stored = await env.store.load(userId);
  if (stored?.requestId !== requestId) return "gone";
  if (stored.grantId) return "granted";
  const response = await env.fetch("/account/browser-readers/requests/" + encodeURIComponent(requestId), {
    credentials: "same-origin", cache: "no-store", signal: signal ?? null, redirect: "error",
  });
  signal?.throwIfAborted();
  if (response.status === 404) {
    await env.store.replace(userId, stored, null);
    return "expired";
  }
  if (!response.ok) throw new ReadFailedError(response.status);
  const view = (await response.json()) as RequestView;
  signal?.throwIfAborted();
  if (view.requestId !== requestId || view.userId !== userId) throw new Error("The approval request changed.");
  if (view.state === "pending") return "pending";
  if (view.state === "expired") {
    await env.store.replace(userId, stored, null);
    return "expired";
  }
  if (view.state !== "granted" || !view.grantId || !UUID.test(view.grantId)) throw new Error("The approval response could not be verified.");
  if (await env.store.replace(userId, stored, { ...stored, grantId: view.grantId })) return "granted";
  const latest = await env.store.load(userId);
  return latest?.requestId === requestId && latest.grantId === view.grantId ? "granted" : "gone";
}
