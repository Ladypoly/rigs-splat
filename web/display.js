import {previewEyes,xrEye} from './eyes.mjs';
import {depthSort} from './depth.mjs';
const $ = id=>document.getElementById(id);
const canvas=globalThis.document?.querySelector('canvas'), gl=canvas?.getContext('webgl2',{alpha:true,antialias:false});
const vertex = `#version 300 es
precision highp float;
layout(location=0) in vec3 pos;
layout(location=1) in vec3 scale;
layout(location=2) in vec4 rot;
layout(location=3) in vec4 color;
#ifdef SURFACE
layout(location=4) in vec2 surface;
uniform highp sampler2DArray probe;
uniform float reflection;
uniform vec3 meanProbe[6];
vec3 displayRGB(vec3 light){
  light=clamp(light,0.,1.);
  return mix(12.92*light,1.055*pow(light,vec3(1./2.4))-.055,greaterThan(light,vec3(.0031308)));
}
#endif
uniform mat3 basis;
uniform vec3 center;
uniform float distanceToTarget;
uniform vec2 viewport, focal, offsetPx;
out vec2 uv;
out vec4 tint;
vec3 axis(vec3 v){return basis*(v+2.*cross(rot.xyz,cross(rot.xyz,v)+rot.w*v));}
void main(){
  vec3 p=basis*(pos-center); p.z+=distanceToTarget;
  // Test in camera space first. Near the eye, the perspective derivative
  // of even a distant off-axis splat can otherwise span the entire viewport.
  float sigma=max(scale.x,max(scale.y,scale.z));
  vec2 slope=(.5*viewport+abs(offsetPx))/focal;
  vec2 margin=4.*sigma*sqrt(1.+slope*slope)+2.*p.z/focal;
  float nearDepth=max(.01,4.*sigma);
  if(p.z<=nearDepth||any(greaterThan(abs(p.xy),p.z*slope+margin))){
    gl_Position=vec4(2.,2.,2.,1.);return;
  }
  mat3 m=mat3(axis(vec3(scale.x,0,0)),axis(vec3(0,scale.y,0)),axis(vec3(0,0,scale.z)));
  vec3 a=vec3(1.,0.,-p.x/p.z)*m*(focal.x/p.z);
  vec3 b=vec3(0.,1.,-p.y/p.z)*m*(focal.y/p.z);
  // Cholesky factor of the screen-space covariance.
  float x=sqrt(dot(a,a)+.25), y=dot(a,b)/x, z=sqrt(max(.25,dot(b,b)+.25-y*y));
  // Fade individual oversized footprints as the camera passes through them.
  float extent=max(x,length(vec2(y,z)))/min(viewport.x,viewport.y);
  float visibility=smoothstep(nearDepth,1.5*nearDepth,p.z)*(1.-smoothstep(.085,.15,extent));
  if(visibility<=0.){gl_Position=vec4(2.,2.,2.,1.);return;}
  uv=vec2((gl_VertexID&1)==0?-3.:3.,(gl_VertexID&2)==0?-3.:3.);
  vec2 pixel=offsetPx+focal*p.xy/p.z+mat2(x,y,0.,z)*uv;
  gl_Position=vec4(2.*pixel/viewport,0.,1.);
  tint=color;
  tint.a*=visibility;
#ifdef SURFACE
  vec3 n=normalize(axis(vec3(0,0,1))),v=normalize(p);
  vec3 ray=transpose(basis)*reflect(v,n);
  vec2 st=vec2(atan(ray.y,ray.x)/6.28318530718,asin(clamp(ray.z,-1.,1.))/3.14159265359)+.5;
  float bins=float(textureSize(probe,0).z)/6.;
  float angleBin=clamp((-dot(n,v)-.2)*5.,0.,bins-1.);
  float first=surface.x*bins+floor(angleBin);
  vec3 lo=textureLod(probe,vec3(st,first),0.).rgb;
  vec3 hi=textureLod(probe,vec3(st,first+ceil(angleBin)-floor(angleBin)),0.).rgb;
  vec3 glossy=mix(meanProbe[int(surface.x)],6.*mix(lo*lo,hi*hi,fract(angleBin)),reflection);
  tint.rgb=displayRGB(color.rgb+surface.y*glossy);
#endif
}`;
const fragment = `#version 300 es
precision highp float;
in vec2 uv; in vec4 tint; out vec4 result;
void main(){
  float a=tint.a*exp(-.5*dot(uv,uv));
  if(a<.0039)discard;
  result=vec4(tint.rgb*a,a);
}`;

function setup(clip){
  if(!gl)throw Error('WebGL 2 is unavailable. Enable graphics acceleration or try another browser.');
  const program=gl.createProgram();
  for(const [type,src] of [[gl.VERTEX_SHADER,vertex],[gl.FRAGMENT_SHADER,fragment]]){
    const s=gl.createShader(type);
    gl.shaderSource(s,clip.probe?src.replace('#version 300 es','#version 300 es\n#define SURFACE'):src);gl.compileShader(s);
    if(!gl.getShaderParameter(s,gl.COMPILE_STATUS))throw Error(gl.getShaderInfoLog(s));
    gl.attachShader(program,s);
  }
  gl.linkProgram(program);
  if(!gl.getProgramParameter(program,gl.LINK_STATUS))throw Error(gl.getProgramInfoLog(program));
  gl.useProgram(program);
  gl.bindBuffer(gl.ARRAY_BUFFER,gl.createBuffer());
  let offset=0;
  const attributes=clip.probe?[3,3,4,4,2]:[3,3,4,4];
  if(clip.probe){
    const [layers,h,w]=clip.atlas;
    gl.bindTexture(gl.TEXTURE_2D_ARRAY,gl.createTexture());
    gl.texParameteri(gl.TEXTURE_2D_ARRAY,gl.TEXTURE_MIN_FILTER,gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D_ARRAY,gl.TEXTURE_MAG_FILTER,gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D_ARRAY,gl.TEXTURE_WRAP_T,gl.CLAMP_TO_EDGE);
    gl.pixelStorei(gl.UNPACK_ALIGNMENT,1);
    gl.texImage3D(gl.TEXTURE_2D_ARRAY,0,gl.RGB8,w,h,layers,0,gl.RGB,gl.UNSIGNED_BYTE,clip.probe);
    gl.uniform3fv(gl.getUniformLocation(program,'meanProbe[0]'),clip.ambient.flat());
  }
  attributes.forEach((size,i)=>{
    gl.enableVertexAttribArray(i);
    gl.vertexAttribPointer(i,size,gl.FLOAT,false,clip.probe?64:56,offset);
    gl.vertexAttribDivisor(i,1);offset+=size*4;
  });
  gl.enable(gl.BLEND);gl.blendFunc(gl.ONE,gl.ONE_MINUS_SRC_ALPHA);
  return key=>gl.getUniformLocation(program,key);
}

export async function play(clip,source,decode,options={}){
  const uniform=setup(clip),stride=clip.probe?16:14;
  const {fps,frames,center,radius,cameras}=clip;
  $('source').textContent=source;
  document.title=$('name').textContent=clip.name;
  $('seek').max=frames-1;
  for(const c of cameras)$('views').add(new Option(c.name));
  const home=radius*(clip.orbitScale??2.52);
  let yaw=.24,pitch=.29,distance=home,frame=0,playing=!options.manual,current=null,last=0;
  let budget=options.budget??200000,stereo=!!options.stereo,xr=null,zoom=1,instances=0;
  if(clip.probe&&(options.compareGloss??options.manual)){
    const toggle=document.createElement('button');
    toggle.id='reflection';
    toggle.setAttribute('aria-pressed','true');
    toggle.textContent='Reflections on';
    toggle.onclick=()=>{
      const on=toggle.getAttribute('aria-pressed')!=='true';
      toggle.setAttribute('aria-pressed',String(on));
      toggle.textContent='Reflections '+(on?'on':'off');
      draw();
    };
    document.querySelector('aside').prepend(toggle);
  }
  const cache=new Map();
  function load(i){
    if(!cache.has(i)){
      while(cache.size>=Math.max(4,Math.min(48,Math.floor(160e6/(stride*4*(clip.count??Math.max(...clip.counts)))))))cache.delete(cache.keys().next().value);
      cache.set(i,decode(i));
    }
    return cache.get(i);
  }
  function draw(){
    if(!current||xr)return;
    const w=canvas.width,h=canvas.height;
    const cy=Math.cos(yaw),sy=Math.sin(yaw),cp=Math.cos(pitch),sp=Math.sin(pitch);
    let basis=[cy,-sy*sp,-sy*cp, sy,cy*sp,cy*cp, 0,cp,-sp];
    let focal=Math.min(w,h)*1.03;
    const camera=cameras[$('views').selectedIndex-1];
    let focus=center,dist=distance;
    if(camera){
      const m=camera.c2w;
      basis=m.slice(0,3).flatMap(r=>[r[0],r[1],-r[2]]);
      focus=m.slice(0,3).map(r=>r[3]);dist=0;
      focal=Math.min(w/clip.width,h/clip.height)*camera.fx;
    }
    const eye={basis,focus,dist,focal:focal*zoom,w,h};
    const eyes=stereo?previewEyes(eye,home):[eye];
    upload(eyes,budget);render(eyes);
    $('angle').textContent=((Math.round(yaw*180/Math.PI)%360+360)%360)+'°';
    $('needle').style.transform='rotate('+yaw+'rad)';
  }
  function upload(eyes,limit){
    const selection=current.select?.(eyes,limit,!options.manual);
    const active=selection?selection.rows:current;
    if(clip.probe)gl.uniform1f(uniform('reflection'),$('reflection')?.getAttribute('aria-pressed')==='false'?0:1);
    const n=active.length/stride;
    if(selection&&n>limit)throw Error('Visible splat budget exceeded');
    const sorted=depthSort(active,stride,eyes,clip);
    gl.bufferData(gl.ARRAY_BUFFER,sorted,gl.DYNAMIC_DRAW);
    instances=n;
    const stats=selection?.stats;
    if(stats)canvas.dataset.cut=JSON.stringify({...stats,eyes:eyes.length});
    $('stat').textContent=n.toLocaleString('en-US')+' splats   ·   '+(stats?
        stats.refined+' fine clusters   ·   '+(stats.waiting?stats.waiting+' pages loading':stats.pages+' pages ready'):
        fps.toFixed(2).replace(/\.00$/,'')+' fps   ·   '+cameras.length+' cameras');
  }
  function render(eyes){
    gl.clearColor(0,0,0,0);gl.clear(gl.COLOR_BUFFER_BIT);
    for(const {basis,focus,dist,focal,fy=focal,w,h,x=0,y=0,ox=0,oy=0} of eyes){
      gl.viewport(x,y,w,h);
      gl.uniformMatrix3fv(uniform('basis'),false,basis);
      gl.uniform3fv(uniform('center'),focus);gl.uniform1f(uniform('distanceToTarget'),dist);
      gl.uniform2f(uniform('focal'),focal,fy);gl.uniform2f(uniform('viewport'),w,h);
      gl.uniform2f(uniform('offsetPx'),ox,oy);
      gl.drawArraysInstanced(gl.TRIANGLE_STRIP,0,4,instances);
    }
  }
  let token=0,requested=0;
  async function show(i){
    requested=i;
    const id=++token;
    const rows=await load(i);
    if(id!==token)return;
    frame=i;current=rows;draw();$('seek').value=i;
    $('clock').textContent=(i+1)+' / '+frames;
    if(playing)for(let k=1;k<=3;k++)load((i+k)%frames).catch(fail);
  }
  function pause(value){
    playing=!value;
    $('toggle').textContent=playing?'Ⅱ':'▶';
    $('toggle').setAttribute('aria-label',playing?'Pause':'Play');
    if(!playing)token++;
  }
  function fail(error){pause(true);$('note').textContent=error.message;}
  $('toggle').onclick=()=>pause(playing);
  $('seek').oninput=e=>{pause(true);show(+e.target.value).catch(fail)};
  $('views').onchange=()=>{
    const m=cameras[$('views').selectedIndex-1]?.c2w;
    if(m){yaw=Math.atan2(m[0][2],-m[1][2]);pitch=Math.asin(m[2][2]);}
    draw();
  };
  $('reset').onclick=()=>{yaw=.24;pitch=.29;distance=home;zoom=1;if($('lens'))$('lens').value='1';$('views').selectedIndex=0;draw()};
  canvas.onpointerdown=e=>canvas.setPointerCapture(e.pointerId);
  canvas.onpointermove=e=>{
    if(!canvas.hasPointerCapture(e.pointerId))return;
    $('views').selectedIndex=0;
    yaw-=e.movementX*.009;pitch=Math.max(-1.56,Math.min(1.56,pitch+e.movementY*.009));draw();
  };
  canvas.onwheel=e=>{
    $('views').selectedIndex=0;
    distance=Math.max(Math.min(radius*1.04,home*.4),Math.min(radius*8,distance*Math.exp(e.deltaY*.001)));
    draw();
  };
  window.onresize=()=>{
    const ratio=Math.min(2,devicePixelRatio);
    canvas.width=innerWidth*ratio;canvas.height=innerHeight*ratio;draw();
  };
  if(options.tree&&!options.manual){
    const picker=(id,label,pairs,update)=>{
      const el=document.createElement('select');el.id=id;el.setAttribute('aria-label',label);
      for(const [text,value] of pairs)el.add(new Option(text,value));
      el.onchange=()=>{update(+el.value);draw()};
      document.querySelector('aside').append(el);
    };
    picker('budget','Splat budget',[['Quality · 200k',200000],['Balanced · 100k',100000],['Mobile · 50k',50000],['Light · 25k',25000]],n=>budget=n);
    picker('lens','Lens magnification',[['1× lens',1],['2× lens',2],['4× lens',4]],n=>zoom=n);
    picker('eyes','Stereo preview',[['Mono',0],['Stereo',1]],n=>stereo=!!n);
    options.tree.onchange=()=>{if(!playing)draw()};
    options.tree.onerror=e=>{$('note').textContent='Using fallback geometry. '+e.message};
    if(options.worker&&navigator.xr&&await navigator.xr.isSessionSupported('immersive-vr').catch(()=>false)){
      const button=document.createElement('button');
      button.textContent='Enter VR';document.querySelector('aside').append(button);
      button.onclick=()=>enterVR().catch(e=>{xr?.end();fail(e)});
    }
  }
  async function enterVR(){
    const session=xr=await navigator.xr.requestSession('immersive-vr');
    let decoder,next,displayed=frame;
    session.addEventListener('end',()=>{
      decoder?.close();xr=null;gl.bindFramebuffer(gl.FRAMEBUFFER,null);show(displayed).catch(fail);
    });
    await gl.makeXRCompatible();
    const layer=new XRWebGLLayer(session,gl,{antialias:false,depth:false,stencil:false,framebufferScaleFactor:.75});
    session.updateRenderState({baseLayer:layer});
    const space=await session.requestReferenceSpace('local');
    if(xr!==session)return;
    decoder=options.worker(data=>next=data,e=>{fail(e);session.end()});
    let updated=-Infinity;
    instances=0;
    function present(now,data){
      if(xr!==session)return;
      const pose=data.getViewerPose(space);
      if(pose&&pose.views.length){
        const eyes=Array.from(pose.views,v=>xrEye(v,layer.getViewport(v),center,home));
        gl.bindFramebuffer(gl.FRAMEBUFFER,layer.framebuffer);
        // The animation and sorting run at the source rate. Reproject the same
        // sorted buffer for both eyes at every headset refresh.
        if(next){
          instances=next.sorted.length/16;
          gl.bufferData(gl.ARRAY_BUFFER,next.sorted,gl.DYNAMIC_DRAW);
          canvas.dataset.cut=JSON.stringify({...next.stats,eyes:eyes.length,xr:true});
          displayed=next.frame;next=null;
        }
        if(now-updated>=1000/fps){
          const target=playing&&Number.isFinite(updated)?(displayed+1)%frames:displayed;
          if(decoder.request(target,eyes,Math.min(budget,50000))){
            updated=Number.isFinite(updated)?now-(now-updated)%(1000/fps):now;
          }
        }
        render(eyes);
      }
      session.requestAnimationFrame(present);
    }
    session.requestAnimationFrame(present);
  }
  window.onresize();
  await show(0);
  if(options.manual)return show;
  $('note').textContent='Drag to orbit   ·   Scroll to zoom';
  async function tick(now){
    if(!xr && playing && now-last>=1000/fps){
      last=now-(now-last)%(1000/fps);
      try{await show((frame+1)%frames)}catch(e){fail(e)}
    }
    requestAnimationFrame(tick);
  }
  last=performance.now();
  requestAnimationFrame(tick);
  return async function refreshGeometry(){
    cache.clear();
    await show(requested);
  };
}
