// RGS6. Select a single spatial cut for all views before expanding or sorting splats.
import {restoreColors} from './temporal.mjs';

function planes({basis:b,focus,dist,focal,fy=focal,w,h,ox=0,oy=0}){
  // Axes in world coordinates. Off-centre projection for asymmetric XR eyes.
  const result=[];
  for(const [a,sign,slope] of [[0,1,(w/2+ox+2)/focal],[0,-1,(w/2-ox+2)/focal],
        [1,1,(h/2+oy+2)/fy],[1,-1,(h/2-oy+2)/fy],[0,0,1]]){
    const x=sign*b[a]+slope*b[2],y=sign*b[a+3]+slope*b[5],z=sign*b[a+6]+slope*b[8];
    result.push([x,y,z,dist*slope-x*focus[0]-y*focus[1]-z*focus[2]]);
  }
  return result;
}

function visible(box,i,planes){
  for(const [x,y,z,d] of planes){
    if(x*box[i+(x>0?3:0)]+y*box[i+(y>0?4:1)]+z*box[i+(z>0?5:2)]+d<0)return false;
  }
  return true;
}

export async function hierarchy(clip,chunk,stride,layerFor,validate){
  const {count,frames,center,radius,sizes}=clip;
  const {cluster:C,page:P,source,mobile=false,minDensity=0}=clip.hierarchy||{};
  const groups=count/C,pages=Math.ceil(groups/P),index=6+frames,first=index+1+frames+(mobile?1:0);
  if(C!==64||P!==16||!Number.isInteger(groups)||!(radius>0)||!Number.isInteger(source)||
    source<count||source>count*2||sizes.length!==first+pages||stride>207||!Number.isFinite(minDensity)||minDensity<0)
    throw Error('Invalid RGS6 spatial directory');
  const dir=await chunk(index,count,4);
  const group=new Int32Array(count).fill(-1),start=new Uint16Array(count),copies=new Uint8Array(count);
  const cost=new Uint16Array(groups*5),lengths=new Uint16Array(pages),layer=new Uint8Array(count);
  for(let j=0;j<count;j++){
    const code=dir.getUint32(4*j,true),id=code&0x7fffffff,g=Math.floor(j/C),p=Math.floor(g/P);
    if(id>=count||group[id]!==-1)throw Error('Invalid RGS6 proxy ID');
    group[id]=g;start[id]=lengths[p];copies[id]=1+(code>>>31);
    lengths[p]+=copies[id];
    layer[id]=layerFor(id);
    for(let k=layer[id];k<4;k++)cost[5*g+k]++;
    cost[5*g+4]+=copies[id];
  }
  if(lengths.reduce((a,b)=>a+b,0)!==source)throw Error('Invalid RGS6 leaf count');
  const smallIndex=new Uint32Array(count);
  let mobileCount=0,small;
  for(let id=0;id<count;id++)if(layer[id]<2)smallIndex[id]=mobileCount++;
  async function loadMobile(){
    if(!mobile||small)return;
    const raw=await chunk(first-1,mobileCount,stride);
    const rows=new Uint8Array(restoreColors(raw,stride,4).buffer);
    validate(rows);small=rows;
  }
  // First groups nodes are leaves. Interior nodes mirror the encoder's median splits.
  const children=[],root=build(0,groups);
  function build(a,b){
    if(b-a===1)return a;
    const m=(a+b)>>1,l=build(a,m),r=build(m,b);
    children.push([l,r]);
    return groups+children.length-1;
  }
  async function bounds(i){
    const view=await chunk(index+1+i,groups,14),box=new Float32Array((root+1)*7);
    for(let g=0;g<groups;g++){
      for(let k=0;k<6;k++)box[g*7+k]=center[k%3]+(view.getUint16(g*14+2*k,true)-32768)*radius/32767;
      box[g*7+6]=view.getUint16(g*14+12,true)/65535;
      for(let k=0;k<3;k++)if(box[g*7+k]>box[g*7+3+k])throw Error('Invalid RGS6 bounds');
    }
    for(let j=0;j<children.length;j++){
      const [l,r]=children[j],at=7*(groups+j);
      for(let k=0;k<3;k++){
        box[at+k]=Math.min(box[l*7+k],box[r*7+k]);
        box[at+3+k]=Math.max(box[l*7+3+k],box[r*7+3+k]);
      }
    }
    return box;
  }
  // The format caps decoded leaf payloads at 400k records. Retain touched pages
  // for the loop, and limit outstanding range reads to six.
  const resident=[],pending=new Map(),failed=new Set(),previous=new Uint8Array(groups);
  const api={bounds,prepare,loadMobile,onchange:null,onerror:null,settle:async()=>{
    while(pending.size)await Promise.all([...pending.values()]);
    if(failed.size)throw Error('Detail page unavailable');
  }};
  let desired=[];
  function pump(){
    while(pending.size<6&&desired.length){
      const p=desired.pop();
      if(resident[p]||pending.has(p)||failed.has(p))continue;
      const task=chunk(first+p,lengths[p],stride).then(view=>{
        const a=new Uint8Array(restoreColors(view,stride,4).buffer);
        validate(a);resident[p]=a;
      }).catch(e=>{failed.add(p);api.onerror?.(e)}).finally(()=>{
        pending.delete(p);pump();
        if(!pending.size)api.onchange?.();
      });
      pending.set(p,task);
    }
  }
  function prepare(box,base,ids,level,expand){
    return {select(eyes,budget=200000,stable=true){
      if(!Number.isInteger(budget)||budget<25000||budget>200000||!eyes.length||eyes.length>2)
        throw RangeError('Invalid RGS6 camera or budget');
      const frusta=eyes.map(planes),score=new Float32Array(groups),active=[];
      const cut=new Uint8Array(groups),density=new Float32Array(groups);
      let used=0,visited=0;
      function visit(node){
        visited++;
        const i=node*7;
        if(!visible(box,i,frusta[0])&&!(frusta[1]&&visible(box,i,frusta[1])))return;
        if(node>=groups){
          const pair=children[node-groups];visit(pair[0]);visit(pair[1]);return;
        }
        let projected=0;
        for(const e of eyes){
          const x=(box[i]+box[i+3])*.5-e.focus[0],y=(box[i+1]+box[i+4])*.5-e.focus[1],z=(box[i+2]+box[i+5])*.5-e.focus[2];
          const depth=x*e.basis[2]+y*e.basis[5]+z*e.basis[8]+e.dist;
          projected=Math.max(projected,Math.max(e.focal,e.fy||0)/Math.max(depth,.01));
        }
        density[node]=projected;
        score[node]=box[i+6]*projected;
        active.push(node);cut[node]=1;used+=cost[node*5];
      }
      visit(root);
      if(used>budget)throw Error('RGS6 base exceeds budget');
      const wanted=new Set();
      // Complete a coverage level before spending spare slots locally. Preserve
      // previous choices near the boundary during interactive camera movement.
      for(let k=1;k<=level&&k<=4;k++){
        if(k===level&&k<4)break;
        let need=0;
        for(const g of active)need+=cost[g*5+k]-cost[g*5+k-1];
        if(used+need>budget){
          const rank=g=>score[g]*(stable&&previous[g]>k?1.12:1);
          active.sort((a,b)=>rank(b)-rank(a)||a-b);
        }
        let partial=false;
        for(const g of active){
          if(cut[g]!==k)continue;
          const extra=cost[g*5+k]-cost[g*5+k-1];
          const keep=stable&&previous[g]===5;
          if(k===4&&(score[g]<(keep?1.12:1.28)||density[g]<minDensity*(keep?.9:1)))continue;
          if(used+extra>budget){partial=true;continue}
          used+=extra;cut[g]++;
          if(k===4&&!resident[Math.floor(g/P)])wanted.add(Math.floor(g/P));
        }
        if(partial)break;
      }
      desired=Array.from(wanted).reverse();pump();
      if(stable)previous.set(cut);
      let refined=0;
      for(const g of active)if(cut[g]===5){
        if(resident[Math.floor(g/P)])refined++;
        else {cut[g]=4;used-=cost[g*5+4]-C}
      }
      const attr=new Uint8Array(used*stride),scales=new Float32Array(used);
      const factors=[0,Math.sqrt(8),2,Math.SQRT2,1,1];
      let at=0;
      // Preserve source ID order within depth bins even when a neighbour refines.
      for(let j=0;j<ids.length;j++){
        const id=ids[j],g=group[id],q=cut[g];
        if(q<=layer[id])continue;
        const dense=q===5,coarse=q===2&&small;
        const src=dense?resident[Math.floor(g/P)]:coarse?small:base;
        const from=(dense?start[id]:coarse?smallIndex[id]:j)*stride,n=dense?copies[id]:1;
        for(let l=0;l<n*stride;l++)attr[at*stride+l]=src[from+l];
        scales[at++]=factors[q];if(n===2)scales[at++]=1;
      }
      if(at!==used||used>budget)throw Error('RGS6 cut count mismatch');
      return {rows:expand(attr,scales),stats:{used,budget,refined,clusters:active.length,visited,
          pages:resident.filter(Boolean).length,waiting:wanted.size,failed:failed.size}};
    }};
  }
  return api;
}
