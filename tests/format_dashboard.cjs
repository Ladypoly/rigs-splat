const puppeteer=require('puppeteer'),assert=require('node:assert/strict');
const {pathToFileURL}=require('node:url');
(async()=>{
 const browser=await puppeteer.launch({headless:true,args:['--enable-unsafe-swiftshader']});
 try{
   const page=await browser.newPage(),errors=[];
   page.on('pageerror',e=>errors.push(e.message));
   await page.setViewport({width:1496,height:950});
   await page.goto(pathToFileURL('Progress.html').href);
   const frame=await page.waitForFrame(f=>f.url().endsWith('/Formats/index.html'));
   const ready=()=>frame.waitForFunction(()=>[...document.images].every(i=>i.naturalWidth===576&&i.complete));
   await ready();
   assert.equal(await frame.$eval('#scene',e=>e.value),'haus');
   await page.screenshot({path:'outputs/Formats/dashboard.png'});
   const tags=await frame.$$eval('#scene option',els=>els.map(e=>e.value));
   assert.equal(tags.length,20);
   for(const id of tags){await frame.select('#scene',id);await ready()}
   for(const mode of ['PLY / test encoding','Left / right eye','D3D11 / Vulkan','Mobile / desktop']){
      await frame.select('#mode',mode);await ready()
   }
   await frame.select('#view','2');await ready();
   await page.setViewport({width:390,height:844});await ready();
   assert(await frame.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
   assert.deepEqual(errors,[]);
   console.log('20 inputs and 4 comparison modes verified');
 }finally{await browser.close()}
})().catch(err=>{console.error(err);process.exit(1)})
