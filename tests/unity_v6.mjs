import fs from 'node:fs';
import {createHash} from 'node:crypto';
import {inflateSync} from 'node:zlib';
import assert from 'node:assert/strict';
import {temporalReader} from '../web/temporal.mjs';

const file=fs.readFileSync('outputs/V6/Perch-v6.rigs');
let at=12+file.readUInt32LE(4);
const clip=JSON.parse(file.subarray(12,at));
const blocks=clip.sizes.map(length=>{const start=at;at+=length;return file.subarray(start,at)});
const pose=await temporalReader(clip,async(idx,count,stride)=>{
  const raw=inflateSync(blocks[idx]),out=new Uint8Array(raw.length);
  for(let i=0;i<count;i++)for(let k=0;k<stride;k++)out[i*stride+k]=raw[k*count+i];
  return new DataView(out.buffer);
});
const hashes=fs.readFileSync('outputs/UnityV6/poses.txt','utf8').trim().split(/\r?\n/);
assert.equal(hashes.length,clip.frames);
for(let f=0;f<clip.frames;f++){
  const p=await pose(f),packed=Buffer.alloc(clip.vertices*8);
  for(let i=0;i<clip.vertices;i++){
    for(let k=0;k<3;k++)packed.writeUInt16LE(p[5*i+k],i*8+2*k);
    packed[i*8+6]=p[5*i+3];packed[i*8+7]=p[5*i+4];
  }
  assert.equal(createHash('sha256').update(packed).digest('hex'),hashes[f],'Pose '+f);
}
console.log('Unity and WebGL decoder match, all '+clip.frames+' poses');
