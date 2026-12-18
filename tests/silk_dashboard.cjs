const puppeteer=require("puppeteer"),assert=require("node:assert/strict"),{pathToFileURL}=require('node:url');
(async()=>{
 const browser=await puppeteer.launch({headless:true});
 try {
   const page=await browser.newPage(),errors=[];
   page.on('pageerror',e=>errors.push(e.message));
   await page.setViewport({width:1496,height:950});
   await page.goto(pathToFileURL("Progress.html").href);
   const frame=await page.waitForFrame(f=>f.url().includes('/SilkPC/index.html'));
   const ready=()=>frame.waitForFunction(()=>[...document.images].every(i=>i.naturalWidth>0&&i.complete),{timeout:5000});
   await ready();
   await frame.waitForFunction(()=>document.querySelector('#film').readyState>=2,{timeout:8000});
   await page.screenshot({path:'outputs/SilkPC/dashboard.png'});
   await frame.click('#play');
   await frame.waitForFunction(()=>document.querySelector('#film').currentTime>0.15);
   await frame.click('#corner');
   assert.ok(await frame.$eval('#film',e=>e.paused&&Math.abs(e.currentTime-5)<.01&&e.videoWidth===1500&&e.videoHeight===824));
   await frame.select('#speed','.5');
   assert.equal(await frame.$eval('#film',e=>e.playbackRate),.5);
   await frame.click('#worst');
   assert.ok(await frame.$eval('#film',e=>e.paused&&e.currentTime!==5.002));
   await frame.click('#chart');
   assert.ok(await frame.$eval('#film',e=>Math.abs(e.currentTime-5)<.05));
   for(const key of await frame.$$eval('#pose option',opts=>opts.map(o=>o.value))){
     await frame.select('#pose',key);await ready();
     if(!key.startsWith('W')){
       await frame.click('#ref');await ready();
       assert.ok((await frame.$eval('#old',e=>e.src)).endsWith('ref'+key.replace('R','')+'.png'));
       await frame.click('#ref');await ready();
     }
   }
   for(const [id,n] of [['before',100],['both',50],['after',0]]){
     await frame.click('#'+id);assert.equal(await frame.$eval('#compare',e=>e.style.getPropertyValue('--split')),n+'%');
   }
   assert.equal(await frame.$$eval('#isolated tr',e=>e.length),3);
   assert.equal(await frame.$$eval('#route tr',e=>e.length),12);
   assert.equal(await frame.evaluate(()=>/NaN|undefined/.test(document.body.innerText)),false);
   await page.goto(pathToFileURL('outputs/SilkPC/index.html').href);
   await page.setViewport({width:390,height:844});
   assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
   assert.deepEqual(errors,[]);
   console.log('Silk dashboard passed');
 }finally{await browser.close()}
})().catch(e=>{console.error(e);process.exit(1)})


