// Compare the standard browser shader with Gracia at the first held-out camera pose.
const fs=require('node:fs'),puppeteer=require('puppeteer'),esbuild=require('esbuild');
const assert=require('node:assert/strict');
const out='outputs/Progressive/';
(async()=>{
  const rig=JSON.parse(fs.readFileSync('outputs/TreeDetail/heldout/rig.json'));
  const browser=await puppeteer.launch({headless:true,args:['--enable-unsafe-swiftshader']});
  try{
    const page=await browser.newPage();
    await page.setViewport({width:rig.width,height:rig.height,deviceScaleFactor:1});
    await page.setContent(fs.readFileSync('web/index.html','utf8').replace('<script src="bundle.js"></script>',
      '<style>body{background:black}body>:not(canvas){display:none!important}</style>'));
    const result=esbuild.buildSync({stdin:{resolveDir:process.cwd(),contents:
      "import {openRigs} from './web/rigs.mjs';import {play} from './web/display.js';window.run=async(bytes,rig)=>{const src=Uint8Array.from(atob(bytes),c=>c.charCodeAt(0));const d=await openRigs((a,n)=>src.subarray(a,a+n));const clip={...d.clip,width:rig.width,height:rig.height,cameras:rig.cameras};await play(clip,'RIGS',d.frame);document.querySelector('#toggle').click();const view=document.querySelector('#views');view.selectedIndex=1;view.onchange();return document.querySelector('#clock').textContent}"},
      bundle:true,write:false});
    await page.addScriptTag({content:result.outputFiles[0].text});
    const clock=await page.evaluate((data,r)=>window.run(data,r),fs.readFileSync(out+'Tree.rigs','base64'),rig);
    assert.equal(clock,'1 / 72');
    await page.screenshot({path:out+'Tree/browser.png'});
    console.log('Tree held-out browser render ready');
  }finally{await browser.close()}
})().catch(err=>{console.error(err);process.exitCode=1});
