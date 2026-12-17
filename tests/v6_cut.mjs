import assert from 'node:assert/strict';
import fs from 'node:fs';
import {openRigs} from '../web/rigs.mjs';
import {previewEyes,xrEye} from '../web/eyes.mjs';
const root='outputs/V6/',input=fs.readFileSync(root+'Perch-v6.rigs');
const reads=[],scene=await openRigs((a,n)=>{reads.push([a,n]);return input.subarray(a,a+n)},1);
const {clip,tree}=scene;
assert.equal(scene.version,6);
assert.equal(clip.hierarchy.source,384500);
assert.equal(clip.frames,72);
const basis=[1,0,0,0,0,1,0,1,0];
const home=clip.radius*clip.orbitScale;
const eye={w:2048,h:1024,basis,focus:clip.center,dist:home,focal:610};
const sample=xrEye({transform:{matrix:[1,0,0,0,0,1,0,0,0,0,1,0,-.032,0,0,1]},
  projectionMatrix:[1.1,0,0,0,0,1,0,0,.12,-.04,0,0,0,0,0,1]},
  {x:0,y:0,width:1024,height:1024},clip.center,home);
assert.deepEqual(sample.basis.map(x=>x+0),basis);
assert(sample.ox<0&&sample.oy>0&&sample.focus[0]<eye.focus[0]);
const first=await scene.frame(0);
assert((first.select(previewEyes(eye,home),25000)).stats.used<=25000);
await scene.setLevel(4);
const initial=await scene.frame(0),eyes=previewEyes({...eye,focal:4500},home);
const proxy=initial.select(eyes,200000,false);
assert(proxy.stats.waiting>0&&proxy.stats.refined===0);
await tree.settle();
const full=initial.select(eyes,200000,false);
assert(full.stats.refined>0&&full.stats.used>proxy.stats.used);
assert(full.stats.pages<196&&full.stats.waiting===0);
assert.throws(()=>initial.select(eyes,200001));
const timings={},max={},min={},summary={};
for(const budget of [25000,50000,100000,200000]){
  max[budget]=0;min[budget]=Infinity;timings[budget]=[];
}
for(let i=0;i<clip.frames;i++){
  const pose=await scene.frame(i),t=i/clip.frames*2*Math.PI,c=Math.cos(t),s=Math.sin(t);
  const stereo=previewEyes({...eye,basis:[c,0,-s,s,0,c,0,1,0],focal:610*(1+5*s*s)},home);
  for(const budget of [25000,50000,100000,200000]){
    const t0=performance.now();
    const {rows,stats}=pose.select(stereo,budget,false);
    timings[budget].push(performance.now()-t0);
    assert(stats.used>0&&stats.used<=budget&&rows.length===stats.used*16);
    assert(rows.every(Number.isFinite));
    max[budget]=Math.max(max[budget],stats.used);
    min[budget]=Math.min(min[budget],stats.used);
  }
  await tree.settle();
}
for(const [budget,t] of Object.entries(timings)){
  t.sort((a,b)=>a-b);
  summary[budget]={max:max[budget],min:min[budget],medianSelectExpandMs:t[36],p95SelectExpandMs:t[68]};
}
const result={summary,poses:72,eyes:2,firstClosePages:full.stats.pages,
  firstCloseProxy:proxy.stats.used,firstCloseReady:full.stats.used};
console.log(result);
fs.writeFileSync(root+'cuts.json',JSON.stringify(result,null,2));
