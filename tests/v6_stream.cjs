// PC only. Exercise the actual range server, XR worker, per-eye projections and WebGL.
const fs=require('node:fs'),puppeteer=require('puppeteer'),assert=require('node:assert/strict');
const {spawn}=require('node:child_process'),{once}=require('node:events'),{pathToFileURL}=require('node:url');
const out='outputs/V6/',file=out+'Perch-v6.rigs';
const bytes=fs.readFileSync(file),end=12+bytes.readUInt32LE(4),meta=JSON.parse(bytes.subarray(12,end));
const first=end+meta.sizes.slice(0,7+2*meta.frames+Number(!!meta.hierarchy.mobile)).reduce((a,b)=>a+b,0);
function mock(){
  const gl=WebGL2RenderingContext.prototype,draw=gl.drawArraysInstanced,upload=gl.bufferData;
  let inXR=false,cb=null,passes,uploads=0;
  window.pairs=[];
  gl.drawArraysInstanced=function(...args){
    if(inXR)passes.push(args[3]);
    return draw.apply(this,args);
  };
  gl.bufferData=function(...args){
    if(inXR)uploads++;
    return upload.apply(this,args);
  };
  gl.makeXRCompatible=async()=>{};
  window.XRWebGLLayer=class{
    framebuffer=null;
    getViewport(v){return {width:480,height:480,x:v.eye==='left'?0:480,y:0}}
  };
  const views=[-1,1].map(s=>({eye:s<0?'left':'right',
    transform:{matrix:[1,0,0,0,0,1,0,0,0,0,1,0,s*.032,0,0,1]},
    projectionMatrix:[1.2,0,0,0,0,1.2,0,0,-s*.05,.01,-1,-1,0,0,-.2,0]}));
  const session=new EventTarget();
  session.requestReferenceSpace=async()=>({});
  session.updateRenderState=()=>{};
  session.end=()=>{cancelAnimationFrame(cb);session.dispatchEvent(new Event('end'))};
  session.requestAnimationFrame=fn=>cb=requestAnimationFrame(now=>{
    passes=[];uploads=0;inXR=true;
    fn(now,{getViewerPose:()=>({views})});
    inXR=false;
    if(passes[0]){
      const gl=document.querySelector('canvas').getContext('webgl2');
      if(!window.pairs.length){
        const left=new Uint8Array(480*480*4),right=left.slice();
        gl.readPixels(0,0,480,480,gl.RGBA,gl.UNSIGNED_BYTE,left);
        gl.readPixels(480,0,480,480,gl.RGBA,gl.UNSIGNED_BYTE,right);
        window.disparity=left.filter((v,k)=>v!==right[k]).length;
        window.glError=gl.getError();
      }
      window.pairs.push({passes,uploads});
    }
  });
  window.session=session;
  Object.defineProperty(navigator,'xr',{value:{isSessionSupported:async()=>true,requestSession:async()=>session}});
}
(async()=>{
  const browser=await puppeteer.launch({headless:true,args:['--enable-unsafe-swiftshader']});
  const proc=spawn('python',['research/viewer.py',file,'--port','8838'],{windowsHide:true,stdio:['ignore','pipe','ignore']});
  try{
    await once(proc.stdout,'data');
    for(const local of [false,true]){
      const page=await browser.newPage(),errors=[],ranges=[];
      page.on('pageerror',e=>{errors.push(e.message);console.error(e.message)});
      page.on('response',r=>{if(r.status()===206)ranges.push(+r.headers()['content-range'].split(/[ -]/)[1])});
      await page.evaluateOnNewDocument(mock);
      await page.setViewport({width:960,height:480});
      await page.goto(local?pathToFileURL(out+'Perch-v6.html').href:'http://127.0.0.1:8838/');
      await page.waitForFunction(()=>document.body.dataset.level==='4');
      await page.click('#toggle');
      await page.select('#budget','50000');
      await page.select('#eyes','1');
      const cut=()=>page.$eval('canvas',c=>JSON.parse(c.dataset.cut));
      const mobile=await cut();
      assert.equal(mobile.eyes,2);assert(mobile.used<=50000);
      await page.screenshot({path:out+'stereo.png'});
      await page.select('#eyes','0');await page.select('#budget','200000');
      await page.select('#lens','4');
      await page.waitForFunction(()=>{const s=JSON.parse(document.querySelector('canvas').dataset.cut);return s.refined>0&&!s.waiting});
      const close=await cut();
      assert(close.used<=200000&&!close.failed);
      if(!local){
        const pages=ranges.filter(s=>s>=first);
        assert.equal(new Set(pages).size,close.pages);
        assert(pages.length<196&&pages.length>0);
      }
      await page.click('#toggle');
      await page.evaluate(()=>[...document.querySelectorAll('button')].find(x=>x.textContent==='Enter VR').click());
      await page.waitForFunction(()=>window.pairs.length>=8&&window.pairs.filter(p=>p.uploads).length>=3);
      const xr=await page.evaluate(()=>{window.session.end();return {frames:pairs,diff:window.disparity,error:window.glError}});
      assert(xr.diff>500&&xr.error===0);
      for(const row of xr.frames){
        assert(row.passes.length===2&&row.passes[0]===row.passes[1]&&row.passes[0]<=50000);
        assert(row.uploads<=1);
      }
      assert(xr.frames.filter(r=>r.uploads).length>=1);
      assert.deepEqual(errors,[]);
      console.log(local?'offline':'range',close.pages,'pages',xr.frames.length,'stereo pairs',xr.diff,'different channels');
      await page.close();
    }
  }finally{proc.kill();await browser.close()}
})().catch(e=>{console.error(e);process.exitCode=1});
