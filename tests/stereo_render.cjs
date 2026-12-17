// Render the encoded videos against identical Blender cameras withheld from the pilot.
const puppeteer=require('puppeteer'),esbuild=require('esbuild'),fs=require('node:fs')
const assert=require('node:assert/strict')
const root='outputs/Stereo/'
const rig=JSON.parse(fs.readFileSync(root+'evaluation.json'))
const js=esbuild.buildSync({stdin:{resolveDir:process.cwd(),contents:
  "import {openRigs} from './web/rigs.mjs';import {play} from './web/display.js';window.run=async(bytes,rig)=>{const src=Uint8Array.from(atob(bytes),c=>c.charCodeAt(0));const d=await openRigs((a,n)=>src.subarray(a,a+n));const clip={...d.clip,width:rig.width,height:rig.height,cameras:rig.cameras};window.seekTo=await play(clip,'RIGS',d.frame,{manual:true,compareGloss:false});return [d.version,d.clip.frames,d.clip.count]}"},
  bundle:true,write:false}).outputFiles[0].text
async function render(browser,key) {
  const page=await browser.newPage()
  const errors=[]
  page.on('pageerror',e=>errors.push(e.message))
  await page.setViewport({width:rig.width,height:rig.height,deviceScaleFactor:1})
  await page.setContent(fs.readFileSync('web/index.html','utf8').replace('<script src="bundle.js"></script>',
      '<style>body{background:black}body>:not(canvas){display:none!important}</style>'))
  await page.addScriptTag({content:js})
  const file=key==='pilot'?'outputs/CameraPilot/pilot.rigs':root+(['fine','wide','branch'].includes(key)?key+'/tracked-36':key)+'.rigs'
  const result=await page.evaluate((data,r)=>window.run(data,r),fs.readFileSync(file,'base64'),rig)
  assert.deepEqual(result,[5,6,key.startsWith('tracked')||['fine','wide','branch'].includes(key)?200000:20000])
  fs.mkdirSync(root+key,{recursive:true})
  for(let i=0;i<6;i++) {
    for(let j=0;j<rig.cameras.length;j++){
      await page.evaluate(async(i,j)=>{
        document.querySelector('#views').selectedIndex=j+1
        await window.seekTo(i)
      },i,j)
      await page.screenshot({path:root+key+'/'+i+'_'+j+'.png'})
    }
    console.log(key,i+1,'of 6')
  }
  assert.deepEqual(errors,[])
  await page.close()
}
;(async()=>{
 const browser=await puppeteer.launch({headless:true,args:['--enable-unsafe-swiftshader']})
 try {
  for(const key of process.argv.length>2?process.argv.slice(2):['tracked-36','pilot','control-36','tracked-0'])await render(browser,key)
 }finally{await browser.close()}
})().catch(err=>{console.error(err);process.exitCode=1})
