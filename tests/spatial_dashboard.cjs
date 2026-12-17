const puppeteer=require('puppeteer'),assert=require('node:assert/strict');
const {pathToFileURL}=require('node:url');
(async()=>{
 const browser=await puppeteer.launch({headless:true,args:['--enable-unsafe-swiftshader']});
 try{
   const page=await browser.newPage(),errors=[];
   page.on('pageerror',e=>errors.push(e.message));
   await page.setViewport({width:1496,height:950});
   await page.goto(pathToFileURL('Progress.html').href);
   const frame=await page.waitForFrame(f=>f.url().includes('/Spatial/index.html'));
   const ready=()=>frame.waitForFunction(()=>[...document.images].every(i=>i.naturalWidth===576&&i.complete));
   await ready();
   await page.screenshot({path:'outputs/Spatial/dashboard.png'});
   const devices=await frame.$$eval('#device option',els=>els.map(e=>e.value));
   assert.equal(devices.length,4)
   for(const id of devices){
     await frame.select('#device',id);
     for(const mode of [0,1,2,3]){
       for(let i=0;i<(mode===2?1:4);i++){
          await frame.evaluate((v,m)=>{document.querySelector('#view').selectedIndex=v;document.querySelector('#mode').selectedIndex=m;paint()},i,mode);
          await ready();
          assert(!await frame.evaluate(()=>document.body.innerText.includes('NaN')))
       }
     }
   }
   await page.setViewport({width:390,height:844});await ready();
   assert(await frame.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
   assert.deepEqual(errors,[]);
   console.log('Verified all 52 combinations, including first draw and return, plus mobile width');
 }finally{await browser.close()}
})().catch(err=>{console.error(err);process.exit(1)})
