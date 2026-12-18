const puppeteer=require('puppeteer'),assert=require('node:assert/strict')
const {pathToFileURL}=require('node:url')
const fs=require('node:fs'),{spawn}=require('node:child_process'),{once}=require('node:events')
const root='outputs/Stereo/'
const study=JSON.parse(fs.readFileSync(root+'study.json'))
const selected=study.paths[study.selected]
;(async()=>{
 const browser=await puppeteer.launch({headless:true,args:['--enable-unsafe-swiftshader']})
 let proc
 try{
  const page=await browser.newPage()
  const errors=[]
  page.on('pageerror',e=>errors.push(e.message))
  await page.setViewport({width:1420,height:960})
  await page.goto(pathToFileURL('Progress.html').href)
  const button='button[value="Stereo/index.html"]'
  await page.waitForSelector(button)
  await page.click(button)
  const f=await page.waitForFrame(f=>f.url().endsWith('Stereo/index.html'),{timeout:10000})
  const images=()=>f.evaluate(async()=>{
    await Promise.all([...document.images].map(x=>x.decode()))
    return [...document.images].map(x=>[x.naturalWidth,x.getAttribute('src')])
  })
  await f.waitForSelector('#metrics tr',{timeout:8000})
  assert.equal(await f.$eval('#b',x=>x.value),study.selected)
  assert.equal(await f.$$eval('#bars div',x=>x.length),5)
  await images()
  await page.screenshot({path:root+'dashboard.png'})
  for(const key of Object.keys(study.paths)){
    await f.select('#b',key)
    await f.select('#a','control-36')
    await f.select('#camera','13')
    await f.select('#zoom','1')
    await f.click('#middle')
    const result=await images()
    assert.deepEqual(result,[[896,'control-36/0_13.png'],[896,key+'/0_13.png'],[896,'reference/0_13.png']])
    assert.equal(await f.$eval('#download',el=>el.getAttribute('href')),study.paths[key]+'.rigs')
  }
  await f.click('#play')
  await f.waitForFunction(()=>document.querySelector('#frame').value!=='0',{timeout:3000})
  await f.click('#play')
  await page.click('button[value="Stereo/'+selected+'.html"]')
  const orbit=await page.waitForFrame(f=>f.url().endsWith(selected+'.html'),{timeout:12000})
  await orbit.waitForFunction(()=>document.body.dataset.level==='4')
  assert.match(await orbit.$eval('#stat',el=>el.textContent),/200,000 splats/)
  proc=spawn('python',['research/viewer.py',root+selected+'.rigs','--port','8839'],{windowsHide:true,stdio:['ignore','pipe','inherit']})
  await once(proc.stdout,'data')
  const ranges=[]
  page.on('response',r=>{if(r.status()===206)ranges.push(r.headers()['content-range'])})
  await page.goto('http://127.0.0.1:8839/?level=1')
  const ready=n=>page.waitForFunction(k=>+document.body.dataset.level===k,{timeout:20000},n)
  await ready(1)
  await page.click('#toggle')
  await page.$eval('#seek',el=>{el.value=5;el.dispatchEvent(new Event('input'))})
  await page.waitForFunction(()=>document.querySelector('#clock').textContent==='6 / 6')
  for(const k of [2,3,4,1,4]){
   await page.select('#detail',String(k));await ready(k)
   assert((await page.$eval('#stat',el=>el.textContent)).startsWith((25000*2**(k-1)).toLocaleString('en-US')+' splats'))
  }
  assert(ranges.length>=9)
  assert.equal(new Set(ranges).size,ranges.length)
  assert.deepEqual(errors,[])
  console.log('Dashboard, all variants, crops, playback, HTTP refinement and seek passed.')
 }finally{if(proc)proc.kill();await browser.close()}
})().catch(err=>{console.error(err);process.exitCode=1})
