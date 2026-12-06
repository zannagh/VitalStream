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

/** JSON.parse with every number kept as a JsonNumber; null when the text is not JSON. */
export function parseJson(text) {
  try {
    return JSON.parse(text, (key, value, context) => (typeof value === "number" ? new JsonNumber(value, context?.source) : value));
  } catch {
    return null;
  }
}

export const isObject = (value) => typeof value === "object" && value !== null && !Array.isArray(value) && !(value instanceof JsonNumber);

/** A finite number, as .NET's TryGetDouble plus IsFinite take it. */
export const finite = (value) => (value instanceof JsonNumber && Number.isFinite(value.value) ? value.value : null);

/** A whole number written without fraction or exponent, as .NET's TryGetInt64 takes it; null otherwise. */
export function whole(value) {
  if (!(value instanceof JsonNumber) || !Number.isSafeInteger(value.value)) return null;
  return value.source === undefined || /^-?\d+$/.test(value.source) ? value.value : null;
}

/** C# number.ToString("0.######", InvariantCulture). */
export function formatNumber(number) {
  const negative = number < 0 || Object.is(number, -0);
  const [digits, exponent] = significant(Math.abs(number));
  const rounded = roundSix(digits, exponent);
  return (negative ? "-" : "") + rounded;
}

// The 15 significant digits .NET starts from, and the position of the decimal point after the first digit.
function significant(number) {
  if (number === 0) return ["0", 0];
  const [mantissa, exp] = number.toExponential(14).split("e");
  return [mantissa.replace(".", ""), Number(exp)];
}

// Rounds the digits d1d2…d15 × 10^(exponent-14) to six decimals, half away from zero, and writes them without trailing zeros.
function roundSix(digits, exponent) {
  const point = exponent + 1;
  let whole = point > 0 ? digits.slice(0, point).padEnd(point, "0") : "0";
  let fraction = point > 0 ? digits.slice(point) : "0".repeat(-point) + digits;
  if (fraction.length > 6) {
    const up = fraction[6] >= "5";
    fraction = fraction.slice(0, 6);
    if (up) [whole, fraction] = carry(whole, fraction);
  }
  fraction = fraction.replace(/0+$/, "");
  whole = whole.replace(/^0+(?=\d)/, "");
  return fraction ? `${whole}.${fraction}` : whole;
}

function carry(whole, fraction) {
  const sum = (BigInt(whole + fraction.padEnd(6, "0")) + 1n).toString().padStart(7, "0");
  return [sum.slice(0, -6), sum.slice(-6)];
}
