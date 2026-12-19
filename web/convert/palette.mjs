// A shared table of harmonics for one archive. Every splat stores the number of its closest entry instead of
// its own harmonics, which is most of what a scan with harmonics weighs.
//
// The entries hang in a tree, so finding the closest one takes about 64 comparisons instead of 65,536:
// train() splits the samples into 16 groups, hands each group a share of the entries by its spread, and repeats
// inside every group until a share is 32 entries or fewer. nearest() walks down the same way.
// The player needs only the entries. They are stored with one byte per value and a range per coefficient.
const fr = Math.fround;
export const ENTRIES = 65536, SAMPLES = 8 * ENTRIES;
const BRANCH = 16, LEAF = 32, ROUNDS = 5, DEEPEST = 12, POLISH = 1;

// Entries for a scan of this many stored splats: one for every 16, so a small scan keeps its detail.
export const entriesFor = splats => Math.max(1, Math.min(ENTRIES, Math.ceil(splats / 16)));

// Groups the samples listed in ids around k centres. Empty groups keep their centre and a count of zero.
function cluster(S, rest, ids, k, rounds) {
  const n = ids.length, centres = new Float32Array(k * rest), own = new Int32Array(n), counts = new Int32Array(k), sums = new Float64Array(k * rest), spread = new Float64Array(k);
  for (let j = 0; j < k; j++) { const s = ids[Math.floor((j + .5) * n / k)] * rest; for (let d = 0; d < rest; d++) centres[j * rest + d] = S[s + d]; }
  for (let round = 0; ; round++) {
    for (let i = 0; i < n; i++) {
      const s = ids[i] * rest; let best = 0, least = Infinity;
      for (let j = 0, c = 0; j < k; j++, c += rest) {
        let sum = 0;
        for (let d = 0; d < rest && sum < least; d++) { const x = S[s + d] - centres[c + d]; sum += x * x; }
        if (sum < least) { least = sum; best = j; }
      }
      own[i] = best; if (round === rounds) spread[best] += least;
    }
    counts.fill(0);
    for (let i = 0; i < n; i++) counts[own[i]]++;
    if (round === rounds) return {centres, own, counts, spread};
    sums.fill(0);
    for (let i = 0; i < n; i++) { const s = ids[i] * rest, c = own[i] * rest; for (let d = 0; d < rest; d++) sums[c + d] += S[s + d]; }
    for (let j = 0; j < k; j++) if (counts[j]) for (let d = 0; d < rest; d++) centres[j * rest + d] = sums[j * rest + d] / counts[j];
  }
}

// samples holds count rows of rest values. Values that are not finite count as zero.
export function train(samples, count, rest, entries, report = () => {}) {
  const S = samples.subarray(0, count * rest);
  for (let i = 0; i < S.length; i++) if (!(S[i] - S[i] === 0)) S[i] = 0;
  let done = 0;
  const grow = (ids, budget, depth) => {
    budget = Math.min(budget, ids.length);
    const last = budget <= LEAF || depth >= DEEPEST, k = last ? Math.min(budget, depth >= DEEPEST ? 256 : LEAF) : BRANCH;
    const {centres, own, counts, spread} = cluster(S, rest, ids, k, ROUNDS);
    let groups = 0; for (let j = 0; j < k; j++) if (counts[j]) groups++;
    if (last || groups === 1) {
      const values = new Float32Array(groups * rest);
      for (let j = 0, g = 0; j < k; j++) if (counts[j]) values.set(centres.subarray(j * rest, (j + 1) * rest), g++ * rest);
      done += ids.length; report(done / count);
      return {values};
    }
    // Shares by how far the samples of a group lie from its centre: at least one entry each, the rest to the
    // largest remainders. Sharing by the number of samples instead leaves the rare, strong highlights too coarse.
    const share = new Int32Array(k), left = [], weight = new Float64Array(k);
    let whole = 0; for (let j = 0; j < k; j++) { weight[j] = counts[j] ? spread[j] + 1e-30 : 0; whole += weight[j]; }
    let used = 0;
    for (let j = 0; j < k; j++) if (counts[j]) { const exact = budget * weight[j] / whole; share[j] = Math.max(1, Math.min(counts[j], Math.floor(exact))); used += share[j]; left.push([exact - Math.floor(exact), j]); }
    left.sort((a, b) => b[0] - a[0] || a[1] - b[1]);
    for (let turn = 0; used < budget && turn < 4; turn++) for (const [, j] of left) if (used < budget && share[j] < counts[j]) { share[j]++; used++; }
    for (let j = k - 1; used > budget && j >= 0; j--) while (used > budget && share[j] > 1) { share[j]--; used--; }
    const lists = Array.from({length: k}, (_, j) => new Int32Array(counts[j])), fill = new Int32Array(k);
    for (let i = 0; i < ids.length; i++) lists[own[i]][fill[own[i]]++] = ids[i];
    const kids = [];
    for (let j = 0; j < k; j++) if (counts[j]) kids.push({centre: centres.slice(j * rest, (j + 1) * rest), ...grow(lists[j], share[j], depth + 1)});
    return {kids};
  };
  const all = new Int32Array(count); for (let i = 0; i < count; i++) all[i] = i;
  const root = count ? grow(all, entries, 0) : {values: new Float32Array(rest)};

  // Flatten breadth first: the children of a node sit side by side, and so do the entries of a leaf.
  const nodes = [root], first = [], size = [], leaf = [], centre = [], found = [];
  for (let at = 0; at < nodes.length; at++) {
    const node = nodes[at];
    centre.push(node.centre || new Float32Array(rest));
    if (node.kids) { first.push(nodes.length); size.push(node.kids.length); leaf.push(0); nodes.push(...node.kids); }
    else { first.push(found.length); size.push(node.values.length / rest); leaf.push(1); for (let e = 0; e < node.values.length; e += rest) found.push(node.values.subarray(e, e + rest)); }
  }
  const total = found.length, low = new Float32Array(rest), step = new Float32Array(rest), bytes = new Uint8Array(total * rest), values = new Float32Array(total * rest);
  const centres = new Float32Array(nodes.length * rest); centre.forEach((c, i) => centres.set(c, i * rest));
  const p = {rest, count: total, low, step, bytes, values, centres, first: Int32Array.from(first), size: Int32Array.from(size), leaf: Uint8Array.from(leaf)};
  // The entries were fitted inside their own leaf. Splats find entries across leaves, so fit them once more to
  // the samples that pick them. Further rounds change little.
  found.forEach((v, e) => values.set(v, e * rest));
  for (let round = 0; round < POLISH; round++) {
    const sums = new Float64Array(total * rest), counts = new Int32Array(total);
    for (let i = 0; i < count; i++) { const e = nearest(p, S, i * rest) * rest; counts[e / rest]++; for (let d = 0; d < rest; d++) sums[e + d] += S[i * rest + d]; }
    for (let e = 0; e < total; e++) if (counts[e]) for (let d = 0; d < rest; d++) values[e * rest + d] = sums[e * rest + d] / counts[e];
    report(1);
  }
  for (let e = 0; e < total; e++) found[e] = values.slice(e * rest, (e + 1) * rest);
  for (let d = 0; d < rest; d++) {
    let lo = Infinity, hi = -Infinity;
    for (const v of found) { if (v[d] < lo) lo = v[d]; if (v[d] > hi) hi = v[d]; }
    low[d] = lo; step[d] = (hi - lo) / 255; if (!(step[d] > 0)) step[d] = 1;
    for (let e = 0; e < total; e++) {
      const t = Math.max(0, Math.min(255, Math.floor((found[e][d] - low[d]) / step[d] + .5)));
      bytes[d * total + e] = t; values[e * rest + d] = fr(low[d] + fr(t * step[d]));
    }
  }
  return p;
}

const scratch = new Float32Array(72), BEAM = 4;
let front = new Int32Array(BEAM), next = new Int32Array(BEAM), far = new Float64Array(BEAM);
// The number of the entry closest to the rest values at rows[at]. The walk down the tree keeps the BEAM closest
// groups of every level, because the closest entry is often in a neighbouring group.
export function nearest(p, rows, at) {
  const rest = p.rest, v = scratch;
  for (let d = 0; d < rest; d++) { const x = rows[at + d]; v[d] = x - x === 0 ? x : 0; }
  let open = 1, best = 0, least = Infinity; front[0] = 0;
  while (open) {
    let kept = 0;
    for (let f = 0; f < open; f++) {
      const node = front[f], from = p.first[node], to = from + p.size[node];
      if (p.leaf[node]) {
        for (let j = from, c = from * rest; j < to; j++, c += rest) {
          let sum = 0;
          for (let d = 0; d < rest && sum < least; d++) { const x = v[d] - p.values[c + d]; sum += x * x; }
          if (sum < least) { least = sum; best = j; }
        }
        continue;
      }
      for (let j = from, c = from * rest; j < to; j++, c += rest) {
        const limit = kept < BEAM ? Infinity : far[kept - 1];
        let sum = 0;
        for (let d = 0; d < rest && sum < limit; d++) { const x = v[d] - p.centres[c + d]; sum += x * x; }
        if (sum >= limit) continue;
        // Insert in order of distance.
        let at = kept < BEAM ? kept++ : kept - 1;
        for (; at > 0 && far[at - 1] > sum; at--) { far[at] = far[at - 1]; next[at] = next[at - 1]; }
        far[at] = sum; next[at] = j;
      }
    }
    const swap = front; front = next; next = swap; open = kept;
  }
  return best;
}

// The header field. data is the zlib stream of the entries, one plane per coefficient, in base64.
export async function field(p, squeeze) {
  const z = await squeeze(p.bytes);
  let text = ''; for (let i = 0; i < z.length; i += 32768) text += String.fromCharCode.apply(null, z.subarray(i, i + 32768));
  return `"palette":{"count":${p.count},"low":[${Array.from(p.low)}],"step":[${Array.from(p.step)}],"data":"${btoa(text)}"},`;
}
