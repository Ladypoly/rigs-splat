// Both eyes share a stable far-to-near order bounded by the capture sphere.
export function depthSort(active,stride,eyes,{center,radius}){
  const basis=eyes.length===2?eyes[0].basis.map((v,k)=>(v+eyes[1].basis[k])*.5):eyes[0].basis;
  const n=active.length/stride,counts=new Uint32Array(8192),keys=new Uint16Array(n);
  const sorted=new Float32Array(active.length);
  for(let i=0;i<n;i++){
    const d=(active[i*stride]-center[0])*basis[2]+(active[i*stride+1]-center[1])*basis[5]+(active[i*stride+2]-center[2])*basis[8];
    counts[keys[i]=Math.max(0,Math.min(8191,Math.floor(4096-4095*d/radius)))]++;
  }
  let at=0;
  for(let i=0;i<counts.length;i++){const c=counts[i]; counts[i]=at; at+=c;}
  for(let i=0;i<n;i++){
    const to=stride*counts[keys[i]]++;
    for(let k=0;k<stride;k++)sorted[to+k]=active[stride*i+k];
  }
  return sorted;
}
