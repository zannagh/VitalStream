/** How the clients send requests and retry a 429. Nothing else is retried; a 401 never is. */
export interface ClientOptions {
  /** How often a 429 is retried before it is thrown, 0 to 10. Default 4. */
  maxRetries?: number;
  /** The first wait when the answer names none, in ms; it doubles each time. Positive, at most an hour. Default 2000. */
  firstRetryDelayMs?: number;
  /** The longest wait, also for a longer Retry-After, in ms. Positive, at most an hour. Default 60000. */
  maxRetryDelayMs?: number;
  /** The fetch to use; the global one when left out. */
  fetch?: typeof fetch;
  /** How to wait; tests replace it. */
  sleep?: (ms: number, signal?: AbortSignal) => Promise<void>;
}

export const RETRY_LIMIT = 10;
export const MAX_DELAY_MS = 3_600_000;

export type ResolvedOptions = Required<Omit<ClientOptions, "fetch">> & { fetch: typeof fetch };

/** Checks the options, so the backoff cannot overflow or spin. */
export function resolveOptions(options: ClientOptions = {}): ResolvedOptions {
  const resolved = {
    maxRetries: options.maxRetries ?? 4,
    firstRetryDelayMs: options.firstRetryDelayMs ?? 2000,
    maxRetryDelayMs: options.maxRetryDelayMs ?? 60_000,
    fetch: options.fetch ?? globalThis.fetch.bind(globalThis),
    sleep: options.sleep ?? sleep,
  };
  if (!Number.isInteger(resolved.maxRetries) || resolved.maxRetries < 0 || resolved.maxRetries > RETRY_LIMIT) {
    throw new RangeError(`maxRetries is 0 to ${RETRY_LIMIT}.`);
  }
  for (const delay of [resolved.firstRetryDelayMs, resolved.maxRetryDelayMs]) {
    if (!Number.isFinite(delay) || delay <= 0 || delay > MAX_DELAY_MS) throw new RangeError("A retry delay is a positive number of milliseconds, at most an hour.");
  }
  return resolved;
}

/** The wait before retry `attempt` (from 0): Retry-After in whole seconds, else the doubled delay; at most the longest. */
export function delayFor(options: ResolvedOptions, attempt: number, retryAfter: string | null): number {
  const named = retryAfter !== null && /^\d{1,10}$/.test(retryAfter.trim()) ? Number(retryAfter.trim()) * 1000 : null;
  return Math.min(named ?? options.firstRetryDelayMs * 2 ** attempt, options.maxRetryDelayMs);
}

/** Waits, or rejects with the signal's reason once it aborts. The abort listener goes when the wait ends either way. */
export function sleep(ms: number, signal?: AbortSignal): Promise<void> {
  return new Promise((resolve, reject) => {
    if (signal?.aborted) return reject(signal.reason);
    const onAbort = () => {
      clearTimeout(timer);
      reject(signal?.reason);
    };
    const timer = setTimeout(() => {
      signal?.removeEventListener("abort", onAbort);
      resolve();
    }, ms);
    signal?.addEventListener("abort", onAbort, { once: true });
  });
}
