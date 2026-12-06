// The reader bundle a page loads (with integrity): it exposes the reader on globalThis.vitalStreamReader, closes every
// open reader when the page goes away, and on the lock broadcast (lock.js, also at sign-out) closes them and forgets every
// account's key in this browser. Pages build their DOM with textContent.
import { checkApproval, requestApproval } from "./approval.js";
import { BrowserReader, type ReaderEnv, type WorkerLike } from "./browserReader.js";
import { IndexedDbReaderStore } from "./readerStore.js";
import { workerScriptUrl } from "./trustedTypes.js";

declare const READER_WORKER_URL: string;

const LOCK_CHANNEL = "vs-lock";
const open = new Set<BrowserReader>();

function env(): ReaderEnv {
  return {
    subtle: crypto.subtle,
    fetch: (input, init) => fetch(input, init),
    origin: location.origin,
    now: () => Date.now(),
    store: new IndexedDbReaderStore(indexedDB),
    makeWorker: () => new Worker(workerScriptUrl(READER_WORKER_URL), { type: "module", name: "vs-reader" }) as unknown as WorkerLike,
  };
}

function closeAll(): void {
  for (const reader of open) reader.close();
  open.clear();
}

async function start(userId: string): Promise<BrowserReader | null> {
  const reader = await BrowserReader.start(env(), userId);
  if (reader) open.add(reader);
  return reader;
}

const approvalEnv = () => ({ ...env(), random: (bytes: Uint8Array) => crypto.getRandomValues(bytes) });

if (typeof BroadcastChannel === "function") {
  new BroadcastChannel(LOCK_CHANNEL).onmessage = () => {
    closeAll();
    void new IndexedDbReaderStore(indexedDB).clearAll();
  };
}
addEventListener("pagehide", closeAll);

Object.defineProperty(globalThis, "vitalStreamReader", {
  value: Object.freeze({
    start,
    requestApproval: () => requestApproval(approvalEnv()),
    checkApproval: (userId: string, requestId: string) => checkApproval(approvalEnv(), userId, requestId),
  }),
  writable: false,
  configurable: false,
});
