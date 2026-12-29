// QR Model 2, byte mode, error correction L and mask 0. Only the versions needed for approval JSON are emitted.
const VERSIONS = [
  { version: 10, data: 274, blocks: 4, parity: 18, alignment: [6, 28, 50] },
  { version: 17, data: 647, blocks: 6, parity: 28, alignment: [6, 30, 54, 78] },
  { version: 23, data: 1094, blocks: 9, parity: 30, alignment: [6, 30, 54, 78, 102] },
];

export function qrMatrix(text) {
  const bytes = new TextEncoder().encode(text);
  const spec = VERSIONS.find(({ data }) => bytes.length <= data - 3);
  if (!spec) throw new RangeError("The approval code is too long to draw.");
  const grid = patterns(spec);
  place(grid, interleave(encode(bytes, spec.data), spec));
  return grid;
}

function encode(bytes, capacity) {
  const bits = [];
  const append = (value, size) => {
    for (let bit = size - 1; bit >= 0; bit--) bits.push((value >>> bit) & 1);
  };
  append(4, 4);
  append(bytes.length, 16);
  for (const byte of bytes) append(byte, 8);
  append(0, 4);
  const result = [];
  for (let i = 0; i < bits.length; i += 8) result.push(bits.slice(i, i + 8).reduce((byte, bit) => (byte << 1) | bit, 0));
  for (let pad = 0; result.length < capacity; pad++) result.push(pad % 2 === 0 ? 236 : 17);
  return result;
}

// Reed–Solomon error correction over QR's GF(256), with primitive polynomial x^8 + x^4 + x^3 + x^2 + 1.
function multiply(left, right) {
  let result = 0;
  while (right > 0) {
    if (right & 1) result ^= left;
    left = (left << 1) ^ ((left & 128) ? 285 : 0);
    right >>>= 1;
  }
  return result;
}

function generator(degree) {
  let coefficients = [1];
  let root = 1;
  for (let i = 0; i < degree; i++) {
    coefficients = [...coefficients, 0].map((value, j) => value ^ multiply(coefficients[j - 1] ?? 0, root));
    root = multiply(root, 2);
  }
  return coefficients.slice(1);
}

function parityFor(bytes, coefficients) {
  const rest = coefficients.map(() => 0);
  for (const byte of bytes) {
    const factor = byte ^ rest.shift();
    rest.push(0);
    coefficients.forEach((value, i) => { rest[i] ^= multiply(value, factor); });
  }
  return rest;
}

function interleave(words, { blocks, parity }) {
  const data = [];
  const coefficients = generator(parity);
  const short = Math.floor(words.length / blocks);
  let start = 0;
  for (let i = 0; i < blocks; i++) {
    const end = start + short + Number(i >= blocks - words.length % blocks);
    data.push(words.slice(start, end));
    start = end;
  }
  const columns = (rows) => Array.from({ length: rows.at(-1).length }, (_, i) =>
    rows.flatMap((row) => i < row.length ? [row[i]] : [])).flat();
  return [...columns(data), ...columns(data.map((row) => parityFor(row, coefficients)))];
}

function patterns({ version, alignment }) {
  const size = 17 + 4 * version;
  const grid = Array.from({ length: size }, () => new Int8Array(size).fill(-1));
  for (let i = 0; i < size; i++) {
    grid[6][i] = Number(i % 2 === 0);
    grid[i][6] = Number(i % 2 === 0);
  }
  square(grid, 3, 3, 4, (distance) => distance !== 2 && distance !== 4);
  square(grid, size - 4, 3, 4, (distance) => distance !== 2 && distance !== 4);
  square(grid, 3, size - 4, 4, (distance) => distance !== 2 && distance !== 4);
  const last = alignment.at(-1);
  for (const y of alignment) {
    for (const x of alignment) {
      if ((y === 6 && (x === 6 || x === last)) || (y === last && x === 6)) continue;
      square(grid, x, y, 2, (distance) => distance !== 1);
    }
  }
  information(grid, version);
  return grid;
}

function square(grid, x, y, radius, dark) {
  for (let dy = -radius; dy <= radius; dy++) {
    for (let dx = -radius; dx <= radius; dx++) {
      if (grid[y + dy]?.[x + dx] !== undefined) grid[y + dy][x + dx] = Number(dark(Math.max(Math.abs(dx), Math.abs(dy))));
    }
  }
}

function information(grid, version) {
  const size = grid.length;
  const format = (bit) => (0x77c4 >>> bit) & 1; // Level L, mask 0, with BCH and the fixed format XOR.
  for (let i = 0; i < 15; i++) {
    if (i < 6) grid[i][8] = format(i);
    else if (i < 8) grid[i + 1][8] = format(i);
    else grid[8][i === 8 ? 7 : 14 - i] = format(i);
    if (i < 8) grid[8][size - 1 - i] = format(i);
    else grid[size - 15 + i][8] = format(i);
  }
  grid[size - 8][8] = 1;
  let remainder = version;
  for (let i = 0; i < 12; i++) remainder = (remainder << 1) ^ ((remainder >>> 11) * 0x1f25);
  const encoded = (version << 12) | remainder;
  for (let i = 0; i < 18; i++) {
    const a = size - 11 + i % 3;
    const b = Math.floor(i / 3);
    grid[a][b] = grid[b][a] = (encoded >>> i) & 1;
  }
}

function place(grid, words) {
  const size = grid.length;
  let bit = 0;
  for (let right = size - 1; right >= 1; right -= 2) {
    if (right === 6) right = 5;
    for (let i = 0; i < size; i++) {
      const row = ((right + 1) & 2) === 0 ? size - 1 - i : i;
      for (let col = right; col >= right - 1; col--) {
        if (grid[row][col] !== -1) continue;
        const value = ((words[bit >>> 3] ?? 0) >>> (7 - (bit & 7))) & 1;
        grid[row][col] = value ^ Number((row + col) % 2 === 0);
        bit++;
      }
    }
  }
}

export function paintApprovalCode(canvas, code) {
  const grid = qrMatrix(code);
  const border = 4;
  const scale = 4;
  canvas.width = canvas.height = (grid.length + 2 * border) * scale;
  const context = canvas.getContext("2d");
  if (!context) throw new Error("The approval code could not be drawn.");
  context.fillStyle = "#fff";
  context.fillRect(0, 0, canvas.width, canvas.height);
  context.fillStyle = "#000";
  grid.forEach((row, y) => row.forEach((dark, x) => {
    if (dark) context.fillRect((x + border) * scale, (y + border) * scale, scale, scale);
  }));
}
