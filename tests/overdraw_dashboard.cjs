const puppeteer=require("puppeteer"),assert=require("node:assert/strict"),{pathToFileURL}=require('node:url');
(async()=>{
 const browser=await puppeteer.launch({headless:true});
 try {
   const page=await browser.newPage(),errors=[];
   page.on('pageerror',e=>errors.push(e.message));
   await page.setViewport({width:1496,height:950});
   await page.goto(pathToFileURL("Progress.html").href);
   const frame=await page.waitForFrame(f=>f.url().includes('/Overdraw/index.html'));
   const ready=()=>frame.waitForFunction(()=>[...document.images].every(i=>i.naturalWidth>0&&i.complete));
   await ready();
   await page.screenshot({path:'outputs/Overdraw/dashboard.png'});
   const click=async selector=>{await frame.click(selector); await ready()};
   for(const scene of ['haus','church']){
     await click('#'+scene);
     for(let i=1;i<=4;i++){
       await click('#views button:nth-child('+i+')');
       assert.equal(await frame.$$eval('img',e=>e.length),3);
       await click('#zoom');await click('#pictures img');
     }
   }
   assert.equal(await frame.$$eval('#results tr',e=>e.length),25);
   assert.equal(await frame.evaluate(()=>document.body.innerText.includes('NaN')),false);
   await page.goto(pathToFileURL("outputs/Overdraw/index.html").href);
   await page.setViewport({width:390,height:844});
   assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
   assert.deepEqual(errors,[]);
   console.log('Overdraw report passed');
 }finally{await browser.close()}
})().catch(e=>{console.error(e);process.exit(1)})
