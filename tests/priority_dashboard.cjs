const puppeteer=require('puppeteer'),assert=require('node:assert/strict'),{pathToFileURL}=require('node:url');
(async()=>{
 const browser=await puppeteer.launch({headless:true});
 try {
  const page=await browser.newPage(),errors=[];
  page.on('pageerror',e=>errors.push(e.message));
  await page.setViewport({width:1496,height:950});
  await page.goto(pathToFileURL('Progress.html').href);
  const frame=await page.waitForFrame(f=>f.url().includes('/Priority/index.html'));
  await frame.waitForSelector('#scenes button');
  const ready=()=>frame.evaluate(()=>Promise.all(Array.from(document.images,i=>i.decode())));
  await ready();
  await page.screenshot({path:'outputs/Priority/dashboard.png'});
  let count=0;
  for(const name of ['Church','Haus','Lioness']){
   await frame.evaluate(s=>[...document.querySelectorAll('#scenes button')].find(x=>x.textContent===s).click(),name);
   for(const key of await frame.$$eval('#pose option',o=>o.map(x=>x.value)))for(const mode of ['Balanced','Range','Fov','ref']){
    await frame.select('#pose',key);await frame.select('#left',mode);await ready();
    assert.ok((await frame.$eval('#a',e=>e.src)).endsWith((mode==='ref'?'ref'+name:name+'-'+mode)+'-'+key+'.png'));count++;
   }
   assert.equal(await frame.evaluate(()=>/NaN|undefined/.test(document.body.innerText)),false);
  }
  await page.goto(pathToFileURL('outputs/Priority/index.html').href);
  await page.setViewport({width:390,height:844});
  assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
  assert.deepEqual(errors,[]);
  console.log('Priority report and '+count+' images passed');
 } finally {await browser.close()}
})().catch(e=>{console.error(e);process.exit(1)})
