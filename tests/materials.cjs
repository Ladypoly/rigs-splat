const puppeteer = require('puppeteer')
const assert = require('node:assert/strict')
const { pathToFileURL } = require('node:url')

async function test(){
  const browser = await puppeteer.launch({headless:true,args:['--enable-unsafe-swiftshader']})
  try {
    const page = await browser.newPage()
    const errors = []
    page.on('pageerror', e => errors.push(e.message))
    await page.setViewport({width:1420,height:950})
    await page.goto(pathToFileURL('Progress.html').href)
    const f = await page.waitForFrame(f=>f.url().endsWith('Detail/materials.html'), {timeout:8000})
    await f.waitForSelector('#metrics tr')
    assert.equal(await f.$$eval('#metrics tr',rows=>rows.length),6)
    assert.equal(await f.$eval('#baseline',el=>el.value),'protected-32')
    for(const k of ['protected-32','eye-fit','gloss-fit','split-fit','Adaptive']){
      await f.select('#baseline',k)
      const images = await f.evaluate(async()=>{
        const list = [...document.images]
        await Promise.all(list.map(i=>i.decode()))
        return list.map(i=>i.getAttribute('src').split('/')[0])
      })
      assert.deepEqual(images,[k,'creature-fit','reference'])
      if(k==='protected-32') await page.screenshot({path:'outputs/Detail/material-dashboard.png'})
    }
    await page.click('button[value="Detail/creature-fit.html"]')
    const scene=await page.waitForFrame(f=>f.url().endsWith('Detail/creature-fit.html'),{timeout:8000})
    await scene.waitForFunction(()=>document.body.dataset.level==='4',{timeout:20000})
    assert.match(await scene.$eval('#stat',el=>el.textContent),/200,000 splats/)
    assert.deepEqual(errors,[])
    console.log('Material comparison, all five baselines and full-detail experimental clip passed.')
  } finally {await browser.close()}
}
test().catch(e=>{console.error(e);process.exitCode=1})
