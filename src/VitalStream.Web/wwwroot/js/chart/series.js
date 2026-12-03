// The chart's model of a series, built from the answer of a source. Nothing here knows where that came from.

const HOUR = 3600e6;
const LARGEST = 1e300;
const SLEEP = "HKCategoryTypeIdentifierSleepAnalysis";
const SLEEP_STAGES = ["In bed", "Asleep", "Awake", "Core", "Deep", "REM"];

const finite = (value) => Math.min(LARGEST, Math.max(-LARGEST, value));

const point = (p) => ({ at: p.startUs, end: Math.max(p.startUs, p.endUs), value: finite(p.value), min: finite(p.value), max: finite(p.value), count: 1 });

const bucket = (width) => (b) => ({ at: b.startUs, end: b.startUs + width, value: finite(b.mean), min: finite(b.min), max: finite(b.max), count: b.count });

/**
 * A source's answer (mode "raw" with points, or "buckets") as one list of items, oldest first, plus what the answer
 * says about its own completeness.
 */
export function toSeries(answer) {
  const bucketed = answer.mode === "buckets";
  return {
    bucketed,
    items: bucketed ? answer.buckets.map(bucket(answer.bucketUs)) : answer.points.map(point),
    bucketUs: answer.bucketUs,
    unit: answer.unit,
    category: answer.category,
    rows: answer.rows,
    omitted: answer.omitted,
    limit: answer.limit,
    coveredFromUs: answer.coveredFromUs,
    fromUs: answer.fromUs,
    beforeUs: answer.beforeUs,
  };
}

/** The label of a category's code, where it is known, else the number. */
export const categoryLabel = (type, code) => (type === SLEEP ? SLEEP_STAGES[code] : undefined);

/** The time domain that shows a whole series: its requested ends where given, else the data's, with room around one instant. */
export function timeDomain(series) {
  const first = series.items[0]?.at;
  const last = series.items.reduce((latest, item) => Math.max(latest, series.category || series.bucketed ? item.end : item.at), first ?? 0);
  let low = series.fromUs ?? first;
  let high = series.beforeUs ?? (first === undefined ? undefined : last);
  low ??= high === undefined ? 0 : high - 24 * HOUR;
  high ??= low + 24 * HOUR;
  if (high > low) {
    const pad = (high - low) * 0.02;
    return [series.fromUs ?? low - pad, series.beforeUs ?? high + pad];
  }

  return [low - HOUR / 2, low + HOUR / 2];
}

export const overlaps = (series, item, [low, high]) => item.at <= high && (series.category || series.bucketed ? item.end : item.at) >= low;

/** The value domain that shows everything inside the time domain, with room above and below. */
export function valueDomain(series, time) {
  let low = Infinity;
  let high = -Infinity;
  for (const item of series.items) {
    if (overlaps(series, item, time)) {
      low = Math.min(low, item.min);
      high = Math.max(high, item.max);
    }
  }

  if (low > high) {
    return [0, 1];
  }

  if (series.category) {
    return [low - 0.5, high + 0.5];
  }

  const pad = high > low ? (high - low) * 0.05 : Math.max(1, Math.abs(low) * 0.05);
  return [low - pad, high + pad];
}

/** How many items inside the time domain reach beyond the value domain. */
export const clipped = (series, time, [low, high]) =>
  series.items.filter((item) => overlaps(series, item, time) && (item.min < low || item.max > high)).length;

/** The items split where samples are missing: a step far longer than the usual one starts a new run. */
export function runs(series) {
  const { items } = series;
  const steps = items.slice(1).map((item, i) => item.at - items[i].at).sort((a, b) => a - b);
  const usual = steps[Math.floor(steps.length / 2)] ?? 0;
  const longest = series.bucketed ? 1.5 * Math.max(series.bucketUs, usual) : usual > 0 ? 5 * usual : Infinity;
  const result = [];
  items.forEach((item, i) => {
    if (i === 0 || item.at - items[i - 1].at > longest) {
      result.push([]);
    }

    result[result.length - 1].push(item);
  });
  return result;
}

/** Where an item is drawn on the time axis: a bucket in its middle. */
export const middle = (series, item) => (series.bucketed ? item.at + series.bucketUs / 2 : item.at);

// A single sample of a category that lasts over the time: the one that started last.
function lasting(series, time) {
  return series.category && !series.bucketed ? series.items.findLastIndex((item) => item.at <= time && time <= item.end) : -1;
}

/** The index of the item at, or drawn closest to, a time; -1 without items. */
export function nearest(series, time) {
  const { items } = series;
  const covering = lasting(series, time);
  if (covering >= 0) {
    return covering;
  }

  let low = 0;
  let high = items.length - 1;
  while (low < high) {
    const half = (low + high) >> 1;
    if (middle(series, items[half]) < time) {
      low = half + 1;
    } else {
      high = half;
    }
  }

  if (low > 0 && time - middle(series, items[low - 1]) <= middle(series, items[low]) - time) {
    return low - 1;
  }

  return items.length === 0 ? -1 : low;
}

/** Whether a loaded series already holds every single sample of a range, so zooming into it needs no new read. */
export function holds(series, range) {
  return !series.bucketed && series.limit === null
    && (series.fromUs === null || (range.fromUs !== null && range.fromUs >= series.fromUs))
    && (series.beforeUs === null || (range.beforeUs !== null && range.beforeUs <= series.beforeUs));
}

/** The stretches of the time domain for which the loaded series says nothing: outside its range, or cut off by a limit. */
export function unloaded(series, [low, high]) {
  const from = series.limit === null ? series.fromUs : series.coveredFromUs ?? series.beforeUs ?? high;
  const gaps = [];
  if (from !== null && from > low) {
    gaps.push([low, Math.min(from, high)]);
  }

  if (series.beforeUs !== null && series.beforeUs < high) {
    gaps.push([Math.max(series.beforeUs, low), high]);
  }

  return gaps;
}
