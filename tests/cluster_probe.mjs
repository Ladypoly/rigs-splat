// Read-only frustum count oracle. Tests every member rather than timing the renderer.
// Run from the project root with node tests/cluster_probe.mjs
import {openRigs} from '../web/rigs.mjs'
import fs from 'node:fs'
import assert from 'node:assert/strict'

const read = file => JSON.parse(fs.readFileSync('outputs/SurfaceStudy/' + file))
const source = fs.readFileSync('outputs/V5/fit-36.rigs')
const d = await openRigs((s,n) => source.subarray(s,s+n), 4)
const first = await d.frame(0)
const n = first.length / 16
assert.equal(d.version,5)
assert.equal(n,200000)
assert.equal(d.clip.radius,24)
const leaf = 128
function spread(v) {
  let r = 0
  for(let k=0;k<10;k++) r |= ((v>>k)&1)<<(k*3)
  return r
}
const code = new Uint32Array(n)
for(let i=0;i<n;i++) for(let j=0;j<3;j++) {
  const q = Math.floor((first[i*16+j]-d.clip.center[j]+24)/48*1024)
  code[i] |= spread(Math.min(1023,Math.max(0,q)))<<j
}
const ids = Uint32Array.from({length:n},(_,i)=>i).sort((a,b)=>code[a]-code[b] || a-b)
const results = [1,2,4].map(zoom=>({zoom,counts:[],alone:[],all:new Set()}))
for(const t of read('info.json').test) {
  const a = await d.frame(t)
  const rig = read('test/'+t+'/rig.json')
  assert.equal(rig.width,576)
  assert.equal(rig.height,576)
  for(const cam of rig.cameras) for(const r of results) {
    const m=cam.c2w, F=cam.fx*r.zoom, S=288/F, H=Math.sqrt(1+S*S)
    let group=0, individual=0
    for(let off=0;off<n;off+=leaf) {
      let reject=31
      for(let q=off;q<Math.min(n,off+leaf);q++) {
        const i=16*ids[q], dx=a[i]-m[0][3], dy=a[i+1]-m[1][3], dz=a[i+2]-m[2][3]
        const x=dx*m[0][0]+dy*m[1][0]+dz*m[2][0]
        const y=dx*m[0][1]+dy*m[1][1]+dz*m[2][1]
        const z=-(dx*m[0][2]+dy*m[1][2]+dz*m[2][2])
        // Five rejection bits from the vertex shader in web/display.js.
        const sigma=Math.max(a[i+3],a[i+4],a[i+5]), M=S*z+4*sigma*H+2*z/F
        const mask=(x>M)|((x< -M)<<1)|((y>M)<<2)|((y< -M)<<3)|((z<=Math.max(.01,4*sigma))<<4)
        reject &= mask
        if(!mask) individual++
      }
      if(!reject) {
        group+=Math.min(n-off,leaf)
        r.all.add(off)
      }
    }
    assert(group>=individual && group<=n)
    r.counts.push(group)
    r.alone.push(individual)
  }
}
const mean = a => a.reduce((s,n)=>s+n,0)/a.length
console.table(results.map(({zoom,counts,alone,all})=>{
  assert.equal(counts.length,36)
  return {zoom,views:counts.length,groupMean:Math.round(mean(counts)),individualMean:Math.round(mean(alone)),
    rejectedPercent:(100*(1-mean(counts)/n)).toFixed(1),unique:all.size,total:Math.ceil(n/leaf)}
}))
