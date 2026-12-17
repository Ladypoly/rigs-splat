const puppeteer=require("puppeteer"),assert=require("node:assert/strict"),{pathToFileURL}=require('node:url');
(async()=>{
 const browser=await puppeteer.launch({headless:true,args:['--enable-unsafe-swiftshader']});
 try{
   const page=await browser.newPage(),errors=[];
   page.on('pageerror',e=>errors.push(e.message));
   await page.setViewport({width:1496,height:950});
   await page.goto(pathToFileURL('Progress.html').href);
   const frame=await page.waitForFrame(f=>f.url().includes('/Adaptive/index.html'));
   const ready=()=>frame.waitForFunction(()=>[...document.images].every(i=>i.naturalWidth===576&&i.complete));
   await ready();
   await page.screenshot({path:'outputs/Adaptive/dashboard.png'});
   assert.equal(await frame.$$eval('#links tr',e=>e.length),5);
   for(let i=0;i<4;i++)for(let m=0;m<3;m++)for(let c=0;c<3;c++){
     await frame.evaluate((v,m,c)=>{document.querySelector('#view').selectedIndex=v;document.querySelector('#mode').selectedIndex=m;document.querySelector('#crop').selectedIndex=c;paint()},i,m,c);
     await ready();
     assert(!await frame.evaluate(()=>document.body.innerText.includes('NaN')))
   }
   await page.setViewport({width:390,height:844});await ready();
   assert(await frame.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
   assert.deepEqual(errors,[]);
   console.log('Verified 36 views, 5 network rows and mobile layout');
 }finally{await browser.close()}
})().catch(err=>{console.error(err);process.exit(1)})
