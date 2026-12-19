// Shared pieces of the RIGS packer: spatial ordering, splat merging and record encoding.
// Ports RigsPacker.cs and SplatMerge.cs from the Unity converter so both write the same archives.
// Float math follows the C# single precision steps with Math.fround where it changes results.
import {nearest} from './palette.mjs';
const fr = Math.fround;

// ---- Points: x, y, z as float32 and the source row id, four slots each ----------------------------

export class Points {
  constructor(n) { this.buffer = new ArrayBuffer(n * 16); this.f = new Float32Array(this.buffer); this.i = new Int32Array(this.buffer); this.n = n; }
  static wrap(buffer) { const p = Object.create(Points.prototype); p.buffer = buffer; p.f = new Float32Array(buffer); p.i = new Int32Array(buffer); p.n = buffer.byteLength / 16; return p; }
}

export function percentile(sorted, q) {
  const at = (sorted.length - 1) * q / 100, i = Math.floor(at);
  return i + 1 < sorted.length ? fr(sorted[i] + (sorted[i + 1] - sorted[i]) * (at - i)) : sorted[i];
}

function widest(P, base, n, robust) {
  const f = P.f;
  let best = 0, span = -1;
  const step = robust ? Math.max(1, Math.floor(n / 512)) : 1, count = Math.floor((n + step - 1) / step);
  const v = robust ? new Float32Array(count) : null;
  for (let d = 0; d < 3; d++) {
    let s;
    if (robust) {
      for (let i = 0; i < count; i++) v[i] = f[(base + i * step) * 4 + d];
      v.sort(); s = fr(percentile(v, 96) - percentile(v, 4));
    } else {
      let lo = Infinity, hi = -Infinity;
      for (let i = 0; i < n; i++) { const a = f[(base + i) * 4 + d]; if (a < lo) lo = a; if (a > hi) hi = a; }
      s = fr(hi - lo);
    }
    if (s > span) { span = s; best = d; }
  }
  return best;
}

// Smallest k values first along one axis. Same pivots and swaps as the C# quickselect.
function select(P, base, n, k, d) {
  const f = P.f, u = P.i;
  const ax = j => f[(base + j) * 4 + d];
  let lo = 0, hi = n - 1;
  while (lo < hi) {
    const a = ax(lo), b = ax((lo + hi) >> 1), c = ax(hi);
    const pivot = Math.max(Math.min(a, b), Math.min(Math.max(a, b), c));
    let i = lo, j = hi;
    while (i <= j) {
      while (ax(i) < pivot) i++;
      while (ax(j) > pivot) j--;
      if (i <= j) {
        const x = (base + i) * 4, y = (base + j) * 4;
        for (let s = 0; s < 4; s++) { const t = u[x + s]; u[x + s] = u[y + s]; u[y + s] = t; }
        i++; j--;
      }
    }
    if (k <= j) hi = j; else if (k >= i) lo = i; else return;
  }
}

export function split(P, base, n, depth) {
  if (depth === 0) return;
  const mid = n >> 1;
  select(P, base, n, mid, widest(P, base, n, true));
  split(P, base, mid, depth - 1); split(P, base + mid, n - mid, depth - 1);
}

// Neighbours in space become neighbours in the list, down to groups of eight.
export function order(P, base, n) {
  if (n <= 8) return;
  const mid = n >> 1;
  select(P, base, n, mid, widest(P, base, n, n > 4096));
  order(P, base, mid); order(P, base + mid, n - mid);
}

// ---- Encoding -----------------------------------------------------------------------------------

const f32 = new Float32Array(1), u32 = new Uint32Array(f32.buffer);
// IEEE half, rounding to nearest even like NumPy.
export function half(value) {
  f32[0] = value;
  const f = u32[0], sign = (f >>> 16) & 0x8000; let e = (f >>> 23) & 255; let m = f & 0x7fffff;
  if (e === 255) return sign | 0x7c00 | (m !== 0 ? 0x200 : 0);
  e -= 112;
  if (e >= 31) return sign | 0x7bff;
  if (e <= 0) {
    if (e < -10) return sign;
    m |= 0x800000; const s = 14 - e; let h = m >>> s; const left = m & ((1 << s) - 1), mid = 1 << (s - 1);
    if (left > mid || (left === mid && (h & 1) !== 0)) h++;
    return sign | h;
  }
  let r = (e << 10) | (m >>> 13); const low = m & 0x1fff;
  if (low > 0x1000 || (low === 0x1000 && (r & 1) !== 0)) r++;
  return sign | (r >= 0x7c00 ? 0x7bff : r);
}
// Math.Round in C# rounds halves to even.
function roundEven(x) { const r = Math.round(x); return (r - x === .5 && r % 2 !== 0) ? r - 1 : r; }

export const stride = rest => 36 + 4 * ((rest + 1) >> 1);

export function records(rows, count, rest, width) {
  const s = stride(rest), out = new Uint8Array(count * s), v = new DataView(out.buffer);
  for (let i = 0; i < count; i++) {
    const r = i * width, o = i * s;
    for (let k = 0; k < 3; k++) v.setFloat32(o + 4 * k, rows[r + k], true);
    for (let k = 0; k < 4; k++) v.setInt16(o + 12 + 2 * k, roundEven(fr(rows[r + 3 + k] * 32767)), true);
    for (let k = 0; k < 7; k++) v.setUint16(o + 20 + 2 * k, half(rows[r + 7 + k]), true);
    for (let k = 0; k < rest; k++) v.setUint16(o + 36 + 2 * k, half(rows[r + 14 + k]), true);
  }
  return out;
}

// ---- Compact pages ("zlib-quant-1") --------------------------------------------------------------
//
// A compact page holds, before compression:
//   room               bytes the caller fills in (the group boxes of a static tier)
//   24 bytes per run   for every 64 splats: lowest x y z, then the step of x y z, as float32
//   24 bytes           lowest value and step of the log scales, the DC colours and the harmonics, as float32
//   20 + rest planes   one byte plane per byte of a splat:
//     0-5    position, three uint16 from 0 to 16383: value = lowest + number * step of its run
//     6-9    rotation, one uint32: bits 0-1 name the largest of w x y z, which is left out and positive,
//            then three 10 bit numbers for the others in order: value = (number / 1023 - 0.5) * sqrt(2)
//     10-15  log scales, three uint16 from 0 to 1023
//     16     opacity, 0 to 255
//     17-19  DC colours, 0 to 255
//     20-    harmonics, 0 to 255
// Codec "zlib-quant-2" has two planes from 20 instead: the uint16 number of the splat's entry in the palette of
// the header (palette.mjs). The harmonics range in the page head is then unused.
// All arithmetic is in doubles on float32 inputs, so every converter writes the same bytes.
export const COMPACT = 'zlib-quant-1', SHARED = 'zlib-quant-2';
export const packed = rest => 20 + rest;
const finite = x => x - x === 0;
const pick = (x, lo, step, top) => { const t = Math.floor((x - lo) / step + .5); return t >= top ? top : t > 0 ? t : 0; };

// Returns the page bytes and the positions as the player will read them.
export function quantise(rows, count, rest, width, room = 0, pal = null) {
  const runs = Math.ceil(count / 64), heads = room, page = room + 24 * runs, at = page + 24;
  const data = new Uint8Array(at + count * (pal ? 22 : packed(rest))), v = new DataView(data.buffer), where = new Float32Array(count * 3);
  const put = (plane, i, value, bytes) => { for (let b = 0; b < bytes; b++) data[at + (plane + b) * count + i] = (value >>> (8 * b)) & 255; };
  const range = (from, cols, top, slot) => {
    let lo = Infinity, hi = -Infinity;
    for (let i = 0; i < count; i++) for (let k = 0; k < cols; k++) { const x = rows[i * width + from + k]; if (finite(x)) { if (x < lo) lo = x; if (x > hi) hi = x; } }
    if (!(hi >= lo)) lo = hi = 0;
    let step = fr((hi - lo) / top); if (!(step > 0)) step = 1;
    v.setFloat32(page + 8 * slot, lo, true); v.setFloat32(page + 8 * slot + 4, step, true);
    return [lo, step];
  };
  const [sLo, sStep] = range(7, 3, 1023, 0), [cLo, cStep] = range(11, 3, 255, 1), [hLo, hStep] = rest && !pal ? range(14, rest, 255, 2) : range(14, 0, 255, 2);
  const q = [0, 0, 0, 0];
  for (let g = 0; g < runs; g++) {
    const from = g * 64, to = Math.min(count, from + 64);
    for (let d = 0; d < 3; d++) {
      let lo = Infinity, hi = -Infinity;
      for (let i = from; i < to; i++) { const x = rows[i * width + d]; if (x < lo) lo = x; if (x > hi) hi = x; }
      let step = fr((hi - lo) / 16383); if (!(step > 0)) step = 1;
      v.setFloat32(heads + 24 * g + 4 * d, lo, true); v.setFloat32(heads + 24 * g + 12 + 4 * d, step, true);
      for (let i = from; i < to; i++) { const t = pick(rows[i * width + d], lo, step, 16383); put(2 * d, i, t, 2); where[i * 3 + d] = fr(lo + fr(t * step)); }
    }
  }
  for (let i = 0; i < count; i++) {
    const r = i * width;
    for (let k = 0; k < 4; k++) q[k] = roundEven(fr(rows[r + 3 + k] * 32767));
    let big = 0; for (let k = 1; k < 4; k++) if (Math.abs(q[k]) > Math.abs(q[big])) big = k;
    const length = Math.sqrt(q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3]), scale = length > 0 ? (q[big] < 0 ? -1 : 1) / length : 0;
    let word = big, shift = 2;
    for (let k = 0; k < 4; k++) if (k !== big) { word += pick(q[k] * scale * Math.SQRT1_2 + .5, 0, 1 / 1023, 1023) * 2 ** shift; shift += 10; }
    put(6, i, word, 4);
    for (let k = 0; k < 3; k++) put(10 + 2 * k, i, pick(rows[r + 7 + k], sLo, sStep, 1023), 2);
    put(16, i, pick(rows[r + 10], 0, 1 / 255, 255), 1);
    for (let k = 0; k < 3; k++) put(17 + k, i, pick(rows[r + 11 + k], cLo, cStep, 255), 1);
    if (pal) put(20, i, nearest(pal, rows, r + 14), 2);
    else for (let k = 0; k < rest; k++) put(20 + k, i, pick(rows[r + 14 + k], hLo, hStep, 255), 1);
  }
  return {data, where};
}

export async function squeeze(bytes) {
  return new Uint8Array(await new Response(new Blob([bytes]).stream().pipeThrough(new CompressionStream('deflate'))).arrayBuffer());
}

// Byte planes of all records in a zlib stream. "lead" holds bytes to place before the planes.
export async function deflate(rec, n, s, lead = null) {
  const head = lead ? lead.length : 0, planes = new Uint8Array(head + n * s);
  if (lead) planes.set(lead);
  let d = head;
  for (let k = 0; k < s; k++) for (let i = 0, from = k; i < n; i++, from += s) planes[d++] = rec[from];
  const stream = new Blob([planes]).stream().pipeThrough(new CompressionStream('deflate'));
  return new Uint8Array(await new Response(stream).arrayBuffer());
}

const table = new Uint32Array(256).map((_, n) => { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; return c; });
export function crc32(data) { let c = 0xffffffff; for (let i = 0; i < data.length; i++) c = table[(c ^ data[i]) & 255] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0; }

// Numbers in the page directory, written like the C# converter: rounded to six places, and float32 shortest form.
export function num(v) { const s = (Math.round(v * 1e6) / 1e6).toFixed(6).replace(/\.?0+$/, ''); return s === '-0' ? '0' : s; }
export function real(v) { for (let p = 1; p <= 9; p++) { const x = parseFloat(v.toPrecision(p)); if (fr(x) === v) return String(x); } return String(v); }

// System.Random with a seed, as .NET and Mono implement it, so merges pick the same directions.
export class NetRandom {
  constructor(seed) {
    const MBIG = 2147483647, a = this.a = new Int32Array(56);
    let sub = seed === -2147483648 ? MBIG : Math.abs(seed), mj = 161803398 - sub, mk = 1;
    a[55] = mj;
    for (let i = 1; i < 55; i++) { const ii = (21 * i) % 55; a[ii] = mk; mk = mj - mk; if (mk < 0) mk += MBIG; mj = a[ii]; }
    for (let k = 1; k < 5; k++) for (let i = 1; i < 56; i++) { a[i] -= a[1 + (i + 30) % 55]; if (a[i] < 0) a[i] += MBIG; }
    this.next = 0; this.nextp = 21;
  }
  nextDouble() {
    const a = this.a; let n = this.next + 1, p = this.nextp + 1;
    if (n >= 56) n = 1; if (p >= 56) p = 1;
    let r = a[n] - a[p];
    if (r === 2147483647) r--; if (r < 0) r += 2147483647;
    a[n] = r; this.next = n; this.nextp = p;
    return r * (1 / 2147483647);
  }
}

// ---- Merging: reduce a group of neighbouring splats by joining the pairs that change the picture least --

// Weight of color against distance, and how firmly opacity is kept. Picked on Haus and checked on Lioness.
const SOLID = .6, REACH = 12, C0 = fr(.2820948);

function readPart(p, at, q, j) {
  const s7 = p[at + 7], s8 = p[at + 8], s9 = p[at + 9];
  const area = fr(fr(fr(s7 + s8) + s9) - Math.min(s7, s8, s9));
  q.x[j] = p[at]; q.y[j] = p[at + 1]; q.z[j] = p[at + 2];
  q.r[j] = fr(C0 * p[at + 11]); q.g[j] = fr(C0 * p[at + 12]); q.b[j] = fr(C0 * p[at + 13]);
  q.m[j] = fr(Math.max(p[at + 10], fr(1e-5)) * fr(Math.exp(Math.max(-35, Math.min(15, area)))));
}

function cost(q, a, b, near) {
  const dx = fr(q.x[a] - q.x[b]), dy = fr(q.y[a] - q.y[b]), dz = fr(q.z[a] - q.z[b]);
  const r = fr(q.r[a] - q.r[b]), g = fr(q.g[a] - q.g[b]), u = fr(q.b[a] - q.b[b]);
  const ma = q.m[a], mb = q.m[b];
  const d2 = fr(fr(fr(dx * dx) + fr(dy * dy)) + fr(dz * dz)), c2 = fr(fr(fr(r * r) + fr(g * g)) + fr(u * u));
  return fr(fr(fr(ma * mb) / fr(ma + mb)) * fr(fr(d2 * near) + c2));
}

function arrange(o, n, q, rng) {
  let w = rng.nextDouble() - .5, x = rng.nextDouble() - .5, y = rng.nextDouble() - .5, z = rng.nextDouble() - .5;
  const l = 1 / Math.sqrt(w * w + x * x + y * y + z * z + 1e-12);
  w *= l; x *= l; y *= l; z *= l;
  const a = fr(1 - 2 * (y * y + z * z)), b = fr(2 * (x * y - w * z)), c = fr(2 * (x * z + w * y)), d = fr(2 * (x * y + w * z)), e = fr(1 - 2 * (x * x + z * z)), f = fr(2 * (y * z - w * x)),
    g = fr(2 * (x * z - w * y)), h = fr(2 * (y * z + w * x)), i = fr(1 - 2 * (x * x + y * y));
  const P = o.f, I = o.i;
  for (let j = 0; j < n; j++) {
    const id = I[j * 4 + 3], qx = q.x[id], qy = q.y[id], qz = q.z[id];
    P[j * 4] = fr(fr(fr(a * qx) + fr(b * qy)) + fr(c * qz));
    P[j * 4 + 1] = fr(fr(fr(d * qx) + fr(e * qy)) + fr(f * qz));
    P[j * 4 + 2] = fr(fr(fr(g * qx) + fr(h * qy)) + fr(i * qz));
  }
  order(o, 0, n);
}

const M = new Float64Array(9), R = new Float64Array(9), AX = new Float64Array(9);
function spread(s, at, f, dx, dy, dz) {
  const w = s[at + 3], x = s[at + 4], y = s[at + 5], z = s[at + 6];
  R[0] = 1 - 2 * (y * y + z * z); R[1] = 2 * (x * y - w * z); R[2] = 2 * (x * z + w * y); R[3] = 2 * (x * y + w * z); R[4] = 1 - 2 * (x * x + z * z); R[5] = 2 * (y * z - w * x); R[6] = 2 * (x * z - w * y); R[7] = 2 * (y * z + w * x); R[8] = 1 - 2 * (x * x + y * y);
  const v0 = Math.exp(2 * s[at + 7]), v1 = Math.exp(2 * s[at + 8]), v2 = Math.exp(2 * s[at + 9]), d = [dx, dy, dz];
  for (let i = 0; i < 3; i++) for (let j = 0; j < 3; j++)
    M[i * 3 + j] += f * (R[i * 3] * v0 * R[j * 3] + R[i * 3 + 1] * v1 * R[j * 3 + 1] + R[i * 3 + 2] * v2 * R[j * 3 + 2] + d[i] * d[j]);
}
// Jacobi rotations. Leaves the variances on the diagonal and the directions in the columns of r.
function axes(m, r) {
  for (let i = 0; i < 9; i++) r[i] = i % 4 === 0 ? 1 : 0;
  for (let sweep = 0; sweep < 12; sweep++) {
    const off = m[1] * m[1] + m[2] * m[2] + m[5] * m[5], size = m[0] * m[0] + m[4] * m[4] + m[8] * m[8];
    if (off <= 1e-22 * size) break;
    for (let p = 0; p < 2; p++) for (let q = p + 1; q < 3; q++) {
      const v = m[p * 3 + q]; if (v === 0) continue;
      const h = (m[q * 4] - m[p * 4]) / (2 * v), t = (h >= 0 ? 1 : -1) / (Math.abs(h) + Math.sqrt(h * h + 1)), c = 1 / Math.sqrt(t * t + 1), s = t * c;
      for (let k = 0; k < 3; k++) { const a = m[k * 3 + p], b = m[k * 3 + q]; m[k * 3 + p] = c * a - s * b; m[k * 3 + q] = s * a + c * b; }
      for (let k = 0; k < 3; k++) { const a = m[p * 3 + k], b = m[q * 3 + k]; m[p * 3 + k] = c * a - s * b; m[q * 3 + k] = s * a + c * b; }
      for (let k = 0; k < 3; k++) { const a = r[k * 3 + p], b = r[k * 3 + q]; r[k * 3 + p] = c * a - s * b; r[k * 3 + q] = s * a + c * b; }
    }
  }
}
function turned(r, q, at) {
  const t = r[0] + r[4] + r[8]; let w, x, y, z;
  if (t > 0) { const s = Math.sqrt(t + 1) * 2; w = .25 * s; x = (r[7] - r[5]) / s; y = (r[2] - r[6]) / s; z = (r[3] - r[1]) / s; }
  else if (r[0] > r[4] && r[0] > r[8]) { const s = Math.sqrt(Math.max(1e-12, 1 + r[0] - r[4] - r[8])) * 2; w = (r[7] - r[5]) / s; x = .25 * s; y = (r[1] + r[3]) / s; z = (r[2] + r[6]) / s; }
  else if (r[4] > r[8]) { const s = Math.sqrt(Math.max(1e-12, 1 + r[4] - r[0] - r[8])) * 2; w = (r[2] - r[6]) / s; x = (r[1] + r[3]) / s; y = .25 * s; z = (r[5] + r[7]) / s; }
  else { const s = Math.sqrt(Math.max(1e-12, 1 + r[8] - r[0] - r[4])) * 2; w = (r[3] - r[1]) / s; x = (r[2] + r[6]) / s; y = (r[5] + r[7]) / s; z = .25 * s; }
  const l = 1 / Math.sqrt(w * w + x * x + y * y + z * z);
  q[at] = w * l; q[at + 1] = x * l; q[at + 2] = y * l; q[at + 3] = z * l;
}
function join(p, a, b, ma, mb, width) {
  const mass = ma + mb, fa = ma / mass, fb = mb / mass;
  const x = fa * p[a] + fb * p[b], y = fa * p[a + 1] + fb * p[b + 1], z = fa * p[a + 2] + fb * p[b + 2];
  M.fill(0);
  spread(p, a, fa, p[a] - x, p[a + 1] - y, p[a + 2] - z); spread(p, b, fb, p[b] - x, p[b + 1] - y, p[b + 2] - z);
  axes(M, AX);
  const s0 = Math.sqrt(Math.max(M[0], 1e-24)), s1 = Math.sqrt(Math.max(M[4], 1e-24)), s2 = Math.sqrt(Math.max(M[8], 1e-24));
  const area = s0 * s1 * s2 / Math.min(s0, s1, s2), kept = fa * p[a + 10] + fb * p[b + 10];
  let open = mass / area, shrink = 1;
  if (open < kept && kept > 0) {
    // Spreading coverage over a larger area makes solid surfaces hazy. Give part of it back as a smaller splat.
    const alpha = Math.pow(open, 1 - SOLID) * Math.pow(kept, SOLID);
    shrink = Math.sqrt(open / alpha); open = alpha;
  }
  p[a] = x; p[a + 1] = y; p[a + 2] = z; turned(AX, p, a + 3);
  p[a + 7] = Math.log(s0 * shrink); p[a + 8] = Math.log(s1 * shrink); p[a + 9] = Math.log(s2 * shrink);
  p[a + 10] = Math.min(1, open);
  for (let k = 11; k < width; k++) p[a + k] = fa * p[a + k] + fb * p[b + k];
}

// Returns k rows of the given width, neighbours first.
export function reduce(source, count, k, width) {
  if (k >= count) return source;
  const p = source.slice(0, count * width);
  const o = new Points(count);
  const q = {x: new Float32Array(count), y: new Float32Array(count), z: new Float32Array(count), r: new Float32Array(count), g: new Float32Array(count), b: new Float32Array(count), m: new Float32Array(count)};
  const costs = new Float32Array(count), pa = new Int32Array(count), pb = new Int32Array(count), rank = new Int32Array(count), used = new Uint8Array(count);
  const rng = new NetRandom(Math.imul(count, 31) + k | 0);
  let c = count;
  let lx = Infinity, ly = lx, lz = lx, hx = -Infinity, hy = hx, hz = hx;
  for (let i = 0; i < count; i++) {
    readPart(p, i * width, q, i); o.i[i * 4 + 3] = i;
    lx = Math.min(lx, q.x[i]); ly = Math.min(ly, q.y[i]); lz = Math.min(lz, q.z[i]); hx = Math.max(hx, q.x[i]); hy = Math.max(hy, q.y[i]); hz = Math.max(hz, q.z[i]);
  }
  // Distances are measured in target spacings, so color weighs the same at any scan scale.
  const ex = fr(hx - lx), ey = fr(hy - ly), ez = fr(hz - lz);
  const near = fr(k / Math.max(fr(1e-20), fr(fr(fr(fr(ex * ex) + fr(ey * ey)) + fr(ez * ez)) * .5)));
  const I = o.i;
  while (c > k) {
    // A new random direction each round, so cell borders of the ordering move.
    arrange(o, c, q, rng);
    let n = 0;
    for (let i = 0; i < c - 1; i++) {
      let best = Infinity, at = -1; const end = Math.min(c - 1, i + REACH), ia = I[i * 4 + 3];
      for (let j = i + 1; j <= end; j++) { const v = cost(q, ia, I[j * 4 + 3], near); if (v < best) { best = v; at = j; } }
      if (at < 0) { at = i + 1; best = fr(3.4028234663852886e38); }
      costs[n] = best; pa[n] = ia; pb[n] = I[at * 4 + 3]; rank[n] = n; n++;
    }
    const sorted = rank.subarray(0, n).sort((x, y) => costs[x] - costs[y] || x - y);
    const limit = Math.min(c - k, Math.max(1, (c / 4) | 0)); let done = 0;
    used.fill(0);
    for (let i = 0; i < n && done < limit; i++) {
      const t = sorted[i], a = pa[t], b = pb[t]; if (used[a] || used[b]) continue;
      used[a] = used[b] = 1; done++;
      join(p, a * width, b * width, q.m[a], q.m[b], width);
      readPart(p, a * width, q, a); q.m[b] = -1;
    }
    let m = 0;
    for (let i = 0; i < c; i++) if (q.m[I[i * 4 + 3]] >= 0) { if (m !== i) for (let s = 0; s < 4; s++) I[m * 4 + s] = I[i * 4 + s]; m++; }
    c = m;
  }
  for (let i = 0; i < c; i++) { const id = I[i * 4 + 3]; o.f[i * 4] = q.x[id]; o.f[i * 4 + 1] = q.y[id]; o.f[i * 4 + 2] = q.z[id]; }
  order(o, 0, c);
  const out = new Float32Array(k * width);
  for (let i = 0; i < k; i++) out.set(p.subarray(I[i * 4 + 3] * width, I[i * 4 + 3] * width + width), i * width);
  return out;
}

// ---- One cell of a spatial archive ---------------------------------------------------------------

// Bounds with room for the splats at the rim, then the median position and the 10 to 90 percent span.
export function box(rows, count, width) {
  const v = new Float32Array(count), lo = [], hi = [], mid = []; let span = 0;
  for (let d = 0; d < 3; d++) {
    for (let i = 0; i < count; i++) v[i] = rows[i * width + d];
    v.sort(); lo[d] = v[0]; hi[d] = v[count - 1]; mid[d] = percentile(v, 50);
    const w = percentile(v, 90) - percentile(v, 10); span += w * w;
  }
  span = Math.sqrt(span);
  for (let i = 0; i < count; i++) { const r = i * width; v[i] = Math.max(rows[r + 7], rows[r + 8], rows[r + 9]); }
  v.sort(); const pad = Math.min(.12 * span, 2.5 * Math.exp(percentile(v, 90)));
  const t = [];
  // Rounded outwards so a box never loses its rim.
  for (let d = 0; d < 3; d++) t.push(num(Math.floor((lo[d] - pad) * 1e6) / 1e6));
  for (let d = 0; d < 3; d++) t.push(num(Math.ceil((hi[d] + pad) * 1e6) / 1e6));
  for (let d = 0; d < 3; d++) t.push(num(mid[d]));
  t.push(num(span));
  return t.join(',');
}

// Levels 2, 1 and 0 of a cell are each reduced from the next finer one. Level 0 stays raw for the shared base page:
// as records, or as rows when the pages are compact.
// With "solid" the result also holds level 2 as plain rows of that many columns, for the collider.
// With "keep" it also holds the records of level 1 before compression, for the preview.
export async function encodeCell({rows, count, parts, rest, width, solid = 0, keep = false, compact = false}) {
  const s = stride(rest), page = async (r, k) => compact ? squeeze(quantise(r, k, rest, width, 0, shared).data) : deflate(records(r, k, rest, width), k, s);
  const result = {box: box(rows, count, width), pages: [null, null]};
  let less = rows, from = count;
  for (let l = 2; l >= 0; l--) {
    const k = parts[l]; less = k === from ? less : reduce(less, from, k, width); from = k;
    if (l === 2 && solid) { result.solid = new Float32Array(k * solid); for (let i = 0; i < k; i++) result.solid.set(less.subarray(i * width, i * width + solid), i * solid); }
    if (l === 1 && keep) result.shown = records(less, k, rest, width);
    if (l === 0) result.coarse = compact ? new Uint8Array(less.slice(0, k * width).buffer) : records(less, k, rest, width);
    else result.pages[l - 1] = await page(less, k);
  }
  result.fine = await page(rows, count);
  return result;
}

// The palette of the conversion in hand. It is sent to every worker once, before the cells.
let shared = null;

// Worker entry: one message in, one result out. Setting the palette has no result.
export async function runTask(msg) {
  if (msg.op === 'palette') { shared = msg.palette; return null; }
  if (msg.op === 'cell') return encodeCell(msg);
  if (msg.op === 'reduce') return {rows: reduce(msg.rows, msg.count, msg.k, msg.width)};
  throw new Error('Unknown task ' + msg.op);
}
