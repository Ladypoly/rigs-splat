// Check the maximum decoded count, progressive seeking, shading toggle and dashboard links.
const {spawn}=require('node:child_process'),{once}=require('node:events');
const {pathToFileURL}=require('node:url');
const assert=require('node:assert/strict'),fs=require('node:fs'),puppeteer=require('puppeteer');
const v5=process.argv.includes('--v5'),detail=v5||process.argv.includes('--detail'),temporal=process.argv.includes('--temporal')||detail;
const out=v5?'outputs/V5/':detail?'outputs/Detail/':temporal?'outputs/Temporal/':'outputs/SurfaceStudy/';
const file=out+(v5?'fit-36.rigs':detail?'protected-32.rigs':temporal?'Perch-v4.rigs':'Perch-200k.rigs');
(async()=>{
 const browser=await puppeteer.launch({headless:true,args:['--enable-unsafe-swiftshader']});
 const proc=spawn('python',['research/viewer.py',file,'--port','8837'],{windowsHide:true,stdio:['ignore','pipe','inherit']});
 try{
  await once(proc.stdout,'data');
  const page=await browser.newPage(),errors=[],ranges=[];
  page.on('pageerror',e=>errors.push(e.message));
  page.on('response',r=>{if(r.status()===206)ranges.push(r.headers()['content-range'])});
  await page.setViewport({width:1380,height:890});
  await page.goto('http://127.0.0.1:8837/?level=1');
  const ready=n=>page.waitForFunction(k=>+document.body.dataset.level===k,{timeout:15000},n);
  await ready(1);await page.click('#toggle');
  const isCount=async n=>assert((await page.$eval('#stat',el=>el.textContent)).startsWith(n.toLocaleString('en-US')+' splats'));
  await isCount(25000);
  await page.$eval('#seek',el=>{el.value=71;el.dispatchEvent(new Event('input'))});
  await page.waitForFunction(()=>document.querySelector('#clock').textContent==='72 / 72');
  const content=fs.readFileSync(file),n=content.readUInt32LE(4),meta=JSON.parse(content.subarray(12,n+12));
  assert.equal(meta.count,200000);
  let p=12+n;
  const blocks=meta.sizes.map(length=>{const s='bytes '+p+'-'+(p+length-1)+'/'+content.length;p+=length;return s});
  assert(!ranges.includes(blocks[2])&&!ranges.includes(blocks[3])&&!ranges.includes(blocks[4]));
  assert(ranges.includes(blocks.at(-1)));
  if(temporal){
   assert.equal(await page.$('#reflection'),null);
   const {seeks}=JSON.parse(fs.readFileSync(v5?'outputs/Detail/study.json':out+(detail?'study.json':'metrics.json')));
   const worst=seeks.reduce((best,s,i)=>s.v4>seeks[best].v4?i:best,0);
   await page.$eval('#seek',(el,i)=>{el.value=i;el.dispatchEvent(new Event('input'))},worst);
   await page.waitForFunction(i=>document.querySelector('#clock').textContent===(i+1)+' / 72',{},worst);
   for(const i of seeks[worst].blocks)assert(ranges.includes(blocks[6+i]));
   assert(!ranges.includes(blocks[2])&&!ranges.includes(blocks[3])&&!ranges.includes(blocks[4]));
   await page.$eval('#seek',el=>{el.value=71;el.dispatchEvent(new Event('input'))});
   await page.waitForFunction(()=>document.querySelector('#clock').textContent==='72 / 72');
   console.log('Verified worst seek',worst,seeks[worst]);
  }
  for(const k of [2,3,4,1,4]){
   await page.select('#detail',String(k));await ready(k);
   await isCount([0,25000,50000,100000,200000][k]);
  }
  assert.equal(await page.$eval('#clock',el=>el.textContent),'72 / 72');
  for(const b of blocks.slice(0,temporal?6:5))assert.equal(ranges.filter(v=>v===b).length,1);
  console.log('Stream, count, cached refinement and seek OK');
  await page.goto(pathToFileURL('Progress.html').href);
  if(temporal){
   const key=v5?'V5/index.html':detail?'Detail/index.html':'Temporal/index.html';
   const button='button[value="'+key+'"]';
   await page.waitForSelector(button);
   await page.click(button);
   const f=await page.waitForFrame(f=>f.url().endsWith(key),{timeout:8000});
   await f.waitForFunction(()=>document.images.length===3&&[...document.images].every(i=>i.naturalWidth===576));
   await page.screenshot({path:out+'dashboard.png'});
   await f.select('#view','2');
   await f.select('#zoom','1');
   await f.click('#play');
   await f.waitForFunction(()=>document.querySelector('#frame').value==='7');
   await f.click('#play');
   if(detail){
     await f.select('#baseline',v5?'fit-8':'initial');
     await f.waitForFunction(k=>document.querySelector('#old').src.includes('/'+k+'/'),{},v5?'fit-8':'initial');
     assert.deepEqual(errors,[]);
     console.log('Detail comparison OK');
     return;
   }
   await f.$eval('#seek',el=>{el.value=24;el.dispatchEvent(new Event('input'))});
   await f.waitForFunction(()=>document.querySelector('#budget').textContent.includes('1 block.')&&
     document.querySelectorAll('#path i').length===72&&[...document.images].every(i=>i.naturalWidth===576));
   assert.deepEqual(errors,[]);
   console.log('Temporal dashboard and comparison OK');
   return;
  }
  await page.waitForSelector('button[value="SurfaceStudy/index.html"]');
  await page.click('button[value="SurfaceStudy/index.html"]');
  const f=await page.waitForFrame(f=>f.url().endsWith('SurfaceStudy/index.html'),{timeout:8000});
  await f.waitForFunction(()=>document.images.length===3&&[...document.images].every(i=>i.naturalWidth===576));
  await page.screenshot({path:out+'dashboard.png'});
  await f.click('#fixed');
  await f.select('#view','2');
  await f.click('#play');
  await f.waitForFunction(()=>document.querySelector('#frame').value==='0');
  await f.click('#play');
  await f.waitForFunction(()=>document.querySelector('#base').src.includes('/fixed/')&&[...document.images].every(i=>i.naturalWidth===576));
  assert.deepEqual(errors,[]);
  console.log('Dashboard and comparison OK');
 }finally{proc.kill();await browser.close()}
})().catch(err=>{console.error(err);process.exitCode=1})
