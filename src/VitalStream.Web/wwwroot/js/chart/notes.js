// The sentences below the chart: what is summed up, what was left out and why, and what a pointed item holds.
import { categoryLabel } from "./series.js";
import { spanText, timeText, valueText } from "./ticks.js";

const LIMITS = {
  rows: "the limit on samples per view was reached",
  bytes: "the limit on stored data per view was reached",
  time: "reading took too long",
};
const OMITTED = [
  ["unreadable", "could not be read"],
  ["tooLarge", "are too large to read here"],
  ["noNumber", "carry no number"],
  ["otherUnit", "are in another unit"],
  ["summaryUnit", "were summed up by your phone in another unit than the newest samples, as the unit changed in this range"],
  ["duplicate", "were in a second summary of the same day and are drawn once"],
];

const samples = (count) => (count === 1 ? "1 sample" : `${count} samples`);

function limitNote(series) {
  const reason = `because ${LIMITS[series.limit] ?? "a limit was reached"}. Select a shorter range to see them.`;
  if (series.coveredFromUs === null) {
    return `Incomplete: No sample of this range was read, ${reason}`;
  }

  if (series.fromUs !== null && series.coveredFromUs <= series.fromUs) {
    return `Incomplete: not all samples that started before this range and last into it were read, ${reason}`;
  }

  const since = timeText(series.coveredFromUs);
  return `Incomplete: only samples from ${since} UTC on were read; older ones are left out (shaded), also those that last longer, and some that start at that very time may be missing too, ${reason}`;
}

function runningNote(series) {
  const one = series.startedBefore === 1;
  const where = series.bucketed ? "counted in the first step" : `drawn from the start of the view`;
  return `${samples(series.startedBefore)} started before the loaded range and ${one ? "lasts" : "last"} into it; ${one ? "it is" : "they are"} ${where}.`;
}

/** Everything a viewer must know about what the chart does and does not show; the most important first. */
export function notes(series, outside = 0) {
  const result = [];
  if (series.limit !== null) {
    result.push(limitNote(series));
  }

  const left = OMITTED.filter(([key]) => series.omitted[key] > 0).map(([key, why]) => `${series.omitted[key]} ${why}`);
  if (left.length > 0) {
    result.push(`Not drawn, of ${samples(series.rows)} read: ${left.join(", ")}.`);
  }

  if (series.startedBefore > 0) {
    result.push(runningNote(series));
  }

  if (series.summaryBeforeUs !== null && series.summaryBeforeUs !== undefined && series.summaryBeforeUs > (series.fromUs ?? -Infinity)) {
    result.push(`Before ${timeText(series.summaryBeforeUs)} UTC the chart is drawn from your phone's hourly summaries. `
      + "A day is summed up once it is two days old; data that reached your phone after that is not in it. Zoom in to 31 days or less to see the samples.");
  }

  if (outside > 0) {
    result.push("Some values lie outside the value scale. Double click the value axis, or reset, to fit them.");
  }

  if (series.bucketed) {
    const shown = series.category ? "each bar spans the lowest to the highest code" : "the line is the mean, the band spans minimum to maximum";
    result.push(`Summed up in steps of ${spanText(series.bucketUs)}: ${shown}. Zoom in to see single samples.`);
  }

  return result;
}

/** The text of the empty plot, or null when there is something to draw. */
export function emptyText(series) {
  if (series.items.length > 0) {
    return null;
  }

  return series.rows === 0 ? "No samples start in this range." : "No numbers to chart in this range.";
}

function amount(series, type, value) {
  if (series.category) {
    const label = categoryLabel(type, value);
    return label === undefined ? `code ${valueText(value)}` : `${label} (code ${valueText(value)})`;
  }

  return series.unit === "" ? valueText(value) : `${valueText(value)} ${series.unit}`;
}

/** One item in words: value and time, or for a bucket its numbers and stretch. */
export function describe(series, type, item) {
  if (series.bucketed) {
    const values = series.category
      ? `${amount(series, type, item.min)} to ${amount(series, type, item.max)}`
      : `mean ${amount(series, type, item.value)}, min ${valueText(item.min)}, max ${valueText(item.max)}`;
    return `${values}; ${samples(item.count)} from ${timeText(item.at)} to ${timeText(item.end)} UTC`;
  }

  const until = series.category && item.end > item.at ? ` to ${timeText(item.end)}` : "";
  return `${amount(series, type, item.value)}; ${timeText(item.at)}${until} UTC`;
}
