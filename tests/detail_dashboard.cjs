const puppeteer=require("puppeteer"),assert=require("node:assert/strict"),{pathToFileURL}=require('node:url');
(async()=>{
 const browser=await puppeteer.launch({headless:true});
 try {
   const page=await browser.newPage(),errors=[];
   page.on('pageerror',e=>errors.push(e.message));
   await page.setViewport({width:1496,height:950});
   await page.goto(pathToFileURL("Progress.html").href);
   const frame=await page.waitForFrame(f=>f.url().includes('/DetailPC/index.html'));
   const ready=()=>frame.waitForFunction(()=>[...document.images].every(i=>i.naturalWidth>0&&i.complete),{timeout:5000});
   await ready();
   await page.screenshot({path:'outputs/DetailPC/dashboard.png'});
   for(const key of await frame.$$eval('#view option',options=>options.map(o=>o.value))){
     await frame.select('#view',key); await ready();
     const refs=await frame.$eval('#ref',e=>!e.disabled);
     assert.equal(refs,!key.startsWith('W'));
     if(refs){
       await frame.click('#ref');await ready();
       assert.ok((await frame.$eval('#original',e=>e.src)).endsWith('ref'+key.replace('R','')+'.png'));
       await frame.click('#ref');await ready();
     }
   }
   for(const [id,n] of [['before',100],['middle',50],['after',0]]){
     await frame.click('#'+id);
     assert.equal(await frame.$eval('#viewport',e=>e.style.getPropertyValue('--part')),n+'%');
   }
   assert.equal(await frame.$$eval('#results tr',e=>e.length),7);
   assert.equal(await frame.evaluate(()=>/NaN|undefined/.test(document.body.innerText)),false);
   await frame.$eval('#split',el=>{el.value='28';el.dispatchEvent(new Event('input'))});
   assert.equal(await frame.$eval('#viewport',el=>el.style.getPropertyValue('--part')),'28%');
   await page.goto(pathToFileURL("outputs/DetailPC/index.html").href);
   await page.setViewport({width:390,height:844});
   assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
   assert.deepEqual(errors,[]);
   console.log('DetailPC dashboard passed');
 }finally{await browser.close()}
})().catch(e=>{console.error(e);process.exit(1)})
