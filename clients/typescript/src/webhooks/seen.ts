/** Remembers finished message ids, so a repeat is answered without doing the work again. */
export interface SeenDeliveries {
  has(deliveryId: string): boolean;
  add(deliveryId: string, untilMs: number): void;
}

/** Finished message ids in memory, for one process. Several instances need a shared store instead. */
export class MemorySeenDeliveries implements SeenDeliveries {
  readonly #seen = new Map<string, number>();
  readonly #now: () => number;

  constructor(now: () => number = Date.now) {
    this.#now = now;
  }

  has(deliveryId: string): boolean {
    const until = this.#seen.get(deliveryId);
    return until !== undefined && until > this.#now();
  }

  add(deliveryId: string, untilMs: number): void {
    const now = this.#now();
    for (const [id, until] of this.#seen) if (until <= now) this.#seen.delete(id);
    this.#seen.set(deliveryId, untilMs);
  }
}
