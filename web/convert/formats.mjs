// Turns SPZ, SOG, KSPLAT, compressed PLY, zips and the other SplatTransform formats into a plain Gaussian PLY in memory,
// which the packer then reads like any PLY. SplatTransform is MIT licensed (PlayCanvas).
import {readFile, getInputFormat, writeSource, createChunkDataPool, MemoryReadFileSystem, MemoryFileSystem, ZipReadFileSystem, WebPCodec} from '@playcanvas/splat-transform';

// In the browser bundle the WebP decoder for SOG sits next to this file.
if (typeof process === 'undefined') WebPCodec.wasmUrl = new URL('./webp.wasm', import.meta.url).href;

// The one splat file in a zip: lod-meta.json first (the streamed SOG that SuperSplat offers as a download), then
// meta.json, then any other. Chunks of a streamed SOG each have a meta.json of their own, one folder down.
export function pickInZip(names) {
  const files = names.filter(n => !n.endsWith('/')), depth = n => n.split('/').length, base = n => n.split('/').pop().toLowerCase();
  for (const pick of [n => base(n) === 'lod-meta.json', n => base(n) === 'meta.json', n => /\.(ply|splat|spz|sog|ksplat)$/i.test(n)]) {
    const found = files.filter(pick);
    if (!found.length) continue;
    const least = Math.min(...found.map(depth)), top = found.filter(n => depth(n) === least);
    if (top.length !== 1) throw new Error('The zip holds more than one splat file: ' + top.slice(0, 4).map(base).join(', '));
    return top[0];
  }
  throw new Error('No splat file in this zip.');
}

export async function toPly(name, bytes) {
  const memory = new MemoryReadFileSystem();
  memory.set(name, bytes);
  let input = memory, filename = name;
  if (/\.zip$/i.test(name)) {
    input = new ZipReadFileSystem(await memory.createSource(name));
    filename = pickInZip(await input.list());
  }
  // A streamed SOG holds the scene several times. Level 0 is the full one.
  const options = /(^|\/)lod-meta\.json$/i.test(filename) ? {lodSelect: [0]} : {};
  const sources = await readFile({filename, inputFormat: getInputFormat(filename), options, params: [], fileSystem: input});
  if (sources.length !== 1) throw new Error('Expected one scene in this file, found ' + sources.length + '.');
  const out = new MemoryFileSystem();
  try { await writeSource({filename: 'source.ply', outputFormat: 'ply', source: sources[0], pool: createChunkDataPool(), options: {plyInriaLayout: true}}, out); }
  finally { sources[0].close?.(); }
  return out.results.get('source.ply');
}
