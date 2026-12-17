import {surfaceScene} from './surface.mjs';
function crc32(bytes){
  let x=-1;
  for(const byte of bytes){
    x^=byte;
    for(let i=0;i<8;i++)x=(x>>>1)^((x&1)?0xedb88320:0);
  }
  return (~x)>>>0;
}

async function unpack(input,count,stride){
  const reader=new Blob([input]).stream().pipeThrough(new DecompressionStream('deflate')).getReader();
  const out=new Uint8Array(count*stride);
  let p=0;
  while(true){
    const {value,done}=await reader.read();
    if(done)break;
    if(p+value.length>out.length){await reader.cancel();throw Error('Oversized RIGS block');}
    out.set(value,p);p+=value.length;
  }
  if(p!==out.length)throw Error('Incomplete RIGS block');
  const bytes=new Uint8Array(p);
  for(let j=0;j<stride;j++)for(let i=0;i<count;i++)bytes[i*stride+j]=out[j*count+i];
  return new DataView(bytes.buffer);
}

function quaternion(view,offset,out,index){
  let norm=0;
  for(let j=0;j<4;j++){
    const v=view.getInt16(offset+2*j,true);
    out[index+j]=v;
    norm+=v*v;
  }
  if(!norm)throw Error('Invalid RIGS quaternion');
  const s=1/Math.sqrt(norm);
  for(let j=0;j<4;j++)out[index+j]*=s;
}

function layerFor(i){
  const group=i>>>3,lane=(i+group*5+(group>>>3))&7;
  return lane===0?0:lane===4?1:(lane&1)?3:2;
}

export async function openRigs(read,initialLevel=4){
  const prefix=await read(0,12);
  const header=new DataView(prefix.buffer,prefix.byteOffset,prefix.length);
  const length=header.getUint32(4,true);
  const version=header.getUint32(0)-0x52475330;
  if(version<1||version>6||!length||length>8388608)throw Error('Unsupported RIGS header');
  const text=await read(12,length);
  if(crc32(text)!==header.getUint32(8,true))throw Error('RIGS header checksum failed');
  const clip=JSON.parse(new TextDecoder().decode(text));
  const {count:n,block,frames,tracks,sizes,bounds,motion}=clip, g=tracks?.length;
  let at=12+length;
  const offsets=sizes.map(size=>{
    const start=at;at+=size;
    if(!Number.isSafeInteger(at)||!Number.isSafeInteger(size)||size<=0)throw Error('Invalid block size');
    return start;
  });
  const chunk=async(index,count,stride)=>unpack(await read(offsets[index],sizes[index]),count,stride);
  if(version>=3)return surfaceScene(clip,chunk,initialLevel,layerFor,version);
  const layers=version===2?clip.layers:[n],L=layers.length;
  if(!Array.isArray(layers)||L!==(version===2&&n>=8?4:1)||
     !layers.every(k=>Number.isSafeInteger(k)&&k>0)||layers.reduce((a,b)=>a+b,0)!==n||
     (version===2&&(clip.grid.length!==3||!clip.grid.every(k=>Number.isInteger(k)&&k>0&&k<=65535))))
    throw Error('Invalid layer directory');
  if(![n,block,frames,g].every(v=>Number.isSafeInteger(v)&&v>0)||n>5000000||block>256||
     frames>10000000||g>65536||sizes.length!==L+Math.ceil(frames/block)||!(clip.fps>0))
    throw Error('Invalid RIGS dimensions');
  const geometry=new Map();
  async function getLayer(l){
    const count=layers[l],disc=version===2&&clip.disc,stride=disc?20:26;
    const raw=await chunk(l,count,stride);
    const previous=[0,0,0];
    const rows=new Float32Array(count*14),slots=new Uint16Array(count);
    for(let i=0;i<count;i++){
      const o=i*stride,d=i*14;
      for(let j=0;j<6;j++){
        let code=raw.getUint16(o+2*j,true);
        if(version===2&&j<3){
          previous[j]=(previous[j]+code)&65535;
          const v=previous[j]*65535/clip.grid[j];
          // Resolve exact ties to even, as in the Python reader.
          code=v%1===.5?Math.round(v/2)*2:Math.round(v);
        }
        const value=bounds[0][j]+bounds[1][j]*code;
        rows[d+j]=j<3?value:Math.exp(Math.fround(value));
      }
      if(disc){
        const a=raw.getUint8(o+12)/255,b=raw.getUint8(o+13)/255;
        const x=a+b-1,y=a-b,z=Math.max(0,1-Math.abs(x)-Math.abs(y));
        const w=Math.hypot(x,y,z)+z,inv=1/Math.hypot(x,y,w);
        rows[d+6]=-y*inv;rows[d+7]=x*inv;rows[d+9]=w*inv;
      }else quaternion(raw,o+12,rows,d+6);
      const c=o+stride-6,green=version===2?raw.getUint8(c+1):0;
      for(let j=0;j<4;j++)rows[d+10+j]=((raw.getUint8(c+j)+(j%2===0?green:0))&255)/255;
      slots[i]=raw.getUint16(o+stride-2,true);
      if(slots[i]>=g)throw Error('Invalid track index');
    }
    return {rows,slots};
  }
  let base,slots,ids,level=0;
  async function setLevel(target){
    if(!Number.isInteger(target)||target<1||target>L)throw RangeError('Bad geometry level');
    const parts=[];
    for(let i=0;i<target;i++){
      if(!geometry.has(i))geometry.set(i,getLayer(i).catch(e=>{geometry.delete(i);throw e}));
      parts.push(await geometry.get(i));
    }
    const size=layers.slice(0,target).reduce((a,b)=>a+b);
    const out=new Float32Array(size*14),track=new Uint16Array(size),keys=new Uint32Array(size);
    const cursor=new Uint32Array(target),gain=Math.sqrt(2**(L-target));
    let k=0;
    for(let i=0;i<n;i++){
      const l=L===1?0:layerFor(i);
      if(l>=target)continue;
      const j=cursor[l]++,part=parts[l];
      if(j>=layers[l])throw Error('Layer size mismatch');
      keys[k]=i;track[k]=part.slots[j];
      for(let a=0;a<14;a++)out[14*k+a]=part.rows[14*j+a];
      out[14*k+3]*=gain;out[14*k+4]*=gain;k++;
    }
    if(k!==size)throw Error('Incomplete geometry layer');
    base=out;slots=track;ids=keys;level=target;
  }
  await setLevel(Math.min(initialLevel,L));
  async function motionPage(page){
    const data=await chunk(L+page,Math.min(block,frames-page*block)*g,14);
    if(version===2){
      const step=14*g;
      for(let p=step;p<data.byteLength;p+=2)
        data.setUint16(p,data.getUint16(p,true)+data.getUint16(p-step,true),true);
    }
    return data;
  }
  const cache=new Map();
  async function frame(index){
    if(!Number.isInteger(index)||index<0||index>=frames)throw RangeError('Outside the clip');
    const page=Math.floor(index/block);
    if(!cache.has(page)){
      if(cache.size>=4)cache.delete(cache.keys().next().value);
      cache.set(page,motionPage(page));
    }
    const data=await cache.get(page),pose=new Float32Array(7*g);
    for(let i=0;i<g;i++){
      const o=((index%block)*g+i)*14;
      for(let j=0;j<3;j++)pose[i*7+j]=motion[0][j]+motion[1][j]*data.getUint16(o+2*j,true);
      quaternion(data,o+6,pose,i*7+3);
    }
    const rows=base.slice();
    for(let i=0;i<slots.length;i++){
      const p=14*i,o=slots[i]*7;
      const x=pose[o+3],y=pose[o+4],z=pose[o+5],w=pose[o+6];
      const a=base[p],b=base[p+1],c=base[p+2];
      const u=2*(y*c-z*b),v=2*(z*a-x*c),s=2*(x*b-y*a);
      rows[p]=a+w*u+y*s-z*v+pose[o];
      rows[p+1]=b+w*v+z*u-x*s+pose[o+1];
      rows[p+2]=c+w*s+x*v-y*u+pose[o+2];
      const A=base[p+6],B=base[p+7],C=base[p+8],D=base[p+9];
      rows[p+6]=w*A+x*D+y*C-z*B;
      rows[p+7]=w*B+y*D+z*A-x*C;
      rows[p+8]=w*C+z*D+x*B-y*A;
      rows[p+9]=w*D-x*A-y*B-z*C;
    }
    return rows;
  }
  return {clip,frame,version,setLevel,levels:L,get level(){return level},get ids(){return ids}};
}
