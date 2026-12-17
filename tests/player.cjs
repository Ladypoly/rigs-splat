const puppeteer = require('puppeteer');
const {pathToFileURL} = require('url');
const assert=require('node:assert/strict');

(async()=>{
  const browser=await puppeteer.launch({headless:true,args:['--enable-unsafe-swiftshader']});
  try {
    for(const url of ['http://127.0.0.1:8794/',pathToFileURL('outputs/Nautilus.html').href]){
      const page=await browser.newPage();
      const errors=[]; let ranges=0;
      page.on('pageerror',e=>errors.push(e.message));
      page.on('console',m=>{if(m.type()==='error')console.log(m.text())});
      page.on('response',r=>{if(r.status()===206)ranges++});
      await page.setViewport({width:980,height:680});
      await page.goto(url);
      await page.waitForFunction(()=>document.querySelector('#clock').textContent.length>0,{timeout:15000});
      await page.waitForFunction(()=>!document.querySelector('#clock').textContent.startsWith('1 /'));
      await page.click('#toggle');
      await page.focus('#seek');await page.keyboard.press('End');
      await page.waitForFunction(()=>document.querySelector('#clock').textContent==='32 / 32');
      await page.screenshot({path:url.startsWith('http')?'outputs/stream.png':'outputs/offline.png'});
      await page.select('#views','cam-012');
      await page.click('#reset');
      assert.deepEqual(errors,[]);
      if(url.startsWith('http'))assert.ok(ranges>1);
      console.log(url.slice(0,5),ranges,await page.$eval('#stat',e=>e.textContent));
      await page.close();
    }
  }finally{await browser.close()}
})().catch(e=>{console.error(e);process.exitCode=1});
