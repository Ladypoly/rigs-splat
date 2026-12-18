const puppeteer=require('puppeteer'),assert=require('node:assert/strict'),{pathToFileURL}=require('node:url');
(async()=>{
 const browser=await puppeteer.launch({headless:true});
 try {
  const page=await browser.newPage(),errors=[];
  page.on('pageerror',e=>errors.push(e.message));
  await page.setViewport({width:1496,height:950});
  await page.goto(pathToFileURL('Progress.html').href);
  const frame=await page.waitForFrame(f=>f.url().includes('/QuestSilk/index.html'));
  await frame.waitForSelector('#tabs button');
  const ready=()=>frame.evaluate(()=>Promise.all(Array.from(document.images,i=>i.decode())));
  await ready();
  await page.screenshot({path:'outputs/QuestSilk/dashboard.png'});
  for(const name of ['Church','Haus','Lioness']){
   await frame.evaluate(s=>[...document.querySelectorAll('#tabs button')].find(x=>x.textContent===s).click(),name);
   for(const key of await frame.$$eval('#pose option',o=>o.map(x=>x.value))){
    await frame.select('#pose',key);
    await ready();
    assert.ok((await frame.$eval('#a',e=>e.src)).endsWith('Flow'+name+'-'+key+'.png'));
    await frame.evaluate(()=>document.querySelector('#source').click());await ready();
    assert.ok((await frame.$eval('#a',e=>e.src)).endsWith('ref'+name+'-'+key+'.png'));
    await frame.evaluate(()=>document.querySelector('#source').click());
   }
  }
  assert.equal(await frame.$$eval('svg',e=>e.length),2);
  assert.equal(await frame.evaluate(()=>/NaN|undefined|Pending|…/.test(document.body.innerText)),false);
  await page.goto(pathToFileURL('outputs/QuestSilk/index.html').href);
  await page.setViewport({width:390,height:844});
  assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
  assert.deepEqual(errors,[]);
  console.log('Quest report and 81 comparison images passed');
 } finally {await browser.close()}
})().catch(e=>{console.error(e);process.exit(1)})
