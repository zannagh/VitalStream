// What the walk-through does inside a page, by itself in each function: Playwright sends their source to the browser.
import type { BrowserContext, Page } from "playwright-core";
import type { Phone } from "./phone.js";

/** How the reader's row comes back from the browser's database: "native", "wrapped", "null" (lost), or "none". */
export function keptAs(page: Page, userId: string): Promise<string> {
  return page.evaluate((user) => new Promise<string>((resolve, reject) => {
    const opening = indexedDB.open("vs-reader");
    // Looking must not create the database.
    opening.onupgradeneeded = () => opening.transaction?.abort();
    opening.onerror = () => resolve("none");
    opening.onsuccess = () => {
      const database = opening.result;
      const reading = database.transaction("reader").objectStore("reader").get(user);
      reading.onerror = () => reject(reading.error);
      reading.onsuccess = () => {
        database.close();
        const key = reading.result?.privateKey;
        if (reading.result === null) resolve("null");
        else if (key instanceof CryptoKey) resolve(key.extractable ? "extractable" : "native");
        else resolve(key?.wrapping instanceof CryptoKey && !key.wrapping.extractable ? "wrapped" : "none");
      };
    };
  }), userId);
}

/** Leaves a pending request with a native key, as versions before the wrapped form stored it in every browser. */
export function plantOldRecord(page: Page, userId: string): Promise<void> {
  return page.evaluate(async (user) => {
    const pair = (await crypto.subtle.generateKey({ name: "X25519" }, false, ["deriveBits"])) as CryptoKeyPair;
    const authKey = await crypto.subtle.generateKey({ name: "HMAC", hash: "SHA-256", length: 256 }, false, ["sign"]);
    const publicKey = new Uint8Array(await crypto.subtle.exportKey("raw", pair.publicKey));
    const row = { userId: user, requestId: crypto.randomUUID(), privateKey: pair.privateKey, publicKey, authKey, createdAtMs: Date.now() };
    await new Promise<void>((resolve, reject) => {
      const opening = indexedDB.open("vs-reader");
      opening.onerror = () => reject(opening.error);
      opening.onsuccess = () => {
        const writing = opening.result.transaction("reader", "readwrite");
        writing.objectStore("reader").put(row, user);
        writing.onabort = () => reject(writing.error);
        writing.oncomplete = () => {
          opening.result.close();
          resolve();
        };
      };
    });
  }, userId);
}

/** Every X25519 key the page makes is the phone file's browser key, as extractable as the page asked for. */
export async function plantBrowserKey(context: BrowserContext, fixed: NonNullable<Phone["fixed"]>): Promise<void> {
  const url = (bytes: Uint8Array) => Buffer.from(bytes).toString("base64url");
  await context.addInitScript(({ d, x }) => {
    // The empty page a browser starts with has no WebCrypto.
    if (!globalThis.isSecureContext) return;
    const real = SubtleCrypto.prototype.generateKey as (...args: unknown[]) => Promise<unknown>;
    const jwk = { kty: "OKP", crv: "X25519", x };
    Object.defineProperty(SubtleCrypto.prototype, "generateKey", {
      async value(this: SubtleCrypto, algorithm: { name: string }, extractable: boolean, uses: KeyUsage[]) {
        if (algorithm.name !== "X25519") return real.call(this, algorithm, extractable, uses);
        return {
          privateKey: await this.importKey("jwk", { ...jwk, d }, { name: "X25519" }, extractable, uses),
          publicKey: await this.importKey("jwk", jwk, { name: "X25519" }, true, []),
        };
      },
    });
  }, { d: url(fixed.privateKey), x: url(fixed.publicKey) });
}

/** A browser that stores no key at all. */
export async function refuseKeys(context: BrowserContext): Promise<void> {
  await context.addInitScript(() => {
    const real = IDBObjectStore.prototype.put;
    IDBObjectStore.prototype.put = function (value: { key?: unknown }, key?: IDBValidKey) {
      if (value.key) throw new DOMException("No keys here.", "DataCloneError");
      return real.call(this, value, key);
    };
  });
}
