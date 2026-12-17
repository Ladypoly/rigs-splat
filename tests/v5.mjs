import fs from 'node:fs'
import assert from 'node:assert/strict'
import {openRigs} from '../web/rigs.mjs'

async function verify(file,n,frames) {
  const b=fs.readFileSync(file),reads=new Set()
  let bytes=0
  const scene=await openRigs((s,len)=>{
    assert(s+len<=b.length)
    if(!reads.has(s))bytes+=len
    reads.add(s)
    return b.subarray(s,s+len)
  },1)
  assert.equal(scene.version,5)
  assert.equal(scene.clip.frames,frames)
  const stats={bytes:b.length,levels:[]}
  for(const level of [1,4,2,3]){
    await scene.setLevel(level)
    const size=n*2**(level-4)
    assert.equal(scene.ids.length,size)
    const first=await scene.frame(0)
    if(level===1)stats.preview=bytes
    if(level===1){
      await scene.setLevel(4)
      stats.fullBeforePrefetch=bytes
      await scene.setLevel(1)
    }
    for(let i=0;i<frames;i++){
      const id=(i*31+29)%frames
      const rows=await scene.frame(id)
      assert.equal(rows.length,size*16)
      assert(rows.every(Number.isFinite))
      if(id===0)assert(Buffer.from(first.buffer).equals(Buffer.from(rows.buffer)))
      for(let j=0;j<size*16;j+=16){
        if(rows[j+3]<rows[j+4]||rows[j+5]<=0||rows[j+13]<=0||rows[j+13]>1)throw Error('invalid shape')
        const norm=rows[j+6]**2+rows[j+7]**2+rows[j+8]**2+rows[j+9]**2
        if(Math.abs(norm-1)>.00001)throw Error('invalid rotation')
      }
    }
    stats.levels.push({size,frames})
  }
  assert.equal(bytes,b.length)
  await assert.rejects(scene.frame(frames))
  await assert.rejects(scene.setLevel(5))
  console.log(file,stats)
  return stats
}
const tree=await verify('outputs/V5/fit-36.rigs',200000,72)
const camera=await verify('outputs/CameraPilot/pilot.rigs',20000,6)
fs.writeFileSync('outputs/V5/checks.json',JSON.stringify({tree,camera},null,2))
