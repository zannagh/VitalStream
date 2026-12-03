// Axis ticks and the texts of times and values. Times are shown in UTC, like everywhere on the pages.

const SECOND = 1e6;
const MINUTE = 60 * SECOND;
const HOUR = 60 * MINUTE;
const DAY = 24 * HOUR;
const STEPS = [
  1000, 2000, 5000, 10000, 20000, 50000, 100000, 200000, 500000,
  SECOND, 2 * SECOND, 5 * SECOND, 10 * SECOND, 15 * SECOND, 30 * SECOND,
  MINUTE, 2 * MINUTE, 5 * MINUTE, 10 * MINUTE, 15 * MINUTE, 30 * MINUTE,
  HOUR, 2 * HOUR, 3 * HOUR, 6 * HOUR, 12 * HOUR, DAY, 2 * DAY, 7 * DAY, 14 * DAY,
];
const MONTHS = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];
const LATEST_MS = 8.64e15;

const date = (us) => new Date(Math.min(LATEST_MS, Math.max(-LATEST_MS, us / 1000)));

const two = (n) => String(n).padStart(2, "0");

const day = (d) => `${d.getUTCDate()} ${MONTHS[d.getUTCMonth()]}`;

const clock = (d) => `${two(d.getUTCHours())}:${two(d.getUTCMinutes())}`;

/** "2026-01-31 08:05:00"; a year outside four digits keeps its ISO form. */
export const timeText = (us) => date(us).toISOString().replace("T", " ").replace(/\.\d{3}Z$/, "");

export function valueText(value) {
  const size = Math.abs(value);
  if (size !== 0 && (size >= 1e15 || size < 1e-6)) {
    return value.toExponential(3);
  }

  return String(Number(value.toFixed(6)));
}

/** A length of time in its largest fitting unit: "15 min", "2.5 days". */
export function spanText(us) {
  const units = [[DAY, "days"], [HOUR, "h"], [MINUTE, "min"], [SECOND, "s"]];
  const [size, name] = units.find(([unit]) => us >= unit) ?? [1000, "ms"];
  return `${Number((us / size).toFixed(1))} ${name}`;
}

/** Round values (1, 2 or 5 times a power of ten) inside the domain, about count of them. */
export function valueTicks([low, high], count) {
  const rough = (high - low) / Math.max(1, count);
  const power = 10 ** Math.floor(Math.log10(rough));
  const step = power * ([1, 2, 5, 10].find((m) => m * power >= rough) ?? 10);
  if (!Number.isFinite(step) || step <= 0) {
    return [];
  }

  const ticks = [];
  const first = Math.ceil(low / step);
  for (let i = 0; i <= 2 * count + 2 && (first + i) * step <= high; i++) {
    ticks.push((first + i) * step);
  }

  return ticks;
}

function fixedTicks([low, high], step) {
  const ticks = [];
  for (let at = Math.ceil(low / step) * step; at <= high && ticks.length < 100; at += step) {
    const d = date(at);
    let label = step >= DAY ? day(d) : clock(d);
    if (step < DAY && at % DAY === 0) {
      label = day(d);
    } else if (step < MINUTE) {
      label = `${clock(d)}:${two(d.getUTCSeconds())}`;
      label += step < SECOND ? `.${String(d.getUTCMilliseconds()).padStart(3, "0")}` : "";
    }

    ticks.push({ at, label });
  }

  return ticks;
}

function monthTicks([low, high], months) {
  const start = date(low);
  const ticks = [];
  let index = Math.floor((start.getUTCFullYear() * 12 + start.getUTCMonth()) / months) * months;
  for (let i = 0; i < 100; i++, index += months) {
    const utc = new Date(0);
    utc.setUTCFullYear(Math.floor(index / 12), ((index % 12) + 12) % 12, 1);
    const at = utc.getTime() * 1000;
    if (!(at <= high)) {
      break;
    }

    if (at >= low) {
      const year = String(utc.getUTCFullYear());
      ticks.push({ at, label: months >= 12 ? year : `${MONTHS[utc.getUTCMonth()]} ${year}` });
    }
  }

  return ticks;
}

/** At most about count ticks on round UTC times, each with its label. */
export function timeTicks(domain, count) {
  const rough = (domain[1] - domain[0]) / Math.max(1, count);
  const step = STEPS.find((s) => s >= rough);
  if (step !== undefined) {
    return fixedTicks(domain, step);
  }

  const months = rough / (30 * DAY);
  const whole = [1, 2, 3, 6, 12, 24, 60, 120, 240, 600, 1200].find((m) => m >= months) ?? 1200;
  return monthTicks(domain, whole);
}
