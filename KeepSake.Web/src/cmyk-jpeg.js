/**
 * A baseline JPEG encoder for CMYK pixels. Browsers can only write RGB JPEGs.
 * The four inks are stored as they are, at full resolution and with the same quality.
 */
const ZIGZAG = [
  0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
  35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63,
];
// The example tables of the JPEG standard (ITU T.81, annex K).
const QUANTISATION = [
  16, 11, 10, 16, 24, 40, 51, 61, 12, 12, 14, 19, 26, 58, 60, 55, 14, 13, 16, 24, 40, 57, 69, 56, 14, 17, 22, 29, 51, 87, 80, 62,
  18, 22, 37, 56, 68, 109, 103, 77, 24, 35, 55, 64, 81, 104, 113, 92, 49, 64, 78, 87, 103, 121, 120, 101, 72, 92, 95, 98, 112, 100, 103, 99,
];
const DC_COUNTS = [0, 1, 5, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0];
const DC_VALUES = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11];
const AC_COUNTS = [0, 2, 1, 3, 3, 2, 4, 3, 5, 5, 4, 4, 0, 0, 1, 125];
const AC_VALUES = [
  0x01, 0x02, 0x03, 0x00, 0x04, 0x11, 0x05, 0x12, 0x21, 0x31, 0x41, 0x06, 0x13, 0x51, 0x61, 0x07, 0x22, 0x71, 0x14, 0x32, 0x81, 0x91, 0xa1, 0x08,
  0x23, 0x42, 0xb1, 0xc1, 0x15, 0x52, 0xd1, 0xf0, 0x24, 0x33, 0x62, 0x72, 0x82, 0x09, 0x0a, 0x16, 0x17, 0x18, 0x19, 0x1a, 0x25, 0x26, 0x27, 0x28,
  0x29, 0x2a, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3a, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49, 0x4a, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59,
  0x5a, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69, 0x6a, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7a, 0x83, 0x84, 0x85, 0x86, 0x87, 0x88, 0x89,
  0x8a, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9a, 0xa2, 0xa3, 0xa4, 0xa5, 0xa6, 0xa7, 0xa8, 0xa9, 0xaa, 0xb2, 0xb3, 0xb4, 0xb5, 0xb6,
  0xb7, 0xb8, 0xb9, 0xba, 0xc2, 0xc3, 0xc4, 0xc5, 0xc6, 0xc7, 0xc8, 0xc9, 0xca, 0xd2, 0xd3, 0xd4, 0xd5, 0xd6, 0xd7, 0xd8, 0xd9, 0xda, 0xe1, 0xe2,
  0xe3, 0xe4, 0xe5, 0xe6, 0xe7, 0xe8, 0xe9, 0xea, 0xf1, 0xf2, 0xf3, 0xf4, 0xf5, 0xf6, 0xf7, 0xf8, 0xf9, 0xfa,
];
const AAN = [1, 1.387039845, 1.306562965, 1.175875602, 1, 0.785694958, 0.5411961, 0.275899379];

function huffmanCodes(counts, values) {
  const codes = new Uint16Array(256);
  const lengths = new Uint8Array(256);
  let code = 0;
  let index = 0;
  for (let length = 1; length <= 16; length += 1) {
    for (let n = 0; n < counts[length - 1]; n += 1) {
      codes[values[index]] = code;
      lengths[values[index]] = length;
      code += 1;
      index += 1;
    }
    code <<= 1;
  }
  return { codes, lengths };
}
const DC = huffmanCodes(DC_COUNTS, DC_VALUES);
const AC = huffmanCodes(AC_COUNTS, AC_VALUES);

/** The fast discrete cosine transform of Arai, Agui and Nakajima, over one row (step 1) or column (step 8). */
function transform(d, start, step) {
  const s0 = d[start] + d[start + 7 * step], s7 = d[start] - d[start + 7 * step];
  const s1 = d[start + step] + d[start + 6 * step], s6 = d[start + step] - d[start + 6 * step];
  const s2 = d[start + 2 * step] + d[start + 5 * step], s5 = d[start + 2 * step] - d[start + 5 * step];
  const s3 = d[start + 3 * step] + d[start + 4 * step], s4 = d[start + 3 * step] - d[start + 4 * step];
  const e0 = s0 + s3, e3 = s0 - s3, e1 = s1 + s2, e2 = s1 - s2;
  const z1 = (e2 + e3) * 0.707106781;
  d[start] = e0 + e1;
  d[start + 4 * step] = e0 - e1;
  d[start + 2 * step] = e3 + z1;
  d[start + 6 * step] = e3 - z1;
  const o0 = s4 + s5, o1 = s5 + s6, o2 = s6 + s7;
  const z5 = (o0 - o2) * 0.382683433;
  const z2 = 0.5411961 * o0 + z5;
  const z4 = 1.306562965 * o2 + z5;
  const z3 = o1 * 0.707106781;
  const z11 = s7 + z3, z13 = s7 - z3;
  d[start + 5 * step] = z13 + z2;
  d[start + 3 * step] = z13 - z2;
  d[start + step] = z11 + z4;
  d[start + 7 * step] = z11 - z4;
}

/** Takes the picture in bands from top to bottom. Every band but the last must be a multiple of 8 rows high. */
export class CmykJpegEncoder {
  constructor(width, height, quality = 94) {
    this.width = width;
    this.parts = [];
    this.out = new Uint8Array(1 << 20);
    this.length = 0;
    this.bits = 0;
    this.bitCount = 0;
    this.previous = [0, 0, 0, 0];
    const scale = quality < 50 ? 5000 / quality : 200 - quality * 2;
    const table = QUANTISATION.map((value) => Math.min(255, Math.max(1, Math.floor((value * scale + 50) / 100))));
    this.divisors = Float32Array.from(table, (value, i) => 1 / (value * AAN[i >> 3] * AAN[i & 7] * 8));
    this.block = new Float32Array(64);
    this.levels = new Int32Array(64);
    const word = (value) => [value >> 8, value & 255];
    this.bytes([
      0xff, 0xd8,
      0xff, 0xdb, ...word(67), 0, ...ZIGZAG.map((position) => table[position]),
      0xff, 0xc0, ...word(20), 8, ...word(height), ...word(width), 4, 1, 0x11, 0, 2, 0x11, 0, 3, 0x11, 0, 4, 0x11, 0,
      0xff, 0xc4, ...word(19 + DC_VALUES.length), 0x00, ...DC_COUNTS, ...DC_VALUES,
      0xff, 0xc4, ...word(19 + AC_VALUES.length), 0x10, ...AC_COUNTS, ...AC_VALUES,
      0xff, 0xda, ...word(14), 4, 1, 0, 2, 0, 3, 0, 4, 0, 0, 63, 0,
    ]);
  }

  bytes(values) {
    for (const value of values) this.out[this.length++] = value;
  }

  write(code, length) {
    this.bits = (this.bits << length) | code;
    this.bitCount += length;
    while (this.bitCount >= 8) {
      this.bitCount -= 8;
      const byte = (this.bits >> this.bitCount) & 255;
      this.out[this.length++] = byte;
      if (byte === 255) this.out[this.length++] = 0;
    }
    this.bits &= (1 << this.bitCount) - 1;
  }

  /** @param cmyk four bytes per pixel, `rows` full rows. */
  add(cmyk, rows) {
    const { width } = this;
    for (let top = 0; top < rows; top += 8) {
      for (let left = 0; left < width; left += 8) {
        // One block takes at most a few hundred bytes.
        if (this.length > this.out.length - 4096) this.flush();
        for (let ink = 0; ink < 4; ink += 1) this.encodeBlock(cmyk, rows, left, top, ink);
      }
    }
  }

  encodeBlock(cmyk, rows, left, top, ink) {
    const { block, levels, divisors, width } = this;
    for (let y = 0; y < 8; y += 1) {
      const row = Math.min(top + y, rows - 1) * width;
      for (let x = 0; x < 8; x += 1) block[y * 8 + x] = cmyk[(row + Math.min(left + x, width - 1)) * 4 + ink] - 128;
    }
    for (let i = 0; i < 64; i += 8) transform(block, i, 1);
    for (let i = 0; i < 8; i += 1) transform(block, i, 8);
    let last = 0;
    for (let i = 0; i < 64; i += 1) {
      const position = ZIGZAG[i];
      const level = Math.round(block[position] * divisors[position]);
      levels[i] = i ? Math.max(-1023, Math.min(1023, level)) : level;
      if (levels[i] && i) last = i;
    }
    const difference = levels[0] - this.previous[ink];
    this.previous[ink] = levels[0];
    this.writeLevel(DC, 0, difference);
    let zeros = 0;
    for (let i = 1; i <= last; i += 1) {
      if (!levels[i]) { zeros += 1; continue; }
      for (; zeros > 15; zeros -= 16) this.write(AC.codes[0xf0], AC.lengths[0xf0]);
      this.writeLevel(AC, zeros << 4, levels[i]);
      zeros = 0;
    }
    if (last < 63) this.write(AC.codes[0], AC.lengths[0]);
  }

  writeLevel(table, run, level) {
    const size = level ? 32 - Math.clz32(Math.abs(level)) : 0;
    this.write(table.codes[run | size], table.lengths[run | size]);
    if (size) this.write(level < 0 ? level + (1 << size) - 1 : level, size);
  }

  flush() {
    this.parts.push(new Blob([this.out.subarray(0, this.length)]));
    this.length = 0;
  }

  finish() {
    if (this.bitCount) this.write((1 << (8 - this.bitCount)) - 1, 8 - this.bitCount);
    this.bytes([0xff, 0xd9]);
    this.flush();
    return new Blob(this.parts);
  }
}
