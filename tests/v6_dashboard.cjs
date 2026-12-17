const puppeteer=require('puppeteer'),assert=require('node:assert/strict');
const {pathToFileURL}=require('node:url');
(async()=>{
 const browser=await puppeteer.launch({headless:true,args:['--enable-unsafe-swiftshader']});
 try{
   const page=await browser.newPage(),errors=[];
   page.on('pageerror',e=>errors.push(e.message));
   await page.setViewport({width:1496,height:950});
   await page.goto(pathToFileURL('Progress.html').href);
   const frame=await page.waitForFrame(f=>f.url().endsWith('/V6/index.html'));
   const ready=()=>frame.waitForFunction(()=>document.images.length===3&&[...document.images].every(i=>i.naturalWidth===576&&i.complete));
   await ready();
   await page.screenshot({path:'outputs/V6/dashboard.png'});
   await frame.select('#mode','mobile');
   await frame.select('#view','2');await frame.select('#lens','wide');
   await frame.click('#zoom');
   await ready();
   assert((await frame.$eval('section figure:nth-child(2) img',e=>e.src)).endsWith('/wide/mobile/32_2.png'));
   await frame.click('#play');
   await frame.waitForFunction(()=>document.getElementById('frame').value!=='5');
   await frame.click('#play');
   await page.click('button[value="V6/Perch-v6.html"]');
   const player=await page.waitForFrame(f=>f.url().endsWith('/V6/Perch-v6.html'));
   await player.waitForFunction(()=>document.body.dataset.level==='4');
   await player.click('#toggle');await player.select('#budget','50000');
   assert((await player.$eval('canvas',el=>JSON.parse(el.dataset.cut).used))<=50000);
   assert.deepEqual(errors,[]);
   console.log('Progress, matched captures, inspection, playback and budget OK');
 }finally{await browser.close()}
})().catch(err=>{console.error(err);process.exitCode=1});
