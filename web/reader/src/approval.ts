// Asking the phone for a grant: the browser makes its key pair and secrets, sends the server only what it may know, and
// keeps the key pair and signing key in its store. The QR holds the request id, account, public key and the QR secret;
// the signing secret never leaves this function except once to the server.
import { toBase64 } from "../../../clients/typescript/src/crypto/bytes.js";
import { deriveReaderAuthKey, SECRET_SIZE } from "../../../clients/typescript/src/grants/readerAuth.js";
import { generateReaderKey } from "./readerKey.js";
import type { ReaderStore } from "./readerStore.js";

export interface ApprovalEnv {
  subtle: SubtleCrypto;
  random: (bytes: Uint8Array) => Uint8Array;
  fetch: typeof fetch;
  store: ReaderStore;
}

export interface PendingApproval {
  requestId: string;
  userId: string;
  publicKey: Uint8Array;
  /** The one-time secret the QR shows, so the phone can prove it scanned it. */
  qrSecret: Uint8Array;
  expiresAtMs: number;
}

export async function requestApproval(env: ApprovalEnv): Promise<PendingApproval> {
  const pair = await generateReaderKey(env.subtle);
  const qrSecret = env.random(new Uint8Array(16));
  const authSecret = env.random(new Uint8Array(SECRET_SIZE));
  const secretHash = new Uint8Array(await env.subtle.digest("SHA-256", qrSecret as BufferSource));
  const body = JSON.stringify({ publicKey: toBase64(pair.publicKey), secretHash: toBase64(secretHash), authSecret: toBase64(authSecret) });
  const response = await env.fetch("/account/browser-readers/requests", {
    method: "POST", credentials: "same-origin", headers: { "Content-Type": "application/json" }, body,
  });
  if (!response.ok) {
    authSecret.fill(0);
    throw new Error(`The approval request was refused (${response.status}).`);
  }
  const view = (await response.json()) as { requestId: string; userId: string; expiresAtMs: number };
  const authKey = await deriveReaderAuthKey(env.subtle, authSecret, view.userId, view.requestId);
  await env.store.save({ userId: view.userId, requestId: view.requestId, privateKey: pair.privateKey, publicKey: pair.publicKey, authKey });
  return { requestId: view.requestId, userId: view.userId, publicKey: pair.publicKey, qrSecret, expiresAtMs: view.expiresAtMs };
}

/** Asks once whether the phone answered; on "granted" the grant id is stored with the key. */
export async function checkApproval(env: ApprovalEnv, userId: string, requestId: string): Promise<"pending" | "granted" | "expired"> {
  const response = await env.fetch(`/account/browser-readers/requests/${encodeURIComponent(requestId)}`, { credentials: "same-origin", cache: "no-store" });
  if (!response.ok) return "expired";
  const view = (await response.json()) as { state: string; grantId: string | null };
  if (view.state !== "granted" || !view.grantId) return view.state === "pending" ? "pending" : "expired";
  const stored = await env.store.load(userId);
  if (stored?.requestId !== requestId) return "expired";
  await env.store.save({ ...stored, grantId: view.grantId });
  return "granted";
}
