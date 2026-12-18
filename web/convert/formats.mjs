// Turns SPZ, SOG, KSPLAT, compressed PLY and the other SplatTransform formats into a plain Gaussian PLY in memory,
// which the packer then reads like any PLY. SplatTransform is MIT licensed (PlayCanvas).
import {readFile, getInputFormat, writeSource, createChunkDataPool, MemoryReadFileSystem, MemoryFileSystem, WebPCodec} from '@playcanvas/splat-transform';

// In the browser bundle the WebP decoder for SOG sits next to this file.
if (typeof process === 'undefined') WebPCodec.wasmUrl = new URL('./webp.wasm', import.meta.url).href;

export async function toPly(name, bytes) {
  const input = new MemoryReadFileSystem();
  input.set(name, bytes);
  const sources = await readFile({filename: name, inputFormat: getInputFormat(name), options: {}, params: [], fileSystem: input});
  if (sources.length !== 1) throw new Error('Expected one scene in this file, found ' + sources.length + '.');
  const out = new MemoryFileSystem();
  try { await writeSource({filename: 'source.ply', outputFormat: 'ply', source: sources[0], pool: createChunkDataPool(), options: {plyInriaLayout: true}}, out); }
  finally { sources[0].close?.(); }
  return out.results.get('source.ply');
}
