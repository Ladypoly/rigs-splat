// RGS4. Attribute prediction is reversed once per layer, before interleaving IDs.
export function restoreColors(view,stride,tail=0){
  const a=new Uint8Array(view.buffer);
  for(let i=11;i<a.length;i+=stride){
    const r=a[i],g=a[i+1],b=a[i+2];
    for(let j=i+3;j<i+stride-11-tail;j+=3){
      a[j+1]+=g;
      a[j]+=r+a[j+1];
      a[j+2]+=b+a[j+1];
    }
    a[i]+=g;a[i+2]+=g;
  }
  return view;
}

function endpoints(i,span,frames){
  let a=Math.floor(i/span)*span,b=Math.min(frames-1,a+span);
  while(a<i&&i<b){
    const mid=Math.floor((a+b)/2);
    if(i===mid)return [a,b];
    if(i<mid)b=mid;else a=mid;
  }
  return null;
}

function signed(v){return (v>>>1)^-(v&1)}

export async function temporalReader({span,frames,vertices},chunk){
  if(!Number.isInteger(span)||span<2||span>32)throw Error('Invalid pose interval');
  const tree=await chunk(5,vertices,2);
  const parent=new Uint16Array(vertices);
  for(let k=0;k<vertices;k++){
    const distance=tree.getUint16(k*2,true);
    if(distance>k||(k>0&&!distance))throw Error('Invalid motion parent');
    parent[k]=k-distance;
  }
  // Request the whole dependency path in parallel. Cache integers, never float predictions.
  const cache=new Map();
  function get(i){
    if(cache.has(i)){
      const hit=cache.get(i);
      cache.delete(i);cache.set(i,hit);
      return hit;
    }
    const p=decode(i).catch(e=>{if(cache.get(i)===p)cache.delete(i);throw e});
    cache.set(i,p);
    while(cache.size>Math.max(8,span+1))cache.delete(cache.keys().next().value);
    return p;
  }
  async function decode(i){
    const pair=endpoints(i,span,frames);
    const [data,left,right]=await Promise.all([chunk(6+i,vertices,8),...(pair?pair.map(get):[])]);
    const v=new Uint16Array(vertices*5);
    for(let k=0;k<vertices;k++){
      const d=k*8,o=k*5,base=parent[k]*5;
      for(let j=0;j<3;j++)v[o+j]=v[base+j]+signed(data.getUint16(d+2*j,true));
      v[o+3]=signed(data.getUint8(d+6))&255;
      v[o+4]=signed(data.getUint8(d+7))&255;
    }
    if(pair){
      const a=pair[1]-i,b=i-pair[0],half=(a+b)>>1;
      for(let j=0;j<v.length;j++){
        const pred=Math.floor((a*left[j]+b*right[j]+half)/(a+b));
        v[j]=(v[j]+pred)&(j%5<3?65535:255);
      }
    }
    return v;
  }
  return get;
}
