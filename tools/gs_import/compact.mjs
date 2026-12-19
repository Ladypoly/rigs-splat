// Rewrites a still or spatial archive with compact pages (zlib-quant-1), or reports what that would save.
// node tools/gs_import/compact.mjs in.rigs out.rigs [--full-harmonics]
// Harmonics become numbers of a shared palette (zlib-quant-2, RIGS Player 0.1.16). --full-harmonics keeps them
// for every splat (zlib-quant-1, RIGS Player 0.1.15), which is about twice the size.
// The splats and their order stay the same; only the page codec and the page sizes in the header change.
import fs from 'node:fs'; import zlib from 'node:zlib';
import {quantise, stride, COMPACT, SHARED} from '../../web/convert/core.mjs';
import {train, field, entriesFor, SAMPLES} from '../../web/convert/palette.mjs';
const args = process.argv.slice(2), full = args.includes('--full-harmonics');
const [source, target] = args.filter(a => a !== '--full-harmonics');
if (!source || !target || fs.existsSync(target)) throw new Error('Usage: compact.mjs in.rigs out.rigs (out must not exist)');
const fd = fs.openSync(source, 'r'), read = (at, n) => { const b = Buffer.alloc(n); if (fs.readSync(fd, b, 0, n, at) !== n) throw new Error('The archive is cut short.'); return b; };
const head = read(0, 12), length = head.readUInt32LE(4), text = read(12, length);
if (head.toString('latin1', 0, 4) !== 'RGS6' || zlib.crc32(text) !== head.readUInt32LE(8)) throw new Error('Not an RGS6 archive.');
const meta = JSON.parse(text.toString());
if (meta.codec !== 'zlib-planes' || !['static-gs-1', 'spatial-gs-1'].includes(meta.profile)) throw new Error(`Nothing to do for ${meta.profile} with ${meta.codec}.`);
const rest = meta.rest, still = meta.profile === 'static-gs-1', wide = stride(rest), width = 14 + rest;
const half = new Float32Array(65536);
for (let i = 0; i < 65536; i++) { const e = i >> 10 & 31, m = i & 1023, s = i & 32768 ? -1 : 1; half[i] = e === 0 ? s * m * 2 ** -24 : e === 31 ? (m ? NaN : s * Infinity) : s * (1 + m / 1024) * 2 ** (e - 15); }
const count = (page, j) => still ? meta.counts[j] : page.length / wide;
const pair = (page, lead, n, k, i) => page[lead + k * n + i] | page[lead + (k + 1) * n + i] << 8;
// First pass: harmonics of evenly spread splats, to build the palette from.
let pal = null, entry = '';
if (rest && !full) {
  let stored = 0, at = 12 + length;
  if (still) stored = meta.counts[0]; else for (let j = 0; j < meta.sizes.length; j++) { stored += zlib.inflateSync(read(at, meta.sizes[j])).length / wide; at += meta.sizes[j]; }
  const every = Math.max(1, Math.ceil(stored / SAMPLES)), sample = new Float32Array((Math.ceil(stored / every) + 1) * rest);
  let seen = 0, kept = 0; at = 12 + length;
  for (let j = 0; j < (still ? 1 : meta.sizes.length); j++) {
    const page = zlib.inflateSync(read(at, meta.sizes[j])); at += meta.sizes[j];
    const n = count(page, j), lead = still ? 32 * Math.ceil(n / 64) : 0;
    for (let i = (every - seen % every) % every; i < n; i += every) { for (let k = 0; k < rest; k++) sample[kept * rest + k] = half[pair(page, lead, n, 36 + 2 * k, i)]; kept++; }
    seen += n;
  }
  const began = Date.now();
  pal = train(sample, kept, rest, entriesFor(stored), f => process.stderr.write(`\rpalette ${Math.round(f * 100)} %`));
  entry = await field(pal, async b => zlib.deflateSync(b));
  process.stderr.write(`\rpalette of ${pal.count} entries from ${kept} samples in ${((Date.now() - began) / 1000).toFixed(1)} s\n`);
}
const temp = target + '.part', out = fs.openSync(temp, 'w'), sizes = [];
let at = 12 + length, splats = 0;
for (let j = 0; j < meta.sizes.length; j++) {
  const page = zlib.inflateSync(read(at, meta.sizes[j])); at += meta.sizes[j];
  // A still page starts with one 32-byte box for every 64 splats.
  const n = count(page, j);
  const lead = still ? 32 * Math.ceil(n / 64) : 0;
  if (!Number.isInteger(n) || page.length !== lead + n * wide) throw new Error(`Page ${j} has an unexpected length.`);
  const rows = new Float32Array(n * width), bytes = new Uint8Array(4), float = new Float32Array(bytes.buffer);
  const two = (k, i) => page[lead + k * n + i] | page[lead + (k + 1) * n + i] << 8;
  for (let i = 0; i < n; i++) {
    const o = i * width;
    for (let d = 0; d < 3; d++) { for (let k = 0; k < 4; k++) bytes[k] = page[lead + (4 * d + k) * n + i]; rows[o + d] = float[0]; }
    for (let k = 0; k < 4; k++) rows[o + 3 + k] = (two(12 + 2 * k, i) << 16 >> 16) / 32767;
    for (let k = 0; k < 7; k++) rows[o + 7 + k] = half[two(20 + 2 * k, i)];
    for (let k = 0; k < rest; k++) rows[o + 14 + k] = half[two(36 + 2 * k, i)];
  }
  const tight = quantise(rows, n, rest, width, lead, pal);
  // The boxes of a still page are kept: positions move by less than a box corner is rounded.
  if (lead) tight.data.set(page.subarray(0, lead));
  const packed = zlib.deflateSync(tight.data);
  fs.writeSync(out, packed); sizes.push(packed.length); splats += n;
  if (j % 500 === 0) process.stderr.write(`\rpage ${j} of ${meta.sizes.length}`);
}
if (at !== fs.fstatSync(fd).size) throw new Error('The archive has bytes after the last page.');
fs.closeSync(out);
const codec = pal ? SHARED : COMPACT;
const fresh = Buffer.from(text.toString().replace('"codec":"zlib-planes"', `${entry}"codec":"${codec}"`).replace(/"sizes":\s*\[[^\]]*\]/, `"sizes":[${sizes}]`));
const check = JSON.parse(fresh.toString());
if (check.codec !== codec || check.sizes.length !== sizes.length) throw new Error('The header could not be rewritten.');
const start = Buffer.alloc(12); start.write('RGS6', 'latin1'); start.writeUInt32LE(fresh.length, 4); start.writeUInt32LE(zlib.crc32(fresh), 8);
const final = fs.openSync(target, 'w'), part = fs.openSync(temp, 'r'), block = Buffer.alloc(1 << 24);
fs.writeSync(final, start); fs.writeSync(final, fresh);
for (let n; (n = fs.readSync(part, block, 0, block.length)) > 0;) fs.writeSync(final, block, 0, n);
fs.closeSync(part); fs.closeSync(final); fs.unlinkSync(temp);
const before = fs.fstatSync(fd).size, after = fs.statSync(target).size;
console.log(`\n${splats.toLocaleString('en')} splats in ${sizes.length} pages: ${(before / 1e6).toFixed(1)} MB -> ${(after / 1e6).toFixed(1)} MB (${(100 - 100 * after / before).toFixed(0)} % smaller)`);
