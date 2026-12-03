// Asks a source for one range at a time: a newer wish cancels the older one, and a short pause folds quick repeats.

/**
 * load(range, signal) is the source. done(answer, range) and failed(error) are only called for the newest wish.
 */
export function createLoader(load, { done, failed }, timers = globalThis) {
  let running = null;
  let timer = null;
  const cancel = () => {
    timers.clearTimeout(timer);
    running?.abort();
    running = null;
  };
  const start = async (range) => {
    const own = new AbortController();
    running = own;
    try {
      const answer = await load(range, own.signal);
      if (running === own) {
        running = null;
        done(answer, range);
      }
    } catch (error) {
      if (running === own) {
        running = null;
        failed(error);
      }
    }
  };
  return {
    cancel,
    request(range, delay = 0) {
      cancel();
      timer = timers.setTimeout(() => start(range), delay);
    },
  };
}
