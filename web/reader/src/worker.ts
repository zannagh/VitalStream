// The reader Worker: a dedicated Worker the page talks to by messages, so opened group keys live outside the page.
import type { FromWorker, ToWorker } from "./protocol.js";
import { IndexedDbReaderStore } from "./readerStore.js";
import { WorkerHost } from "./workerHost.js";

interface WorkerScope {
  indexedDB: IDBFactory;
  crypto: Crypto;
  onmessage: ((event: MessageEvent<ToWorker>) => void) | null;
  postMessage(message: FromWorker): void;
  close(): void;
}

const scope = globalThis as unknown as WorkerScope;
const host = new WorkerHost({
  subtle: scope.crypto.subtle,
  store: new IndexedDbReaderStore(scope.indexedDB),
  now: () => Date.now(),
  post: (message) => scope.postMessage(message),
  setTimer: (callback, ms) => setTimeout(callback, ms),
  clearTimer: (handle) => clearTimeout(handle as ReturnType<typeof setTimeout>),
  close: () => scope.close(),
});
let queue = Promise.resolve();
scope.onmessage = (event) => {
  queue = queue.then(() => host.handle(event.data));
};
