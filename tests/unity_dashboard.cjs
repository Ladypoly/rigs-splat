const puppeteer=require('puppeteer'),assert=require('node:assert/strict');
const {pathToFileURL}=require('node:url');
(async()=>{
 const browser=await puppeteer.launch({headless:true,args:['--enable-unsafe-swiftshader']});
 try{
   const page=await browser.newPage(),errors=[];
   page.on('pageerror',e=>errors.push(e.message));
   await page.setViewport({width:1496,height:950});
   await page.goto(pathToFileURL('Progress.html').href);
   const frame=await page.waitForFrame(f=>f.url().endsWith('/UnityV6/native.html'));
   const ready=n=>frame.waitForFunction(n=>[...document.images].slice(0,n).every(i=>i.naturalWidth>=576&&i.complete),{},n);
   await ready(2);
   await page.screenshot({path:'outputs/UnityV6/dashboard.png'});
   await frame.select('#api','Direct3D11');await ready(2);
   await frame.click('#tabs button:nth-child(2)');
   await frame.select('#mode','quality');
   await frame.select('#lens','4');await frame.select('#view','2');
   await ready(3);
   assert((await frame.$eval('img',e=>e.src)).endsWith('/quality/4_32_2.png'));
   await frame.click('#play');
   await frame.waitForFunction(()=>document.getElementById('frame').value!=='5');
   await frame.click('#tabs button:nth-child(3)');await ready(2);
   assert((await frame.$eval('img',e=>e.naturalWidth))===960);
   assert.deepEqual(errors,[]);
   console.log('Progress dashboard, stereo API picker, comparison and standalone captures OK');
 }finally{await browser.close()}
})().catch(err=>{console.error(err);process.exitCode=1});
