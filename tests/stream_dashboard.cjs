const puppeteer=require('puppeteer'),assert=require('node:assert/strict');
const {pathToFileURL}=require('node:url');
(async()=>{
 const browser=await puppeteer.launch({headless:true,args:['--enable-unsafe-swiftshader']});
 try{
   const page=await browser.newPage(),errors=[];
   page.on('pageerror',e=>errors.push(e.message));
   await page.setViewport({width:1496,height:950});
   await page.goto(pathToFileURL('Progress.html').href);
   const frame=await page.waitForFrame(f=>f.url().includes('/UnityStream/index.html'));
   const ready=()=>frame.waitForFunction(()=>[...document.images].every(i=>i.naturalWidth===576&&i.complete));
   await ready();
   await page.screenshot({path:'outputs/UnityStream/dashboard.png'});
   await frame.select('#mode','First / settled');await ready();
   assert.equal(await frame.$eval('#l',e=>e.getAttribute('src')),'first.png');
   await frame.select('#mode','Blender / streamed');await ready();
   await frame.select('#profile','mobile');await frame.select('#z','2');await ready();
   await frame.click('#play');await frame.waitForFunction(()=>document.querySelector('#pose').value!=='32');
   await frame.click('#play');await ready();
   await page.setViewport({width:390,height:844});await ready();
   assert(await frame.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
   assert.deepEqual(errors,[]);
   console.log('Streaming dashboard OK');
 }finally{await browser.close()}
})().catch(err=>{console.error(err);process.exit(1)})
