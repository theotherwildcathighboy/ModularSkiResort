/*
 * tools/make-mountain-images.js - the two small pictures the Overview's mountain lays over its painting (src/hub/images/): the dark edge under
 * the words and the low sun's light. Files, because their see-through run cannot come from a stylesheet color.
 * Run: node mod/SkiResortUI/tools/make-mountain-images.js   (writes both, the same bytes each time)
 */
"use strict";
const fs = require("fs");
const path = require("path");
const zlib = require("zlib");

const OUT = path.resolve(__dirname, "..", "src", "hub", "images");
const W = 8, H = 128, EDGE_H = 480;

function crc(buf) {
  let c = ~0;
  for (const b of buf) { c ^= b; for (let k = 0; k < 8; k++) c = c & 1 ? (c >>> 1) ^ 0xedb88320 : c >>> 1; }
  return ~c >>> 0;
}
function chunk(type, data) {
  const head = Buffer.alloc(4), body = Buffer.concat([Buffer.from(type, "ascii"), data]), tail = Buffer.alloc(4);
  head.writeUInt32BE(data.length);
  tail.writeUInt32BE(crc(body));
  return Buffer.concat([head, body, tail]);
}
/** A picture W x H whose color depends on the row only: `at(t)` = [r, g, b, alpha 0..1] for t from 0 (top) to 1 (foot). */
function write(name, at, H) {
  const rows = [];
  for (let y = 0; y < H; y++) {
    const [r, g, b, a] = at(y / (H - 1)), px = Buffer.from([r, g, b, a * 255].map((v) => Math.round(v)));
    rows.push(Buffer.from([0]), ...Array(W).fill(px));
  }
  const ihdr = Buffer.alloc(13);
  ihdr.writeUInt32BE(W, 0);
  ihdr.writeUInt32BE(H, 4);
  ihdr.set([8, 6, 0, 0, 0], 8);
  fs.writeFileSync(path.join(OUT, name), Buffer.concat([Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
    chunk("IHDR", ihdr), chunk("IDAT", zlib.deflateSync(Buffer.concat(rows), { level: 9 })), chunk("IEND", Buffer.alloc(0))]));
}
const smooth = (t) => t * t * (3 - 2 * t);
const mix = (a, b, t) => a + (b - a) * t;

fs.mkdirSync(OUT, { recursive: true });
// see-through at the top, from .mtWords' padding-top on (34 of the 240 rem of .mtEdge) one even dark for white words
write("mountainEdge.png", (t) => [16, 23, 38, 0.82 * smooth(Math.min(1, t * 240 / 34))], EDGE_H);
// a low sun: blue at the top of the sky, bright gold over the hills, warm summits, and a valley in blue shade. Bright colors only: orange over
// the blue sky turns brown
const SUN = [[0, 120, 130, 205, 0.12], [0.2, 255, 200, 120, 0.62], [0.32, 255, 190, 118, 0.42], [0.48, 255, 176, 120, 0.14], [0.62, 130, 130, 170, 0.06], [1, 44, 66, 150, 0.3]];
write("mountainSun.png", (t) => {
  const i = Math.max(1, SUN.findIndex((k) => k[0] >= t)), a = SUN[i - 1], b = SUN[i], u = smooth((t - a[0]) / (b[0] - a[0]));
  return [1, 2, 3, 4].map((k) => mix(a[k], b[k], u));
}, H);
