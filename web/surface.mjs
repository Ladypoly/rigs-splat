// RGS3–6. Persistent triangle bindings with material probes and optional local ellipses.
import {restoreColors,temporalReader} from './temporal.mjs';
import {hierarchy} from './hierarchy.mjs';
export async function surfaceScene(clip,chunk,initialLevel,layerFor,version=3){
  const temporal=version>=4,tail=version>=5?4:0;
  const {count,vertices,atlas:[materials,h,w],sizes,frames,keyframes:keys,layers,low,step}=clip;
  if(![count,vertices,materials,h,w,frames].every(n=>Number.isSafeInteger(n)&&n>0)||
     count>(temporal?200000:5000000)||vertices>65535||![6,30].includes(materials)||materials*h*w>4194304||keys.length<1||keys.length>(tail&&count<=21845?240:64)||
     (version!==6&&sizes.length!==frames+(temporal?6:5))||layers.length!==4||layers.reduce((a,b)=>a+b,0)!==count||
     layers.some(n=>!Number.isInteger(n)||n<1))throw Error('Invalid surface dimensions');
  const stride=11+keys.length*3+tail;
  const tree=version===6?await hierarchy(clip,chunk,stride,layerFor,validate):null;
  // Recorded RGS5 clips can reuse a patch slot after an occlusion. Preserve the
  // physical track identity across seeks and distinguish a reset from motion.
  let generation;
  if(tail && clip.patchResets!==undefined){
    const patches=vertices/3;
    if(!Number.isInteger(patches)||frames>64||!Array.isArray(clip.patchResets)||
       clip.patchResets.length!==frames-1)throw Error('Invalid recorded track directory');
    generation=[new Uint8Array(patches)];
    for(const encoded of clip.patchResets){
      const bits=atob(encoded);
      if(bits.length!==Math.ceil(patches/8))throw Error('Invalid recorded track mask');
      const next=generation.at(-1).slice();
      for(let j=0;j<patches;j++)next[j]+=(bits.charCodeAt(j>>3)>>(j&7))&1;
      generation.push(next);
    }
  }
  const atlas=chunk(0,materials*h*w,3);
  const buffer=new Map(),poses=new Map();
  let level=0,base,ids;
  async function setLevel(target){
    if(!Number.isInteger(target)||target<1||target>4)throw RangeError('Bad geometry level');
    const parts=[];
    for(let i=0;i<target;i++){
      if(!buffer.has(i))buffer.set(i,chunk(1+i,layers[i],stride)
        .then(data=>temporal?restoreColors(data,stride,tail):data).catch(e=>{buffer.delete(i);throw e}));
      parts.push(new Uint8Array((await buffer.get(i)).buffer));
    }
    const size=layers.slice(0,target).reduce((a,b)=>a+b,0);
    const attr=new Uint8Array(size*stride),cursor=new Uint32Array(4),id=new Uint32Array(size);
    let at=0;
    for(let i=0;i<count;i++){
      const l=layerFor(i);
      if(l>=target)continue;
      const start=cursor[l]++*stride;
      if(cursor[l]>layers[l])throw Error('RGS3 layer mismatch');
      id[at]=i;
      for(let j=0;j<stride;j++)attr[at*stride+j]=parts[l][start+j];
      at++;
    }
    if(at!==size)throw Error('Short RGS3 geometry');
    validate(attr);
    if(tree&&target>=2)await tree.loadMobile();
    base=attr;ids=id;level=target;
  }
  function validate(attr){
    for(let d=0;d<attr.length;d+=stride){
      if(attr[d+6]+attr[d+7]>255||attr[d+8]===0||attr[d+9]>=6)throw Error('Bad surface record');
      if(tail&&(!attr[d+stride-4]||!attr[d+stride-3]))throw Error('Invalid ellipse radii');
      for(let k=0;k<6;k+=2)if((attr[d+k]+256*attr[d+k+1])>=vertices)throw Error('Unknown surface vertex');
    }
  }
  const [probe,readPose]=await Promise.all([atlas,temporal?temporalReader(clip,chunk):null,setLevel(initialLevel)]);
  clip.probe=new Uint8Array(probe.buffer);
  async function pose(i){
    const raw=temporal?await readPose(i):null;
    const data=temporal?null:await chunk(5+i,vertices,8);
    const v=new Float32Array(6*vertices),accum=new Uint16Array(3);
    for(let k=0;k<vertices;k++){
      const j=k*6,d=k*8;
      for(let c=0;c<3;c++){
        if(temporal)accum[c]=raw[5*k+c];
        else accum[c]+=data.getUint16(d+c*2,true);
        v[j+c]=low[c]+accum[c]*step[c];
      }
      let x=(temporal?raw[5*k+3]:data.getUint8(d+6))/127.5-1;
      let y=(temporal?raw[5*k+4]:data.getUint8(d+7))/127.5-1;
      const z=1-Math.abs(x)-Math.abs(y);
      if(z<0){
        const prev=x;
        x=(1-Math.abs(y))*(x<0?-1:1);
        y=(1-Math.abs(prev))*(y<0?-1:1);
      }
      const inv=1/Math.sqrt(x*x+y*y+z*z);
      v[j+3]=x*inv;v[j+4]=y*inv;v[j+5]=z*inv;
    }
    return v;
  }
  const roll=Array.from({length:256},(_,i)=>Math.PI*i/256);
  async function frame(index){
    if(!Number.isInteger(index)||index<0||index>=frames)throw RangeError('Outside the clip');
    if(!poses.has(index)){
      if(poses.size>=8)poses.delete(poses.keys().next().value);
      poses.set(index,pose(index).catch(e=>{poses.delete(index);throw e}));
    }
    if(tree){
      const [v,bounds]=await Promise.all([poses.get(index),tree.bounds(index)]);
      return tree.prepare(bounds,base,ids,level,(a,scales)=>expand(index,v,a,1,scales));
    }
    return expand(index,await poses.get(index),base,Math.sqrt(2**(4-level)));
  }
  function expand(index,v,a,scale,scales){
    const out=new Float32Array(a.length/stride*16);
    const hi=keys.findIndex(t=>t>=index),right=hi<0?keys.length-1:hi,left=Math.max(0,right-1);
    const t=Math.min(1,(index-keys[left])/Math.max(1,keys[right]-keys[left]));
    const factor=.79*(clip.divisionScale??1)*scale;
    for(let d=0,o=0;d<a.length;d+=stride,o+=16){
      const i=6*(a[d]+256*a[d+1]),j=6*(a[d+2]+256*a[d+3]),k=6*(a[d+4]+256*a[d+5]);
      const u=a[d+6]/255,b=a[d+7]/255,c=1-u-b;
      for(let l=0;l<3;l++)out[o+l]=u*v[i+l]+b*v[j+l]+c*v[k+l];
      const x=u*v[i+3]+b*v[j+3]+c*v[k+3],y=u*v[i+4]+b*v[j+4]+c*v[k+4],z=u*v[i+5]+b*v[j+5]+c*v[k+5];
      const s=z+Math.sqrt(x*x+y*y+z*z),q=Math.sqrt(x*x+y*y+s*s);
      if(q>1e-10){out[o+6]=-y/q;out[o+7]=x/q;out[o+9]=s/q}else out[o+6]=1;
      const ax=v[j]-v[i],ay=v[j+1]-v[i+1],az=v[j+2]-v[i+2];
      const bx=v[k]-v[i],by=v[k+1]-v[i+1],bz=v[k+2]-v[i+2];
      const X=ay*bz-az*by,Y=az*bx-ax*bz,Z=ax*by-ay*bx;
      const r=factor*Math.sqrt(.5*Math.sqrt(X*X+Y*Y+Z*Z))/a[d+8]*(scales?scales[o>>4]:1);
      out[o+3]=out[o+4]=r;out[o+5]=r*.12;
      for(let l=0;l<3;l++){
        const l0=a[d+11+3*left+l],l1=a[d+11+3*right+l];
        out[o+10+l]=(l0*l0*(1-t)+l1*l1*t)/65025;
      }
      out[o+13]=.97;out[o+14]=a[d+9];out[o+15]=a[d+10]/128;
      if(tail){
        const k=d+stride-4;
        out[o+3]=r*a[k]/128;out[o+4]=r*a[k+1]/128;
        out[o+13]=a[k+3]/255;
        // Express the first triangle edge in the local XY frame of the normal quaternion.
        // Applying the learned angle here makes the ellipse rotate with its surface.
        const u=out[o+6],v=out[o+7],w=out[o+9];
        const tx=(1-2*v*v)*ax+2*u*v*ay-2*v*w*az;
        const ty=2*u*v*ax+(1-2*u*u)*ay+2*u*w*az;
        const angle=.5*(Math.atan2(ty,tx)+roll[a[k+2]]);
        const sn=Math.sin(angle),cs=Math.cos(angle);
        out[o+6]=u*cs+v*sn;out[o+7]=v*cs-u*sn;
        out[o+8]=w*sn;out[o+9]=w*cs;
      }
    }
    return out;
  }
  function trackIds(index){
    if(!Number.isInteger(index)||index<0||index>=frames)throw RangeError('Outside the clip');
    if(!generation)return ids.slice();
    return ids.map((id,k)=>{
      const d=k*stride,patch=Math.floor((base[d]+base[d+1]*256)/3);
      return id+generation[index][patch]*count;
    });
  }
  return {clip,frame,version,setLevel,trackIds,tree,levels:4,get level(){return level},get ids(){return ids}};
}
