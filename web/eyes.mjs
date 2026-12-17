// XR local Y-up metres to the clip's Z-up units, with the subject in front of the viewer.
export function xrEye(view,viewport,center,home){
  const m=view.transform.matrix,p=view.projectionMatrix;
  const {x,y,width:w,height:h}=viewport;
  const scale=home/1.6;
  return {x,y,w,h,dist:0,focal:w*p[0]/2,fy:h*p[5]/2,ox:-w*p[8]/2,oy:-h*p[9]/2,
    focus:[center[0]+m[12]*scale,center[1]-home-m[14]*scale,center[2]+m[13]*scale],
    basis:[m[0],m[4],-m[8],-m[2],-m[6],m[10],m[1],m[5],-m[9]]};
}

export function previewEyes(camera,home){
  const w=Math.floor(camera.w/2),shift=home*.032/1.6;
  return [-1,1].map((s,i)=>({...camera,w,x:i*w,
    focus:camera.focus.map((v,k)=>v+s*shift*camera.basis[3*k])}));
}
