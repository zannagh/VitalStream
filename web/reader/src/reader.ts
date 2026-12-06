// The reader bundle a page loads (with integrity): it exposes the reader on globalThis.vitalStreamReader and closes
// every open reader on the lock broadcast (lock.js) and when the page goes away. Pages build their DOM with textContent.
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

async function start(): Promise<BrowserReader | null> {
  const reader = await BrowserReader.start(env());
  if (reader) open.add(reader);
  return reader;
}

const approvalEnv = () => ({ ...env(), random: (bytes: Uint8Array) => crypto.getRandomValues(bytes) });

if (typeof BroadcastChannel === "function") new BroadcastChannel(LOCK_CHANNEL).onmessage = closeAll;
addEventListener("pagehide", closeAll);

Object.defineProperty(globalThis, "vitalStreamReader", {
  value: Object.freeze({
    start,
    requestApproval: () => requestApproval(approvalEnv()),
    checkApproval: (requestId: string) => checkApproval(approvalEnv(), requestId),
  }),
  writable: false,
  configurable: false,
});
