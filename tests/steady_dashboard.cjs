const puppeteer=require("puppeteer"),assert=require("node:assert/strict"),{pathToFileURL}=require('node:url');
(async()=>{
 const browser=await puppeteer.launch({headless:true});
 try {
   const page=await browser.newPage(),errors=[];
   page.on('pageerror',e=>errors.push(e.message));
   await page.setViewport({width:1496,height:950});
   await page.goto(pathToFileURL("Progress.html").href);
   const frame=await page.waitForFrame(f=>f.url().includes('/Steady/index.html'));
   const ready=()=>frame.waitForFunction(()=>[...document.images].every(i=>i.naturalWidth>0&&i.complete));
   await ready();
   await page.screenshot({path:'outputs/Steady/dashboard.png'});
   for(const name of ['Stable','D20','Stages','Crisp','Nested']){
     await frame.select('#choice',name);
     await ready();
     assert.ok((await frame.$eval('#candidate',el=>el.src)).endsWith(name+'-1.png'));
     assert.equal(await frame.evaluate(()=>document.body.innerText.includes('NaN')),false);
   }
   await frame.click('#ref');
   for(const n of ['-1','11','431','1007','1583']){
     await frame.select('#view',n); await ready();
     assert.ok((await frame.$eval('#original',el=>el.src)).endsWith('ref'+n+'.png'));
   }
   assert.equal(await frame.$$eval('#results tr',e=>e.length),12);
   assert.ok(await frame.evaluate(()=>['map0','map1','route'].every(id=>document.getElementById(id).getContext('2d').getImageData(0,0,1000,250).data.some(v=>v>0))));
   await frame.$eval('#split',el=>{el.value='28';el.dispatchEvent(new Event('input'))});
   assert.equal(await frame.$eval('#viewport',el=>el.style.getPropertyValue('--part')),'28%');
   await page.goto(pathToFileURL("outputs/Steady/index.html").href);
   await page.setViewport({width:390,height:844});
   assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
   assert.deepEqual(errors,[]);
   console.log('Steady dashboard passed');
 }finally{await browser.close()}
})().catch(e=>{console.error(e);process.exit(1)})
