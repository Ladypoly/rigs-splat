import {openRigs} from '../web/rigs.mjs';
import fs from 'node:fs';
import assert from 'node:assert/strict';
const detail=process.argv.includes('--detail'),root=detail?'outputs/Detail/':'outputs/Temporal/';
function source(file){
  const buf=fs.readFileSync(file),requests=[];
  function read(start,n){
    assert(start>=0&&start+n<=buf.length);
    requests.push({start,n});
    return buf.subarray(start,start+n);
  }
  return {read,requests,bytes:buf.length};
}
const v3=source(detail?root+'protected-32-source.rigs':'outputs/SurfaceStudy/Perch-200k.rigs'),
      v4=source(root+(detail?'protected-32.rigs':'Perch-v4.rigs'));
const report={};
for(const [v,input] of [[3,v3],[4,v4]]){
  const d=await openRigs(input.read,1);
  assert.equal(d.version,v);
  const m=d.clip;
  assert.equal(m.count,200000);
  assert.equal(m.frames,72);
  await d.frame(0);
  const first=input.requests.reduce((s,r)=>s+r.n,0);
  await d.setLevel(4);
  const full=input.requests.reduce((s,r)=>s+r.n,0);
  const start=performance.now();
  for(let i=0;i<m.frames;i++)await d.frame(i);
  const decodeMs=(performance.now()-start)/m.frames;
  assert.equal(new Set(input.requests.map(r=>r.start)).size,input.requests.length);
  assert.equal(input.requests.reduce((s,r)=>s+r.n,0),input.bytes);
  const motion=m.sizes.slice(5).reduce((a,b)=>a+b);
  report['v'+v]={bytes:input.bytes,first,full,motion,static:input.bytes-motion,decodeMs};
  console.log(v,report['v'+v]);
}
const a=await openRigs(v3.read),b=await openRigs(v4.read);
assert.deepEqual(a.clip.probe,b.clip.probe);
for(const k of ['fps','frames','center','radius','cameras','keyframes','layers','ambient','atlas','divisionScale'])
  assert.deepEqual(a.clip[k],b.clip[k]);
report.levels=[];
for(const l of [4,1,2,3]){
  await Promise.all([a.setLevel(l),b.setLevel(l)]);
  assert.deepEqual(a.ids,b.ids);
  const n=25000*2**(l-1);
  assert.equal(a.ids.length,n);
  const order=Array.from({length:72},(_,i)=>(i*31+29)%72);
  for(const i of order){
    const [x,y]=await Promise.all([a.frame(i),b.frame(i)]);
    assert.equal(x.length,n*16);
    assert(Buffer.from(x.buffer).equals(Buffer.from(y.buffer)), 'level '+l+' frame '+i+' mismatch');
  }
  console.log(l,n,'splats x 72 frames identical');
  report.levels.push({splats:n,identicalFrames:72});
}
await assert.rejects(b.frame(72));
await assert.rejects(b.frame(-1));
await assert.rejects(b.setLevel(5));
fs.writeFileSync(root+'parity.json',JSON.stringify(report,null,2));
