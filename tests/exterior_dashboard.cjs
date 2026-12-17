const puppeteer=require("puppeteer"),assert=require("node:assert/strict"),{pathToFileURL}=require('node:url');
(async()=>{
 const browser=await puppeteer.launch({headless:true});
 try {
   const page=await browser.newPage(),errors=[];
   page.on('pageerror',e=>errors.push(e.message));
   await page.setViewport({width:1496,height:950});
   await page.goto(pathToFileURL("Progress.html").href);
   const frame=await page.waitForFrame(f=>f.url().includes('/Overdraw/exterior.html'));
   const ready=()=>frame.waitForFunction(()=>[...document.images].every(i=>i.naturalWidth>0&&i.complete));
   await ready();
   await page.screenshot({path:'outputs/Overdraw/exterior-dashboard.png'});
   const click=async selector=>{await frame.click(selector); await ready()};
   for(const name of ['Near','Indexed','Unscaled','ref']){
     await click('[data-mode="'+name+'"]');
     assert.ok((await frame.$eval('#tower',el=>el.src)).endsWith('tower-'+name+'.png'));
   }
   assert.equal(await frame.$$eval('#results tr',e=>e.length),9);
   assert.equal(await frame.evaluate(()=>document.body.innerText.includes('NaN')),false);
   await page.goto(pathToFileURL("outputs/Overdraw/exterior.html").href);
   await page.setViewport({width:390,height:844});
   assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
   assert.deepEqual(errors,[]);
   console.log('Exterior report passed');
 }finally{await browser.close()}
})().catch(e=>{console.error(e);process.exit(1)})
