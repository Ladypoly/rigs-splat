// Writes RGS6 static and spatial archives from a Gaussian PLY or SPLAT, like RigsPacker.cs in the Unity converter.
// Scans from 750,000 splats become spatial and keep every splat in the finest level. Smaller ones get the two
// fixed tiers the player expects.
//
// convert({source, scale, sink, temp, pool, report, signal})
//   pool also has tell(task), which gives a task without a result to every worker
//   source  SplatSource from openSource()
//   sink    {write(Uint8Array), close()} for the archive
//   temp    {write(Uint8Array), chunks() async iterator, dispose()} for finest pages until the directory is known
//   pool    {run(task, transfer) => Promise, tell(task) => Promise, size}
//   report  (stage, fraction) => void
//   collider  {triangles, area} adds one collision mesh to the header, area 0 picks the part of the scan to cover
//   compact   false writes the larger pages that players before 0.1.15 read
//   palette   false keeps the harmonics of every splat (players from 0.1.15). The default stores them once in a
//             shared palette, which needs player 0.1.16 and makes scans with harmonics less than half the size
//   preview   true also returns the records of the 200,000 splat level (or of all splats, if fewer) for preview.mjs
import {FIXED, InputError} from './source.mjs';
import {Points, percentile, split, order, records, deflate, crc32, real, stride, quantise, squeeze, COMPACT, SHARED} from './core.mjs';
import {train, field, entriesFor, SAMPLES} from './palette.mjs';
import {buildCollider, encodeCollider, COLUMNS} from './collider.mjs';

export const SPATIAL_MINIMUM = 750000;
const BASE = 50000, SECOND = 200000, CHUNK = 65536;
const fr = Math.fround;

export async function convert({source: src, scale = 1, sink, temp, pool, report = () => {}, signal, memory = 512 << 20, collider = null, preview = false, compact = true, palette = true}) {
  if (!(scale > 0) || !Number.isFinite(scale)) throw new InputError('Scale must be above zero.');
  scale = fr(scale);
  const stop = () => { if (signal?.aborted) throw new DOMException('Cancelled', 'AbortError'); };
  const readRest = Math.min(src.Rest, 45), row = new Float32Array(FIXED + 72);

  // Positions of every usable splat, in file order.
  let P = new Points(src.count), n = 0;
  // Harmonics of evenly spread splats, to build the palette from.
  const every = Math.max(1, Math.ceil(src.count / SAMPLES)), wanted = compact && palette && readRest > 0;
  const sample = wanted ? new Float32Array(Math.ceil(src.count / every) * readRest) : null; let sampled = 0;
  for (let from = 0; from < src.count; from += CHUNK) {
    stop();
    const c = await src.chunk(from, Math.min(CHUNK, src.count - from));
    for (let i = from; i < from + c.count; i++) {
      if (!src.decode(c, i, row, readRest)) continue;
      if (sample && i % every === 0) { for (let k = 0; k < readRest; k++) sample[sampled * readRest + k] = row[FIXED + k]; sampled++; }
      const a = n++ * 4;
      P.f[a] = fr(row[0] * scale); P.f[a + 1] = fr(row[1] * scale); P.f[a + 2] = fr(row[2] * scale); P.i[a + 3] = i;
    }
    report('Reading splats', (from + c.count) / src.count);
  }
  if (n === 0) throw new InputError('No usable splats in this file.');
  if (n < src.count) P = Points.wrap(P.buffer.slice(0, n * 16));

  const spatial = n >= SPATIAL_MINIMUM;
  // The spatial player reads second or third degree harmonics only. Lower degrees are padded with zeros.
  let rest = Math.min(src.Rest, 45); if (spatial && rest < 24) rest = 24;
  const width = FIXED + rest, shift = fr(Math.log(scale));
  let pal = null, entry = '';
  if (compact && palette && rest > 0) {
    // A spatial archive stores every splat and about a third more in its coarser levels.
    const stored = spatial ? n : Math.min(n, SECOND);
    let from = sample ?? new Float32Array(rest), rows = sample ? sampled : 1;
    if (readRest < rest) { const wide = new Float32Array(rows * rest); for (let i = 0; i < rows; i++) for (let k = 0; k < readRest; k++) wide[i * rest + k] = from[i * readRest + k]; from = wide; }
    report('Building palette', 0);
    pal = train(from, rows, rest, entriesFor(stored), f => { stop(); report('Building palette', f); });
    entry = await field(pal, squeeze);
    await pool.tell({op: 'palette', palette: pal});
  }
  const codec = !compact ? 'zlib-planes' : pal ? SHARED : COMPACT;
  const job = {src, P, n, rest, width, shift, scale, sink, temp, pool, report, stop, memory, collider, preview, compact, pal, entry, codec};
  const result = {profile: spatial ? 'spatial-gs-1' : 'static-gs-1', splats: n, skipped: src.count - n, harmonics: rest, compact, palette: pal ? pal.count : 0};
  Object.assign(result, spatial ? await spatialArchive(job) : await staticArchive(job));
  return result;
}

// Rows for the points at positions [lo, hi), read in one pass over the source file.
async function gather({src, P, n, rest, width, shift, scale, stop}, slot, lo, hi) {
  const rows = new Float32Array((hi - lo) * width), o = new Float32Array(FIXED + 72);
  let found = 0;
  for (let from = 0; from < src.count && found < hi - lo; from += CHUNK) {
    stop();
    const count = Math.min(CHUNK, src.count - from);
    let any = false;
    for (let i = from; i < from + count; i++) { const s = slot[i]; if (s >= lo && s < hi) { any = true; break; } }
    if (!any) continue;
    const c = await src.chunk(from, count);
    for (let i = from; i < from + count; i++) {
      const s = slot[i]; if (s < lo || s >= hi) continue;
      if (!src.decode(c, i, o, rest)) throw new InputError('The source changed during conversion.');
      const r = (s - lo) * width;
      for (let k = 0; k < width; k++) rows[r + k] = o[k];
      for (let k = 0; k < 3; k++) rows[r + k] = fr(rows[r + k] * scale);
      for (let k = 7; k < 10; k++) rows[r + k] = fr(rows[r + k] + shift);
      found++;
    }
  }
  if (found !== hi - lo) throw new InputError('The source changed during conversion.');
  return rows;
}

function slots(src, P, n) {
  const slot = new Int32Array(src.count).fill(-1);
  for (let p = 0; p < n; p++) slot[P.i[p * 4 + 3]] = p;
  return slot;
}

function extent(P, n) {
  const step = Math.max(1, Math.floor(n / 1000000)), count = Math.floor((n + step - 1) / step);
  const v = new Float32Array(count), c = [0, 0, 0];
  for (let d = 0; d < 3; d++) {
    for (let i = 0; i < count; i++) v[i] = P.f[i * step * 4 + d];
    v.sort(); c[d] = fr(fr(percentile(v, 1) + percentile(v, 99)) * .5);
  }
  for (let i = 0; i < count; i++) {
    const a = i * step * 4, x = fr(P.f[a] - c[0]), y = fr(P.f[a + 1] - c[1]), z = fr(P.f[a + 2] - c[2]);
    v[i] = fr(Math.sqrt(fr(fr(fr(x * x) + fr(y * y)) + fr(z * z))));
  }
  v.sort();
  return [c, Math.max(percentile(v, 99), fr(1e-5))];
}

const start = (profile, n, rest, center, radius) =>
  `{"profile":"${profile}","sourceCount":${n},"rest":${rest},"frames":1,"fps":1,"center":[${center.map(real).join(',')}],"radius":${real(radius)},`;

async function save(sink, json, blocks, temp, report, stop) {
  const meta = new TextEncoder().encode(json);
  if (meta.length > 8388608) throw new InputError('The page directory is too large.');
  const head = new Uint8Array(12), v = new DataView(head.buffer);
  head.set([82, 71, 83, 54]); v.setUint32(4, meta.length, true); v.setUint32(8, crc32(meta), true);
  await sink.write(head); await sink.write(meta);
  for (const b of blocks) await sink.write(b);
  if (temp) {
    let done = 0;
    for await (const part of temp.chunks()) { stop(); await sink.write(part); done += part.length; report('Writing file', done / temp.size); }
  }
  await sink.close();
}

// Neighbouring runs of about 4,000 splats are reduced side by side.
async function tier({pool, width, report, stop}, rows, count, k) {
  if (k === count) return rows;
  const runs = Math.floor((count + 3999) / 4000), out = new Float32Array(k * width);
  let done = 0;
  await Promise.all(Array.from({length: runs}, async (_, j) => {
    const a = Math.floor(j * count / runs), b = Math.floor((j + 1) * count / runs), c = Math.floor(j * k / runs), d = Math.floor((j + 1) * k / runs);
    const part = rows.slice(a * width, b * width);
    stop();
    const r = await pool.run({op: 'reduce', rows: part, count: b - a, k: d - c, width}, [part.buffer]);
    out.set(r.rows.subarray(0, (d - c) * width), c * width);
    report('Reducing detail', ++done / runs);
  }));
  return out;
}

// The header field and what the page shows about it. Players that don't know the field skip it.
async function collision({collider, report, stop}, rows, count, width) {
  if (!collider) return ['', null];
  const mesh = await buildCollider({...collider, rows, count, width, report, stop});
  if (!mesh) return ['', {triangles: 0}];
  const c = encodeCollider(mesh);
  return [`"collider":{"low":[${c.low.map(real)}],"step":[${c.step.map(real)}],"vertices":"${c.vertices}","triangles":"${c.triangles}"},`,
    {triangles: mesh.index.length / 3, size: mesh.size}];
}

async function staticArchive(job) {
  const {src, P, n, rest, width, sink, report, stop} = job;
  report('Sorting in space', 0); order(P, 0, n);
  const [center, radius] = extent(P, n);
  report('Packing', .2);
  const counts = [Math.min(n, SECOND)]; if (n > BASE) counts.push(BASE);
  const all = await gather(job, slots(src, P, n), 0, n);
  const tiers = [await tier(job, all, n, counts[0])];
  if (n > BASE) tiers.push(await tier(job, tiers[0], counts[0], BASE));
  const s = stride(rest), blocks = [];
  let shown = null;
  for (let t = 0; t < counts.length; t++) {
    const k = counts[t], rows = tiers[t], groups = Math.ceil(k / 64);
    // Compact pages store positions as numbers. The boxes must hold the positions the player reads back.
    const tight = job.compact ? quantise(rows, k, rest, width, 32 * groups, job.pal) : null, rec = tight && !(t === 0 && job.preview) ? null : records(rows, k, rest, width);
    const lead = new Uint8Array(32 * groups), box = new Float32Array(lead.buffer), r = rec && new DataView(rec.buffer);
    for (let g = 0; g < k; g += 64) {
      const b = g / 64 * 8;
      for (let d = 0; d < 3; d++) { box[b + d] = 3.4028234663852886e38; box[b + 4 + d] = -3.4028234663852886e38; }
      for (let i = g; i < Math.min(k, g + 64); i++) {
        const w = i * width;
        // Padding covers every orientation, with a margin for half precision.
        const pad = fr(fr(4.02) * fr(Math.exp(Math.max(rows[w + 7], rows[w + 8], rows[w + 9]))));
        for (let d = 0; d < 3; d++) {
          const x = tight ? tight.where[i * 3 + d] : r.getFloat32(i * s + 4 * d, true);
          box[b + d] = Math.min(box[b + d], fr(x - pad)); box[b + 4 + d] = Math.max(box[b + 4 + d], fr(x + pad));
        }
      }
    }
    if (t === 0 && job.preview) shown = {rec, count: k, stride: s, center, radius};
    if (tight) { tight.data.set(lead); blocks.push(await squeeze(tight.data)); } else blocks.push(await deflate(rec, k, s, lead));
  }
  const [field, made] = await collision(job, all, n, width);
  stop();
  await save(sink, start('static-gs-1', n, rest, center, radius) + field + job.entry + `"counts":[${counts}],"sizes":[${blocks.map(b => b.length)}],"space":"PLY","codec":"${job.codec}"}`, blocks, null, report, stop);
  return {levels: counts.length === 2 ? [BASE, counts[0]] : counts, cells: 0, collider: made, preview: shown};
}

async function spatialArchive(job) {
  const {src, P, n, rest, width, sink, temp, pool, report, stop, memory} = job;
  let depth = 8; while (depth < 14 && (n >> depth) > 3000) depth++;
  const cells = 1 << depth;
  if (Math.floor(n / cells) > 8000) throw new InputError('This scan has too many splats for one archive.');
  report('Splitting into cells', 0);
  const [center, radius] = extent(P, n);
  split(P, 0, n, depth);
  const cuts = new Int32Array(cells + 1);
  const cut = (lo, hi, first, count) => {
    if (count === 1) { cuts[first] = lo; return; }
    const mid = lo + ((hi - lo) >> 1); cut(lo, mid, first, count / 2); cut(mid, hi, first + count / 2, count / 2);
  };
  cut(0, n, 0, cells); cuts[cells] = n;
  for (let i = 0; i < cells; i++) order(P, cuts[i], cuts[i + 1] - cuts[i]);
  const slot = slots(src, P, n);
  // 50,000 and 200,000 are fixed by the player. The third level sits halfway between those and the scan.
  const middle = Math.floor(Math.sqrt(SECOND * n)), totals = [BASE, SECOND, middle, n];
  const part = (l, i) => l === 3 ? cuts[i + 1] - cuts[i] : Math.floor((i + 1) * totals[l] / cells) - Math.floor(i * totals[l] / cells);
  const boxes = new Array(cells), coarse = new Array(cells), kept = [new Array(cells), new Array(cells)], fineSizes = new Array(cells);
  // Read the source once per batch of cells that fits in memory.
  const perRow = width * 4 * 2;
  const solid = job.collider ? new Float32Array(middle * COLUMNS) : null; let solids = 0;
  const s = stride(rest), shown = job.preview ? new Uint8Array(SECOND * s) : null; let shownAt = 0;
  let first = 0, cellsDone = 0;
  while (first < cells) {
    let end = first + 1;
    while (end < cells && (cuts[end + 1] - cuts[first]) * perRow <= memory) end++;
    report('Reading cells', first / cells);
    const rows = await gather(job, slot, cuts[first], cuts[end]);
    const results = [];
    for (let i = first; i < end; i++) {
      const a = (cuts[i] - cuts[first]) * width, count = cuts[i + 1] - cuts[i];
      const cellRows = rows.slice(a, a + count * width);
      results.push(pool.run({op: 'cell', rows: cellRows, count, rest, width, solid: solid ? COLUMNS : 0, keep: !!shown, compact: job.compact, parts: [part(0, i), part(1, i), part(2, i)]}, [cellRows.buffer])
        .then(r => { report('Packing cells', ++cellsDone / cells); return r; }));
    }
    for (let i = first; i < end; i++) {
      const r = await results[i - first];
      stop();
      if (solid) { solid.set(r.solid, solids); solids += r.solid.length; }
      if (shown) { shown.set(r.shown, shownAt); shownAt += r.shown.length; }
      boxes[i] = r.box; coarse[i] = r.coarse; kept[0][i] = r.pages[0]; kept[1][i] = r.pages[1];
      fineSizes[i] = r.fine.length; await temp.write(r.fine);
    }
    first = end;
  }
  const [field, made] = await collision(job, solid, middle, COLUMNS);
  const all = new Uint8Array(BASE * (job.compact ? width * 4 : s));
  let at = 0; for (const c of coarse) { all.set(c, at); at += c.length; }
  if (at !== all.length) throw new InputError('Coarse level count');
  const head = job.compact ? await squeeze(quantise(new Float32Array(all.buffer), BASE, rest, width, 0, job.pal).data) : await deflate(all, BASE, s);
  const counts = []; for (let l = 0; l < 4; l++) for (let i = 0; i < cells; i++) counts.push(part(l, i));
  const sizes = [head.length, ...kept[0].map(b => b.length), ...kept[1].map(b => b.length), ...fineSizes];
  const json = start('spatial-gs-1', n, rest, center, radius) + field + job.entry + `"sizes":[${sizes}],"counts":[${counts}],"cells":${cells},"boxes":[${boxes.join(',')}],"space":"PLY","codec":"${job.codec}"}`;
  await save(sink, json, [head, ...kept[0], ...kept[1]], temp, report, stop);
  return {levels: totals, cells, collider: made, preview: shown && {rec: shown, count: SECOND, stride: s, center, radius}};
}
