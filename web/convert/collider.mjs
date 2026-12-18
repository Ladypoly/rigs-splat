// One simple triangle mesh that follows the visible surface of a scan, for a single mesh collider.
//
//   1. Spread the optical depth of every splat over a grid.
//   2. Find the open space a person could stand in. Everything else counts as solid, so closed
//      spaces inside walls and the space under the ground leave no hidden faces.
//   3. Smooth, extract the surface and reduce it to the wanted number of triangles.
//
// Sizes follow the grid, not metres, because scans have no fixed scale. Positions are in the space of the
// archive, where y points down. Triangles are counter-clockwise seen from outside.
import {MeshoptSimplifier} from './vendor/meshopt_simplifier.mjs';

export const COLUMNS = 11; // x y z, rotation w x y z, three log scales, opacity
const CELLS = 12e6, SOLID = .3, BODY = 2, LOOSE = .01, SMOOTH = .8, SEEN = 1;

// rows: COLUMNS floats per splat. Returns null when the scan has no surface to stand on or touch.
export async function buildCollider({rows, count, width = COLUMNS, triangles = 5000, area = 0, report = () => {}, stop = () => {}}) {
  const tick = async f => { report('Making collider', f); await new Promise(r => setTimeout(r)); stop(); };
  await tick(0);
  const grid = frame(rows, count, width, area);
  if (!grid) return null;
  const {n, size} = grid, g = new Float32Array(size);
  for (let from = 0; from < count; from += 100000) {
    spread(rows, width, from, Math.min(count, from + 100000), grid, g);
    await tick(.5 * Math.min(1, (from + 100000) / count));
  }
  const depth = g.slice(); // the splats alone, to find where they are seen
  blur(g, n, .6);
  const solid = new Uint8Array(size);
  for (let i = 0; i < size; i++) { const o = 1 - Math.exp(-g[i]); g[i] = o; solid[i] = o > SOLID ? 1 : 0; }
  await tick(.6);
  dropLoose(g, solid, n);
  openSpace(g, solid, n);
  await tick(.8);
  blur(g, n, SMOOTH);
  await tick(.9);
  const raw = surface(g, n, SOLID);
  if (!raw.index.length) return null;
  settle(raw, depth, n);
  const {lo, cell} = grid;
  for (let i = 0; i < raw.position.length; i++) raw.position[i] = lo[i % 3] + (raw.position[i] + .5) * cell;
  const mesh = await simplify(raw, triangles);
  if (!mesh.index.length) return null;
  await tick(1);
  return {...mesh, cell, size: n.map(v => v * cell)};
}

// The box to cover. Stray splats reach kilometres away, so the box follows where most splats are.
function frame(rows, count, width, area) {
  const step = Math.max(1, Math.floor(count / 200000)), m = Math.floor((count + step - 1) / step), v = new Float32Array(m);
  const lo = [], hi = [], sorted = [0, 1, 2].map(d => { for (let i = 0; i < m; i++) v[i] = rows[i * step * width + d]; return v.slice().sort(); });
  const at = (d, q) => sorted[d][Math.min(m - 1, Math.floor(q * m))], range = (d, q) => at(d, 1 - q) - at(d, q);
  // A single object or a closed room is covered whole. An open scene thins out over a long way, so cover
  // a square around its middle, 1.6 times as wide as the circle that holds half of the splats.
  const whole = [0, 2].every(d => range(d, .005) < 2.2 * range(d, .1)), mid = [0, 1, 2].map(d => at(d, .5));
  for (let i = 0; i < m; i++) { const r = i * step * width; v[i] = Math.hypot(rows[r] - mid[0], rows[r + 2] - mid[2]); }
  v.sort();
  const half = area > 0 ? area / 2 : 1.6 * v[m >> 1];
  for (let d = 0; d < 3; d++) { const q = whole ? .002 : .05; lo[d] = at(d, q); hi[d] = at(d, 1 - q); }
  if (area > 0 || !whole) for (const d of [0, 2]) { lo[d] = mid[d] - half; hi[d] = mid[d] + half; }
  const pad = .05 * Math.max(hi[0] - lo[0], hi[2] - lo[2]);
  for (let d = 0; d < 3; d++) if (whole && !(area > 0) || d === 1) { lo[d] -= pad; hi[d] += pad; }
  const span = hi.map((b, d) => Math.max(b - lo[d], 1e-6)), longest = Math.max(...span);
  for (let d = 0; d < 3; d++) span[d] = Math.max(span[d], longest * .02);
  let cell = Math.cbrt(span[0] * span[1] * span[2] / CELLS);
  if (!(cell > 0) || !Number.isFinite(cell)) return null;
  const n = span.map(s => Math.max(8, Math.ceil(s / cell)));
  return {lo, cell, n, size: n[0] * n[1] * n[2]};
}

// Each splat becomes a flat disc of samples half a cell apart.
function spread(a, width, from, to, {lo, cell, n}, g) {
  const [nx, ny, nz] = n, sy = nx, sz = nx * ny, inv = 1 / cell, large = 15 * cell;
  const R = new Float64Array(9), axis = [0, 1, 2], s = [0, 0, 0], wu = new Float64Array(64), wv = new Float64Array(64);
  const weights = (w, k) => { let t = 0; for (let p = 0; p < k; p++) { const r = k > 1 ? ((p + .5) / k - .5) * 4 : 0; t += w[p] = Math.exp(-.5 * r * r); } for (let p = 0; p < k; p++) w[p] /= t; };
  for (let i = from; i < to; i++) {
    const r = i * width, alpha = a[r + 10];
    if (alpha < .02) continue;
    const X0 = (a[r] - lo[0]) * inv - .5, Y0 = (a[r + 1] - lo[1]) * inv - .5, Z0 = (a[r + 2] - lo[2]) * inv - .5;
    if (!(X0 > -30 && Y0 > -30 && Z0 > -30 && X0 < nx + 30 && Y0 < ny + 30 && Z0 < nz + 30)) continue;
    for (let k = 0; k < 3; k++) s[k] = Math.exp(a[r + 7 + k]);
    axis.sort((p, q) => s[q] - s[p]);
    const u = axis[0], v = axis[1], su = s[u], sv = s[v];
    if (su > large) continue; // haze and sky
    const w = a[r + 3], x = a[r + 4], y = a[r + 5], z = a[r + 6];
    R[0] = 1 - 2 * (y * y + z * z); R[3] = 2 * (x * y + w * z); R[6] = 2 * (x * z - w * y);
    R[1] = 2 * (x * y - w * z); R[4] = 1 - 2 * (x * x + z * z); R[7] = 2 * (y * z + w * x);
    R[2] = 2 * (x * z + w * y); R[5] = 2 * (y * z - w * x); R[8] = 1 - 2 * (x * x + y * y);
    const nu = Math.min(Math.floor(8 * su * inv) + 1, 60), nv = Math.min(Math.floor(8 * sv * inv) + 1, 60);
    const total = -Math.log(1 - Math.min(alpha, .99)) * 6.2832 * su * sv * inv * inv;
    weights(wu, nu); weights(wv, nv);
    const us = su * inv, vs = sv * inv;
    for (let p = 0; p < nu; p++) {
      const e = nu > 1 ? ((p + .5) / nu - .5) * 4 * us : 0, X1 = X0 + e * R[u], Y1 = Y0 + e * R[3 + u], Z1 = Z0 + e * R[6 + u];
      for (let q = 0; q < nv; q++) {
        const f = nv > 1 ? ((q + .5) / nv - .5) * 4 * vs : 0, X = X1 + f * R[v], Y = Y1 + f * R[3 + v], Z = Z1 + f * R[6 + v];
        if (!(X >= 0 && Y >= 0 && Z >= 0 && X < nx - 1 && Y < ny - 1 && Z < nz - 1)) continue;
        const ix = X | 0, iy = Y | 0, iz = Z | 0, fx = X - ix, fy = Y - iy, fz = Z - iz, at = ix + iy * sy + iz * sz, m = total * wu[p] * wv[q];
        const m0 = m * (1 - fz), m1 = m * fz, a0 = (1 - fx) * (1 - fy), a1 = fx * (1 - fy), a2 = (1 - fx) * fy, a3 = fx * fy;
        g[at] += m0 * a0; g[at + 1] += m0 * a1; g[at + sy] += m0 * a2; g[at + sy + 1] += m0 * a3;
        g[at + sz] += m1 * a0; g[at + sz + 1] += m1 * a1; g[at + sz + sy] += m1 * a2; g[at + sz + sy + 1] += m1 * a3;
      }
    }
  }
}

// Calls line(start, step, length) for every row of cells along each axis in turn.
function lines([nx, ny, nz], line) {
  for (let z = 0; z < nz; z++) for (let y = 0; y < ny; y++) line((z * ny + y) * nx, 1, nx);
  for (let z = 0; z < nz; z++) for (let x = 0; x < nx; x++) line(z * ny * nx + x, nx, ny);
  for (let y = 0; y < ny; y++) for (let x = 0; x < nx; x++) line(y * nx + x, nx * ny, nz);
}

function blur(g, n, sigma) {
  const r = Math.ceil(3 * sigma), w = []; let t = 0;
  for (let k = -r; k <= r; k++) t += w[k + r] = Math.exp(-.5 * k * k / (sigma * sigma));
  const line = new Float32Array(Math.max(...n));
  lines(n, (at, step, len) => {
    for (let i = 0; i < len; i++) line[i] = g[at + i * step];
    for (let i = 0; i < len; i++) {
      let s = 0;
      for (let k = -r; k <= r; k++) s += w[k + r] * line[Math.max(0, Math.min(len - 1, i + k))];
      g[at + i * step] = s / t;
    }
  });
}

// Marks every cell within "reach" cells of a marked one.
function grow(mask, n, reach) {
  const r = Math.ceil(reach), far = 255, d = new Uint8Array(mask.length), line = new Uint8Array(Math.max(...n));
  for (let i = 0; i < d.length; i++) d[i] = mask[i] ? 0 : far;
  lines(n, (at, step, len) => {
    let any = false;
    for (let i = 0; i < len; i++) if ((line[i] = d[at + i * step]) < far) any = true;
    if (!any) return;
    for (let i = 0; i < len; i++) {
      let b = line[i];
      for (let k = 1; k <= r && k * k < b; k++) {
        if (i >= k) b = Math.min(b, line[i - k] + k * k);
        if (i + k < len) b = Math.min(b, line[i + k] + k * k);
      }
      d[at + i * step] = b;
    }
  });
  const limit = reach * reach + 1e-6;
  for (let i = 0; i < d.length; i++) d[i] = d[i] <= limit ? 1 : 0;
  return d;
}

// Connected regions of the marked cells, sharing a face. Returns labels from 1 and the size of each.
function regions(mask, [nx, ny, nz]) {
  const label = new Int32Array(mask.length), sizes = [0], sz = nx * ny;
  let stack = new Int32Array(1 << 16), top = 0;
  const push = i => { if (mask[i] && !label[i]) { label[i] = sizes.length; if (top === stack.length) { const s = new Int32Array(top * 2); s.set(stack); stack = s; } stack[top++] = i; } };
  for (let i = 0; i < mask.length; i++) {
    if (!mask[i] || label[i]) continue;
    let count = 0; push(i);
    while (top) {
      const c = stack[--top], x = c % nx, y = ((c / nx) | 0) % ny, z = (c / sz) | 0; count++;
      if (x > 0) push(c - 1); if (x < nx - 1) push(c + 1);
      if (y > 0) push(c - nx); if (y < ny - 1) push(c + nx);
      if (z > 0) push(c - sz); if (z < nz - 1) push(c + sz);
    }
    sizes.push(count);
  }
  return {label, sizes};
}

// Fills every place that a ball of BODY cells cannot reach from one of the large open spaces.
function openSpace(g, solid, n) {
  const [nx, ny, nz] = n, sz = nx * ny;
  // Below the lowest surface of a column there is ground, unless that surface hangs well above the ground
  // around it, such as a roof edge over a spot the scan missed.
  const low = new Int32Array(nx * nz).fill(-1);
  for (let z = 0; z < nz; z++) for (let x = 0; x < nx; x++)
    for (let y = ny - 1; y >= 0; y--) if (solid[x + y * nx + z * sz]) { low[x + z * nx] = y; break; }
  const around = low.slice(), R = 15, line = new Int32Array(Math.max(nx, nz));
  for (const [step, len, other, rows] of [[1, nx, nx, nz], [nx, nz, 1, nx]]) for (let j = 0; j < rows; j++) {
    for (let i = 0; i < len; i++) line[i] = around[j * other + i * step];
    for (let i = 0; i < len; i++) { let b = -1; for (let k = Math.max(0, i - R); k <= Math.min(len - 1, i + R); k++) if (line[k] > b) b = line[k]; around[j * other + i * step] = b; }
  }
  // An object on its own has no ground, and filling below it would hang curtains from it.
  const heights = low.filter(v => v >= 0).sort(), middle = heights[heights.length >> 1], band = .12 * Math.max(nx, ny, nz);
  const ground = heights.length > .4 * low.length && heights.filter(v => Math.abs(v - middle) <= band).length > .7 * heights.length;
  if (ground) {
    // Spots without scanned ground continue the ground around them, so nobody falls through a gap.
    const height = low.slice(); let edge = [];
    for (let c = 0; c < height.length; c++) if (height[c] >= 0 && around[c] - height[c] > 10) height[c] = -1;
    for (let c = 0; c < height.length; c++) if (height[c] >= 0) edge.push(c);
    const beside = c => { const x = c % nx, l = []; if (x > 0) l.push(c - 1); if (x < nx - 1) l.push(c + 1); if (c >= nx) l.push(c - nx); if (c < height.length - nx) l.push(c + nx); return l; };
    while (edge.length) {
      const ring = [...new Set(edge.flatMap(beside).filter(c => height[c] < 0))];
      const values = ring.map(c => { const l = beside(c).map(j => height[j]).filter(v => v >= 0); return Math.round(l.reduce((a, b) => a + b) / l.length); });
      ring.forEach((c, i) => { height[c] = values[i]; }); edge = ring;
    }
    for (let z = 0; z < nz; z++) for (let x = 0; x < nx; x++) {
      const c = x + z * nx, h = height[c];
      for (let y = h; y < ny; y++) { const i = x + y * nx + z * sz; solid[i] = 1; if (y > h || h !== low[c]) g[i] = 1; }
    }
  }
  const free = grow(solid, n, BODY - .001);
  for (let i = 0; i < free.length; i++) free[i] ^= 1;
  const {label, sizes} = regions(free, n), largest = sizes.reduce((a, b) => Math.max(a, b), 0);
  if (!largest) return;
  for (let i = 0; i < free.length; i++) free[i] = label[i] && sizes[label[i]] >= .5 * largest ? 1 : 0;
  const reach = grow(free, n, BODY + 1.2);
  for (let i = 0; i < g.length; i++) if (!reach[i]) g[i] = 1;
}

// Floating haze and leaves.
function dropLoose(g, solid, n) {
  const {label, sizes} = regions(solid, n), least = LOOSE * sizes.reduce((a, b) => Math.max(a, b), 0);
  for (let i = 0; i < g.length; i++) if (label[i] && sizes[label[i]] < least) g[i] = solid[i] = 0;
}

// Surface nets: one vertex in every cell the surface crosses. The mesh stays open where it leaves the box.
export function surface(g, [nx, ny, nz], iso) {
  const sz = nx * ny, id = new Int32Array(g.length).fill(-1), P = [], F = [];
  const corner = [0, 1, nx, nx + 1, sz, sz + 1, sz + nx, sz + nx + 1], edges = [];
  for (let a = 0; a < 8; a++) for (let d = 0; d < 3; d++) if (!(a >> d & 1)) edges.push([a, a | 1 << d, d]);
  for (let z = 0; z < nz - 1; z++) for (let y = 0; y < ny - 1; y++) for (let x = 0; x < nx - 1; x++) {
    const at = x + y * nx + z * sz; let bits = 0;
    for (let k = 0; k < 8; k++) if (g[at + corner[k]] > iso) bits |= 1 << k;
    if (bits === 0 || bits === 255) continue;
    let m = 0; const s = [0, 0, 0];
    for (const [a, b, d] of edges) {
      if ((bits >> a & 1) === (bits >> b & 1)) continue;
      const u = g[at + corner[a]], v = g[at + corner[b]], t = (iso - u) / (v - u);
      for (let k = 0; k < 3; k++) s[k] += (a >> k & 1) + (k === d ? t : 0);
      m++;
    }
    id[at] = P.length / 3; P.push(x + s[0] / m, y + s[1] / m, z + s[2] / m);
  }
  const step = [1, nx, sz], n = [nx, ny, nz], c = [0, 0, 0];
  for (c[2] = 0; c[2] < nz; c[2]++) for (c[1] = 0; c[1] < ny; c[1]++) for (c[0] = 0; c[0] < nx; c[0]++) {
    const at = c[0] + c[1] * nx + c[2] * sz, inside = g[at] > iso;
    for (let d = 0; d < 3; d++) {
      const e = (d + 1) % 3, f = (d + 2) % 3;
      if (c[d] === n[d] - 1 || !c[e] || !c[f] || c[e] === n[e] - 1 || c[f] === n[f] - 1 || g[at + step[d]] > iso === inside) continue;
      const q = [id[at], id[at - step[e]], id[at - step[e] - step[f]], id[at - step[f]]];
      if (!inside) q.reverse();
      F.push(q[0], q[1], q[2], q[0], q[2], q[3]);
    }
  }
  return {position: new Float32Array(P), index: new Uint32Array(F)};
}

// Spreading and smoothing put the surface in front of the splats. Moves every vertex inwards to the middle of
// the splat layer behind it, using the average distance around it so that the surface stays smooth.
function settle({position: P, index: F}, depth, [nx, ny, nz]) {
  const N = new Float32Array(P.length), count = P.length / 3, sz = nx * ny, REACH = 4, STEP = .25;
  for (let i = 0; i < F.length; i += 3) {
    const a = F[i] * 3, b = F[i + 1] * 3, c = F[i + 2] * 3;
    const ux = P[b] - P[a], uy = P[b + 1] - P[a + 1], uz = P[b + 2] - P[a + 2], vx = P[c] - P[a], vy = P[c + 1] - P[a + 1], vz = P[c + 2] - P[a + 2];
    const x = uy * vz - uz * vy, y = uz * vx - ux * vz, z = ux * vy - uy * vx;
    for (const k of [a, b, c]) { N[k] += x; N[k + 1] += y; N[k + 2] += z; }
  }
  const at = (x, y, z) => {
    if (!(x >= 0 && y >= 0 && z >= 0 && x < nx - 1 && y < ny - 1 && z < nz - 1)) return 0;
    const ix = x | 0, iy = y | 0, iz = z | 0, fx = x - ix, fy = y - iy, fz = z - iz, i = ix + iy * nx + iz * sz;
    const row = j => depth[j] * (1 - fx) + depth[j + 1] * fx;
    return (row(i) * (1 - fy) + row(i + nx) * fy) * (1 - fz) + (row(i + sz) * (1 - fy) + row(i + sz + nx) * fy) * fz;
  };
  let move = new Float32Array(count), known = new Float32Array(count); const taken = new Float32Array(REACH / STEP + 1);
  for (let i = 0; i < count; i++) {
    const r = i * 3, l = Math.hypot(N[r], N[r + 1], N[r + 2]) || 1;
    for (let k = 0; k < 3; k++) N[r + k] /= l;
    let sum = 0;
    for (let s = 0; s < taken.length; s++) taken[s] = sum += at(P[r] - N[r] * s * STEP, P[r + 1] - N[r + 1] * s * STEP, P[r + 2] - N[r + 2] * s * STEP) * STEP;
    if (sum < .2) continue; // filled space without splats
    const half = Math.min(sum / 2, SEEN); let s = 0;
    while (taken[s] < half) s++;
    const before = s ? taken[s - 1] : 0;
    move[i] = (s - 1 + (half - before) / (taken[s] - before)) * STEP; if (move[i] < 0) move[i] = 0; known[i] = 1;
  }
  for (let round = 0; round < 6; round++) {
    const a = new Float32Array(count), b = new Float32Array(count);
    for (let i = 0; i < count; i++) { a[i] = 2 * move[i] * known[i]; b[i] = 2 * known[i]; }
    for (let i = 0; i < F.length; i += 3) for (let k = 0; k < 3; k++) { const p = F[i + k], q = F[i + (k + 1) % 3]; a[p] += move[q] * known[q]; b[p] += known[q]; }
    for (let i = 0; i < count; i++) if (b[i] > 0) { move[i] = a[i] / b[i]; known[i] = Math.min(1, b[i] / 8); }
  }
  for (let i = 0; i < P.length; i++) P[i] -= N[i] * move[(i / 3) | 0];
}

async function simplify({position, index}, triangles) {
  await MeshoptSimplifier.ready;
  let extent = 0;
  for (let d = 0; d < 3; d++) { let a = Infinity, b = -Infinity; for (let i = d; i < position.length; i += 3) { a = Math.min(a, position[i]); b = Math.max(b, position[i]); } extent = Math.max(extent, b - a); }
  const [kept, error] = MeshoptSimplifier.simplify(index, position, 3, Math.min(index.length, triangles * 3), .05 * extent, ['ErrorAbsolute', 'Prune', 'Regularize']);
  const map = new Map(), P = [], F = new Uint32Array(kept.length);
  for (let i = 0; i < kept.length; i++) {
    let v = map.get(kept[i]);
    if (v === undefined) { map.set(kept[i], v = map.size); for (let k = 0; k < 3; k++) P.push(position[kept[i] * 3 + k]); }
    F[i] = v;
  }
  return {position: new Float32Array(P), index: F, error};
}
const base64 = bytes => { let s = ''; for (let i = 0; i < bytes.length; i += 8192) s += String.fromCharCode(...bytes.subarray(i, i + 8192)); return btoa(s); };

// The "collider" field of the archive header. Positions are 16 bits per axis inside the box of the mesh.
export function encodeCollider({position, index}) {
  const count = position.length / 3;
  if (count > 65535) throw new Error('The collider has too many vertices.');
  const low = [0, 0, 0], step = [0, 0, 0], v = new DataView(new ArrayBuffer(count * 6)), t = new DataView(new ArrayBuffer(index.length * 2));
  for (let d = 0; d < 3; d++) {
    let a = Infinity, b = -Infinity;
    for (let i = d; i < position.length; i += 3) { a = Math.min(a, position[i]); b = Math.max(b, position[i]); }
    low[d] = a; step[d] = Math.fround(Math.max(b - a, 1e-9) / 65535);
    for (let i = 0; i < count; i++) v.setUint16(i * 6 + d * 2, Math.max(0, Math.min(65535, Math.round((position[i * 3 + d] - a) / step[d]))), true);
  }
  index.forEach((i, k) => t.setUint16(k * 2, i, true));
  return {low, step, vertices: base64(new Uint8Array(v.buffer)), triangles: base64(new Uint8Array(t.buffer))};
}
