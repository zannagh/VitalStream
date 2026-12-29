// The reader bundle a page loads (with integrity): it exposes the reader on globalThis.vitalStreamReader, closes every
// open reader when the page goes away and on the lock broadcast (lock.js), and forgets every account's key in this browser
// when the server ended it (an explicit sign-out, a deleted account). Pages build their DOM with textContent.
import { cancelApproval, checkApproval, pendingApproval, requestApproval } from "./approval.js";
import { BrowserReader, type ReaderEnv, type WorkerLike } from "./browserReader.js";
import { IndexedDbCacheStore } from "./cacheStore.js";
import { forgetGrant, IndexedDbReaderStore } from "./readerStore.js";
import { workerScriptUrl } from "./trustedTypes.js";

declare const READER_WORKER_URL: string;

const LOCK_CHANNEL = "vs-lock";
const FORGET_CHANNEL = "vs-reader-forget";
const FORGET_COOKIE = "__Host-vs_reader_forget";
const open = new Set<BrowserReader>();
const stopChannel = typeof BroadcastChannel === "function" ? new BroadcastChannel("vs-reader-stopped") : null;
const approvalChannel = typeof BroadcastChannel === "function" ? new BroadcastChannel("vs-reader-approved") : null;
const stopped = new Set<string>();
let generation = 0;
const store = () => new IndexedDbReaderStore(indexedDB);

// No `cache`: a sealed copy is not offered yet, and a reader whose setting is on works as if it were off. What to fix
// first is in docs/web-reading.md, "Sealed cache".
function env(): ReaderEnv {
  return {
    subtle: crypto.subtle,
    fetch: (input, init) => fetch(input, init),
    origin: location.origin,
    now: () => Date.now(),
    store: store(),
    makeWorker: () => new Worker(workerScriptUrl(READER_WORKER_URL), { type: "module", name: "vs-reader" }) as unknown as WorkerLike,
  };
}

function closeAll(): void {
  generation++;
  for (const reader of open) reader.close();
  open.clear();
}

async function start(userId: string): Promise<BrowserReader | null> {
  const started = generation;
  await finishForget();
  const reader = await BrowserReader.start(env(), userId);
  if (!reader) return null;
  if (started !== generation || stopped.has(reader.grantId)) {
    reader.close();
    return null;
  }
  open.add(reader);
  return reader;
}

// A sign-out whose deletion has not happened yet (lock.js does it on the first page) is finished before a key is loaded or a
// new reader is stored, so no old key is used and the signal can never delete a newer one. When the deletion fails or stays
// blocked it throws, nothing is loaded or stored, and the signal stays for the next page.
async function finishForget(): Promise<void> {
  if (!document.cookie.split("; ").includes(FORGET_COOKIE + "=1")) return;
  await store().clearAll();
  document.cookie = FORGET_COOKIE + "=; Max-Age=0; Path=/; Secure; SameSite=Strict";
}

async function request(userId: string, signal?: AbortSignal) {
  await finishForget();
  return requestApproval(approvalEnv(), userId, location.origin, signal);
}

const approvalEnv = () => ({ ...env(), random: (bytes: Uint8Array) => crypto.getRandomValues(bytes) });

function stopHere(grantId: string): void {
  stopped.add(grantId);
  for (const reader of open) {
    if (reader.grantId !== grantId) continue;
    reader.close();
    open.delete(reader);
  }
  dispatchEvent(new CustomEvent("vs-reader-stopped", { detail: grantId }));
}

if (stopChannel) stopChannel.onmessage = ({ data }) => {
  if (typeof data === "string") stopHere(data);
};
if (approvalChannel) approvalChannel.onmessage = ({ data }) => {
  if (typeof data === "string") dispatchEvent(new CustomEvent("vs-reader-approved", { detail: data }));
};

async function check(userId: string, requestId: string, signal?: AbortSignal) {
  const state = await checkApproval(approvalEnv(), userId, requestId, signal);
  if (state === "granted" && !signal?.aborted) approvalChannel?.postMessage(userId);
  return state;
}

async function forgetStopped(userId: string, grantId: string): Promise<void> {
  stopHere(grantId);
  stopChannel?.postMessage(grantId);
  if (await forgetGrant(store(), userId, grantId)) await new IndexedDbCacheStore(indexedDB).drop(userId);
}

if (typeof BroadcastChannel === "function") {
  // A session ended, by itself or not: opened data goes, the reader stays for the account's next sign-in.
  new BroadcastChannel(LOCK_CHANNEL).onmessage = closeAll;
  // The server ended this browser's reader. The page that heard it deletes the database too; doing it here, once the
  // readers closed, undoes a write of theirs that was under way. A message heard late deletes only readers
  // older than its sign-out; when the ages cannot be read, everything goes.
  new BroadcastChannel(FORGET_CHANNEL).onmessage = ({ data }) => {
    closeAll();
    if (typeof data !== "number") return;
    store().clearOlder(data, Date.now()).catch(() => store().clearAll()).catch(() => undefined);
  };
}
addEventListener("pagehide", closeAll);

Object.defineProperty(globalThis, "vitalStreamReader", {
  value: Object.freeze({
    start,
    requestApproval: (userId: string, signal?: AbortSignal) =>
      navigator.locks.request("vs-reader-approval/" + userId, signal ? { signal } : {}, () => request(userId, signal)),
    pendingApproval: (userId: string) => pendingApproval(store(), userId),
    cancelApproval: (userId: string, requestId: string) => cancelApproval(store(), userId, requestId),
    checkApproval: check,
    forgetStopped,
    /** The grant this browser holds for the account, for the sign-out form to name. */
    heldGrant: async (userId: string) => (await store().load(userId))?.grantId ?? null,
  }),
  writable: false,
  configurable: false,
});
