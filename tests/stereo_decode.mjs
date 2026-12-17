import fs from 'node:fs'
import assert from 'node:assert/strict'
import {openRigs} from '../web/rigs.mjs'

const root='outputs/Stereo/'
async function test(key){
  const pilot=key==='pilot',path=pilot?'outputs/CameraPilot/pilot':root+key
  const buffer=fs.readFileSync(path+'.rigs')
  let bytes=0
  const d=await openRigs((s,n)=>{
    assert(s+n<=buffer.length)
    bytes+=n
    return buffer.subarray(s,s+n)
  },1)
  const n=key.startsWith('control')||pilot?20000:200000
  assert.equal(d.version,5)
  assert.equal(d.clip.frames,6)
  assert.equal(d.clip.count,n)
  assert.equal(d.clip.fps,2)
  await d.frame(0)
  const preview=bytes
  await d.setLevel(4)
  const full=bytes
  const persistent=new Uint8Array(n).fill(1)
  const paths=[]
  const ids=[]
  const counts=[]
  for(let t=0;t<6;t++){
    const data=await d.frame(t)
    assert.equal(data.length,n*16)
    assert(data.every(Number.isFinite))
    const p=new Float32Array(3*n)
    for(let i=0;i<n;i++){
      p.set(data.subarray(i*16,i*16+3),3*i)
      assert(data[i*16+3]>=data[i*16+4]&&data[i*16+4]>0&&data[i*16+13]>0&&data[i*16+13]<=1)
    }
    paths.push(Buffer.from(p.buffer))
    ids.push(d.trackIds(t))
    assert.equal(new Set(ids[t]).size,n)
    if(t>0){
      let changed=0
      for(let j=0;j<n;j++){
        const delta=ids[t][j]-ids[t-1][j]
        assert(delta===0||delta===n)
        if(delta){changed++;persistent[j]=0}
      }
      counts.push(changed)
    }
  }
  assert.equal(bytes,buffer.length)
  const continuous=persistent.reduce((a,b)=>a+b,0)
  if(!pilot){
    const meta=JSON.parse(fs.readFileSync(path+'.json'))
    assert.equal(continuous,meta.continuous)
    assert.deepEqual(counts,meta.resets)
  }
  const label=root+key.replaceAll('/','-')
  fs.writeFileSync(label+'.xyz',Buffer.concat(paths))
  fs.writeFileSync(label+'.ids',Buffer.concat(ids.map(x=>Buffer.from(x.buffer))))
  for(const l of [3,1,2,4]){
    await d.setLevel(l)
    assert.equal(d.ids.length,n*2**(l-4))
    for(const i of [3,0,5,2,4,1]){
      const x=await d.frame(i)
      assert(x.every(Number.isFinite))
      const a=d.trackIds(i)
      for(let j=0;j<d.ids.length;j++)assert.equal(a[j],ids[i][d.ids[j]])
    }
  }
  console.log(key,bytes,preview,full,continuous)
  return {bytes,preview,full,continuous:pilot?null:continuous}
}
const output={}
for (const k of process.argv.slice(2))output[k]=await test(k)
fs.writeFileSync(root+'checked.json',JSON.stringify(output,null,2))
