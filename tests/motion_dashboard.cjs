const puppeteer=require("puppeteer"),assert=require("node:assert/strict"),{pathToFileURL}=require('node:url');
(async()=>{
 const browser=await puppeteer.launch({headless:true});
 try {
   const page=await browser.newPage(),errors=[];
   page.on('pageerror',e=>errors.push(e.message));
   await page.setViewport({width:1496,height:950});
   await page.goto(pathToFileURL("Progress.html").href);
   const frame=await page.waitForFrame(f=>f.url().includes('/Motion/index.html'));
   const ready=()=>frame.waitForFunction(()=>[...document.images].every(i=>i.naturalWidth>0&&i.complete));
   await ready();
   await page.screenshot({path:'outputs/Motion/dashboard.png'});
   for(let i=0;i<27;i++){
     await frame.evaluate(i=>{
       for(const [id,value] of Object.entries({mode:i%4,view:i%3,budget:i%3,camera:Math.floor(i/3)%3,pixels:Math.floor(i/9)}))document.getElementById(id).selectedIndex=value;
       document.getElementById("frame").value=1+i;document.getElementById("workload").selectedIndex=i%15;preview();paint();stills();detailView();
     },i);
     await ready();
   }
   assert.equal(await frame.$$eval('#timings tr',e=>e.length),5);
   assert.equal(await frame.$$eval('#detailTable tr',e=>e.length),7);
   assert.equal(await frame.$$eval('#workTable tr',e=>e.length),16);
   assert.equal(await frame.evaluate(()=>document.body.innerText.includes('NaN')),false);
   assert.deepEqual(errors,[]);
   console.log('Motion report passed');
 }finally{await browser.close()}
})().catch(e=>{console.error(e);process.exit(1)})
