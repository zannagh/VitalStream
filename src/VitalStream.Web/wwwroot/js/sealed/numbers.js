// Numbers as the server's pages write them (C# "0.######": 15 significant digits, then at most six decimals, half away
// from zero), and JSON read so that whole numbers can be told from ones written with a fraction, as .NET's TryGetInt64
// does. The payload is untrusted text: anything unexpected has no number.

/** A JSON number with the text it was written as, when the browser tells it (JSON.parse source text). */
export class JsonNumber {
  constructor(value, source) {
    this.value = value;
    this.source = source;
  }
}

/** A string with a lone surrogate: .NET cannot read it as text, so whatever reads it gives up. */
export class BadString {}

/** .NET's JsonDocument refuses more than 64 levels of nesting. */
const MAX_DEPTH = 64;

/**
 * JSON.parse with every number kept as a JsonNumber and every string with a lone surrogate as a BadString; null when the
 * text is not JSON or nests deeper than .NET reads.
 */
export function parseJson(text) {
  if (depthOf(text) > MAX_DEPTH) return null;
  try {
    return JSON.parse(text, (key, value, context) => {
      if (typeof value === "number") return new JsonNumber(value, context?.source);
      return typeof value === "string" && !value.isWellFormed() ? new BadString() : value;
    });
  } catch {
    return null;
  }
}

/** A string field's text, or null when it is not a string; throws for a BadString, as .NET's GetString does. */
export function text(value) {
  if (value instanceof BadString) throw new TypeError("A string .NET cannot read.");
  return typeof value === "string" ? value : null;
}

// The deepest nesting of arrays and objects, outside strings.
function depthOf(json) {
  let [depth, deepest, inString, escaped] = [0, 0, false, false];
  for (const c of json) {
    if (inString) {
      [escaped, inString] = [!escaped && c === "\\", escaped || c !== '"'];
    } else if (c === '"') {
      inString = true;
    } else if (c === "[" || c === "{") {
      deepest = Math.max(deepest, ++depth);
    } else if (c === "]" || c === "}") {
      depth--;
    }
  }
  return deepest;
}

export const isObject = (value) =>
  typeof value === "object" && value !== null && !Array.isArray(value) && !(value instanceof JsonNumber) && !(value instanceof BadString);

/** A finite number, as .NET's TryGetDouble plus IsFinite take it. */
export const finite = (value) => (value instanceof JsonNumber && Number.isFinite(value.value) ? value.value : null);

/** A whole number written without fraction or exponent, as .NET's TryGetInt64 takes it; null otherwise. */
export function whole(value) {
  if (!(value instanceof JsonNumber) || !Number.isSafeInteger(value.value)) return null;
  return value.source === undefined || /^-?\d+$/.test(value.source) ? value.value : null;
}

/** C# number.ToString("0.######", InvariantCulture). */
export const formatNumber = (number) => formatFixed(number, 6, false);

/**
 * C# custom formats "0.0…" (zeros kept) and "0.#…" (zeros dropped) with `decimals` places: 15 significant digits first,
 * then rounded half away from zero, as .NET writes doubles.
 */
export function formatFixed(number, decimals, keepZeros) {
  const negative = number < 0 || Object.is(number, -0);
  const [digits, exponent] = significant(Math.abs(number));
  return (negative ? "-" : "") + roundTo(digits, exponent, decimals, keepZeros);
}

/** Math.Round(double) of .NET: to the nearest whole number, halves to the even one. */
export function roundHalfEven(number) {
  const floor = Math.floor(number);
  const diff = number - floor;
  if (diff > 0.5) return floor + 1;
  if (diff < 0.5) return floor;
  return floor % 2 === 0 ? floor : floor + 1;
}

// The 15 significant digits .NET starts from, and the position of the decimal point after the first digit.
function significant(number) {
  if (number === 0) return ["0", 0];
  const [mantissa, exp] = number.toExponential(14).split("e");
  return [mantissa.replace(".", ""), Number(exp)];
}

// Rounds the digits d1d2…d15 × 10^(exponent-14) to `decimals` places, half away from zero.
function roundTo(digits, exponent, decimals, keepZeros) {
  const point = exponent + 1;
  let whole = point > 0 ? digits.slice(0, point).padEnd(point, "0") : "0";
  let fraction = point > 0 ? digits.slice(point) : "0".repeat(-point) + digits;
  if (fraction.length > decimals) {
    const up = fraction[decimals] >= "5";
    fraction = fraction.slice(0, decimals);
    if (up) [whole, fraction] = carry(whole, fraction, decimals);
  }
  fraction = keepZeros ? fraction.padEnd(decimals, "0") : fraction.replace(/0+$/, "");
  whole = whole.replace(/^0+(?=\d)/, "");
  return fraction ? `${whole}.${fraction}` : whole;
}

function carry(whole, fraction, decimals) {
  const sum = (BigInt(whole + fraction.padEnd(decimals, "0")) + 1n).toString().padStart(decimals + 1, "0");
  return decimals === 0 ? [sum, ""] : [sum.slice(0, -decimals), sum.slice(-decimals)];
}
