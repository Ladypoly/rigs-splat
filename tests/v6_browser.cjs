// Capture the delivered WebGL path at matching Cycles intrinsics, measuring actual submissions.
const fs=require('node:fs'),assert=require('node:assert/strict'),puppeteer=require('puppeteer'),esbuild=require('esbuild');
const root='outputs/V6/',study='outputs/SurfaceStudy/',read=p=>JSON.parse(fs.readFileSync(p));
const poses=read(study+'info.json').test;
const rigs=['wide','mid','close'].map(k=>read((k==='wide'?study+'test':root+k)+'/1/rig.json'));
const script=esbuild.buildSync({stdin:{resolveDir:process.cwd(),contents:`
import {openRigs} from './web/rigs.mjs';
import {play} from './web/display.js';
window.setupTake=async(bytes,rigs,budget)=>{
  const src=Uint8Array.from(atob(bytes),c=>c.charCodeAt(0));
  const d=await openRigs((a,n)=>src.subarray(a,a+n));
  const clip={...d.clip,width:576,height:576,cameras:rigs.flatMap(r=>r.cameras)};
  const canvas=document.querySelector('canvas'),gl=canvas.getContext('webgl2');
  const draw=gl.drawArraysInstanced.bind(gl);let actual;
  gl.drawArraysInstanced=(...args)=>{actual=args[3];draw(...args)};
  const seek=await play(clip,'RIGS',d.frame,{manual:true,compareGloss:false,budget});
  const image=document.createElement('canvas');image.width=image.height=576;
  const ctx=image.getContext('2d',{alpha:false});
  window.capture=async(i,j)=>{
    document.getElementById('views').selectedIndex=j+1;
    await seek(i);
    if(d.tree&&JSON.parse(canvas.dataset.cut).waiting){await d.tree.settle();await seek(i)}
    if(gl.getError()!==gl.NO_ERROR)throw Error('WebGL draw failed');
    ctx.fillStyle='black';ctx.fillRect(0,0,576,576);ctx.drawImage(canvas,0,0);
    return {actual,...JSON.parse(canvas.dataset.cut||'{}'),png:image.toDataURL().split(',')[1]};
  };
}`},bundle:true,write:false}).outputFiles[0].text;
(async()=>{
 const browser=await puppeteer.launch({headless:true,args:['--enable-unsafe-swiftshader']});
 try{
  for(const name of process.argv.slice(2)){
    const page=await browser.newPage(),budget=name==='mobile'?50000:200000;
    await page.setViewport({width:576,height:576,deviceScaleFactor:1});
    await page.setContent(fs.readFileSync('web/index.html','utf8').replace('<script src="bundle.js"></script>',''));
    await page.addScriptTag({content:script});
    const input=name==='v5'?'outputs/V5/fit-36.rigs':root+'Perch-v6.rigs';
    await page.evaluate((...a)=>window.setupTake(...a),fs.readFileSync(input,'base64'),rigs,budget);
    for(const [z,key] of ['wide','mid','close'].entries()){
      const dir=root+key+'/'+name;
      fs.mkdirSync(dir,{recursive:true});
      const data=[];
      for(const i of poses)for(let j=0;j<3;j++){
        const {png,...stats}=await page.evaluate((i,j)=>window.capture(i,j),i,j+3*z);
        assert(stats.actual>0&&stats.actual<=budget);
        if(name!=='v5')assert(stats.actual===stats.used&&!stats.waiting&&!stats.failed);
        data.push({i,j,...stats});
        fs.writeFileSync(dir+'/'+i+'_'+j+'.png',Buffer.from(png,'base64'));
      }
      fs.writeFileSync(dir+'/counts.json',JSON.stringify(data,null,2));
      console.log(key,name,Math.max(...data.map(x=>x.actual)),data.reduce((a,x)=>a+(x.refined||0),0));
    }
    await page.close();
  }
 }finally{await browser.close()}
})().catch(e=>{console.error(e);process.exitCode=1});
