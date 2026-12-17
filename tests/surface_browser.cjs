// Compare identical cameras using the same WebGL code as the delivered player.
const puppeteer=require('puppeteer'),esbuild=require('esbuild'),fs=require('node:fs');
const {pathToFileURL}=require('node:url');
const assert=require('node:assert/strict');
const out='outputs/SurfaceStudy/',read=p=>JSON.parse(fs.readFileSync(out+p));
const v5=process.argv.includes('--v5'),detail=v5||process.argv.includes('--detail'),temporal=process.argv.includes('--temporal')||detail;
const target=v5?'outputs/V5/':detail?'outputs/Detail/':temporal?'outputs/Temporal/':out;
const rig=read('test/1/rig.json'),info=read('info.json');
const js=esbuild.buildSync({stdin:{resolveDir:process.cwd(),contents:
  "import {openRigs} from './web/rigs.mjs';import {play} from './web/display.js';window.run=async(bytes,rig)=>{const src=Uint8Array.from(atob(bytes),c=>c.charCodeAt(0));const d=await openRigs((a,n)=>src.subarray(a,a+n));const clip={...d.clip,width:rig.width,height:rig.height,cameras:rig.cameras};window.seekTo=await play(clip,'RIGS',d.frame,{manual:true,compareGloss:d.version===3});return d.version}"},
  bundle:true,write:false}).outputFiles[0].text;

async function render(browser,version,variant='v'+version){
  const page=await browser.newPage();
  page.setDefaultTimeout(40000);
  await page.setViewport({width:rig.width,height:rig.height,deviceScaleFactor:1});
  await page.setContent(fs.readFileSync('web/index.html','utf8').replace('<script src="bundle.js"></script>',
      '<style>body{background:black}body>:not(canvas){display:none!important}</style>'));
  await page.addScriptTag({content:js});
  const file=v5&&variant==='v4'?'outputs/Detail/protected-32.rigs':detail&&variant!=='v4'?target+variant+'.rigs':version===4?'outputs/Temporal/Perch-v4.rigs':version===2?'outputs/Progressive/Perch.rigs':out+'Perch-200k.rigs';
  assert.equal(await page.evaluate((data,r)=>window.run(data,r),fs.readFileSync(file,'base64'),rig),version);
  for(const i of info.test){
    for(let j=0;j<3;j++){
      await page.evaluate(async(i,j)=>{
        document.querySelector('#views').selectedIndex=j+1;
        await window.seekTo(i);
      },i,j);
      const capture=await page.screenshot();
      const snapshot=target+variant+'/'+i+'_'+j+'.png';
      if(process.env.RIGS_COMPARE_ONLY==='1'){
        assert(Buffer.from(capture).equals(fs.readFileSync(snapshot)),snapshot+' changed');
      }else fs.writeFileSync(snapshot,capture);
      if(version===3&&!temporal){
        await page.evaluate(()=>document.querySelector('#reflection').click());
        await page.screenshot({path:out+'fixed/'+i+'_'+j+'.png'});
        await page.evaluate(()=>document.querySelector('#reflection').click());
      }
    }
    console.log(variant,i);
  }
  await page.close();
}

async function interactive(browser){
  const page=await browser.newPage();
  await page.setViewport({width:1200,height:840});
  page.on('console',e=>{if(e.type()==='error')console.error(e.text())});
  page.on('pageerror',e=>console.error(e.message));
  await page.goto(pathToFileURL(v5?target+'fit-36.html':detail?target+'protected-32.html':temporal?target+'Perch-v4.html':out+'Perch-200k.html').href);
  await page.waitForFunction(()=>document.body.dataset.level==='4',{timeout:45000});
  assert((await page.$eval('#stat',el=>el.textContent)).startsWith('200,000 splats'));
  await page.click('#toggle');
  await page.$eval('#seek',el=>{el.value=36;el.dispatchEvent(new Event('input'))});
  await page.waitForFunction(()=>document.querySelector('#clock').textContent==='37 / 72');
  await page.screenshot({path:target+'interactive.png'});
  if(temporal){
    assert.equal(await page.$('#reflection'),null);
    await page.close();
    console.log('Offline playback with built-in reflections OK');
    return;
  }
  await page.click('#reflection');
  assert.equal(await page.$eval('#reflection',el=>el.textContent),'Reflections off');
  await page.click('#reflection');
  await page.close();
  console.log('Offline and on/off OK');
}

(async()=>{
 const variants=process.argv.slice(3).length?process.argv.slice(3):v5?['v4','fit-8','fit-20','fit-36']:['protected-32','Adaptive','initial','v4'];
 for(const key of detail?variants:temporal?['v3','v4']:['v2','v3','fixed'])fs.mkdirSync(target+key,{recursive:true});
 const browser=await puppeteer.launch({headless:true,args:['--enable-unsafe-swiftshader']});
 try{
   await interactive(browser);
   if(detail){
     for(const key of variants)await render(browser,v5&&key!=='v4'?5:4,key);
     return;
   }
   await render(browser,3);
   await render(browser,temporal?4:2);
 }finally{await browser.close()}
})().catch(err=>{console.error(err);process.exitCode=1});
