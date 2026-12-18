// Reads the splats of a Gaussian PLY or SPLAT file in chunks, never loading it whole.
// Port of RigsUnity/Assets/RigsV6/Editor/Convert/SplatSource.cs. A decoded row holds xyz, quaternion wxyz,
// three log scales, linear opacity, three DC colors, then harmonics by channel.
export const FIXED = 14;
const SIZES = {char:1,uchar:1,int8:1,uint8:1,short:2,ushort:2,int16:2,uint16:2,int:4,uint:4,float:4,int32:4,uint32:4,float32:4,double:8,float64:8};
const fr = Math.fround;

export class InputError extends Error {}

function records(n) {
  if (n > 100000000) throw new InputError('More than 100 million splats is not supported.');
  return n;
}

// reader(offset, length) returns a Promise of a Uint8Array. Returns null when another tool must turn the file into a plain PLY first.
export async function openSource(name, size, reader) {
  const ext = name.toLowerCase().split('.').pop();
  if (ext === 'splat') {
    if (size === 0 || size % 32) throw new InputError('A SPLAT file must hold whole 32-byte records.');
    return new SplatSource({reader, size, offset: 0, count: records(size / 32), stride: 32, rest: 0, fields: null, linear: false, splat: true});
  }
  if (ext !== 'ply') return null;
  const head = await reader(0, Math.min(size, 1 << 20));
  const names = new Map();
  let at = 0, skip = 0, count = 0, stride = 0, width = 0, rows = 0, element = null;
  let packed = false, binary = false, ended = false, lists = false;
  const close = () => { if (element !== null && element !== 'vertex' && count === 0) skip += rows * width; };
  for (let n = 0; n < 1024 && !ended; n++) {
    let end = at;
    while (end < head.length && head[end] !== 10) end++;
    if (end >= head.length || end - at > 4096) throw new InputError('This is not a valid PLY file.');
    const w = String.fromCharCode(...head.subarray(at, end)).trim().split(/\s+/).filter(Boolean);
    at = end + 1;
    if (n === 0 && (w.length !== 1 || w[0] !== 'ply')) throw new InputError('This is not a valid PLY file.');
    if (!w.length) continue;
    if (w[0] === 'format') binary = w.length > 1 && w[1] === 'binary_little_endian';
    else if (w[0] === 'element' && w.length === 3) {
      close(); element = w[1]; rows = Number(w[2]); width = 0;
      if (element === 'vertex') count = rows;
    } else if (w[0] === 'property' && w.length >= 3) {
      const s = SIZES[w[1]] || 0;
      // Lists after the splats do not matter. Lists before them have no fixed size.
      if (!s) { if (element === 'vertex' || count === 0) lists = true; continue; }
      if (element === 'vertex') {
        const t = w[1];
        const kind = t === 'float' || t === 'float32' ? 'f' : t === 'double' || t === 'float64' ? 'd' : 'x';
        names.set(w[2], {at: stride, type: kind}); stride += s;
        packed ||= w[2] === 'packed_position';
      }
      width += s;
    } else if (w[0] === 'end_header') ended = true;
  }
  if (!ended || count <= 0) throw new InputError('This PLY has no splats.');
  if (packed || !binary || lists) return null;
  let rest = 0; while (names.has('f_rest_' + rest)) rest++;
  const need = ['x','y','z','rot_0','rot_1','rot_2','rot_3','scale_0','scale_1','scale_2'];
  const linear = names.has('opacity_linear');
  need.push(linear ? 'opacity_linear' : 'opacity', 'f_dc_0', 'f_dc_1', 'f_dc_2');
  for (const k of need) if (!names.has(k)) throw new InputError('This PLY is a mesh or point cloud, not a Gaussian splat. Missing: ' + k);
  if (![0, 9, 24, 45, 72].includes(rest)) throw new InputError('Unexpected number of harmonics: ' + rest);
  for (let i = 0; i < rest; i++) need.push('f_rest_' + i);
  const fields = need.map(k => names.get(k));
  if (fields.some(f => f.type === 'x')) return null;
  if (size < at + skip + count * stride) throw new InputError('The PLY is cut short.');
  return new SplatSource({reader, size, offset: at + skip, count: records(count), stride, rest, fields, linear, splat: false});
}

const finite = Number.isFinite;

export class SplatSource {
  constructor(o) {
    Object.assign(this, o);
    this.Rest = o.rest;
    // Float fields on a four-byte grid can be read through one Float32Array.
    this.fast = !o.splat && o.stride % 4 === 0 && o.fields.every(f => f.type === 'f' && f.at % 4 === 0);
    if (this.fast) this.slots = Int32Array.from(o.fields, f => f.at / 4);
  }
  // Rows [from, from+count) as a chunk for decode().
  async chunk(from, count) {
    const bytes = await this.reader(this.offset + from * this.stride, count * this.stride);
    const copy = bytes.byteOffset % 4 ? bytes.slice() : bytes;
    return {from, count, bytes: copy, view: new DataView(copy.buffer, copy.byteOffset, copy.byteLength),
      floats: this.fast ? new Float32Array(copy.buffer, copy.byteOffset, copy.byteLength >> 2) : null};
  }
  get(c, base, f) { return f.type === 'f' ? c.view.getFloat32(base + f.at, true) : c.view.getFloat64(base + f.at, true); }
  // Writes 14+rest values for source row i of the chunk. Returns false for a splat that cannot be drawn.
  decode(c, i, o, rest) {
    const j = i - c.from, base = j * this.stride;
    if (this.splat) {
      const v = c.view, b = base + 24;
      for (let k = 0; k < 3; k++) {
        o[k] = v.getFloat32(base + 4 * k, true);
        o[7 + k] = Math.log(Math.max(v.getFloat32(base + 12 + 4 * k, true), fr(1e-12)));
        o[11 + k] = fr(fr(fr(c.bytes[b + k] / 255) - .5) / fr(.28209479177387814));
      }
      for (let k = 0; k < 4; k++) o[3 + k] = fr(c.bytes[b + 4 + k] - 128) / 128;
      o[10] = fr(c.bytes[b + 3] / fr(255));
    } else {
      if (this.fast) { const f = c.floats, s = this.slots, r = base >> 2; for (let k = 0; k < FIXED; k++) o[k] = f[r + s[k]]; }
      else for (let k = 0; k < FIXED; k++) o[k] = this.get(c, base, this.fields[k]);
      if (!this.linear) {
        if (Number.isNaN(o[10])) return false;
        o[10] = fr(1 / fr(1 + fr(Math.exp(-Math.max(-80, Math.min(80, o[10]))))));
      }
      // Flat splats may store a zero size, which is minus infinity as a logarithm.
      for (let k = 7; k < 10; k++) if (o[k] === -Infinity) o[k] = -20;
    }
    for (let k = 0; k < FIXED; k++) if (!finite(o[k])) return false;
    let norm = 0;
    for (let k = 3; k < 7; k++) norm = fr(norm + fr(o[k] * o[k]));
    norm = fr(Math.sqrt(norm));
    if (!(norm > fr(1e-10)) || !finite(norm)) return false;
    for (let k = 3; k < 7; k++) o[k] = fr(o[k] / norm);
    for (let k = 7; k < 10; k++) { if (o[k] > 40) return false; if (o[k] < -60) o[k] = -60; }
    o[10] = Math.max(0, Math.min(1, o[10]));
    const from = (this.Rest / 3) | 0, to = (rest / 3) | 0;
    for (let ch = 0; ch < 3; ch++) for (let k = 0; k < to; k++) {
      let v = 0;
      if (k < from) {
        if (this.fast) v = c.floats[(base >> 2) + this.slots[FIXED + ch * from + k]];
        else v = this.get(c, base, this.fields[FIXED + ch * from + k]);
      }
      if (!finite(v)) return false;
      o[FIXED + ch * to + k] = v;
    }
    return true;
  }
}
