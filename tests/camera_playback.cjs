const puppeteer=require('puppeteer'),assert=require('node:assert/strict')
const {pathToFileURL}=require('node:url')
;(async()=>{
 const browser=await puppeteer.launch({headless:true,args:['--enable-unsafe-swiftshader']})
 try{
  const page=await browser.newPage()
  const errors=[]
  page.on('pageerror',e=>errors.push(e.message))
  await page.setViewport({width:840,height:720})
  await page.goto(pathToFileURL('outputs/CameraPilot/pilot.html').href)
  await page.waitForFunction(()=>document.body.dataset.level==='4')
  await page.click('#toggle')
  assert.match(await page.$eval('#stat',el=>el.textContent),/20,000 splats/)
  assert.equal(await page.$$eval('#views option',els=>els.length),19)
  for(const i of [0,5]){
    await page.$eval('#seek',(el,i)=>{el.value=i;el.dispatchEvent(new Event('input'))},i)
    await page.waitForFunction(i=>document.querySelector('#clock').textContent===(i+1)+' / 6',{},i)
    if(i===5){
      await page.mouse.move(400,370);await page.mouse.down()
      await page.mouse.move(290,400);await page.mouse.up()
    }
    await page.screenshot({path:'outputs/CameraPilot/frame'+i+'.png'})
  }
  assert.deepEqual(errors,[])
 }finally{await browser.close()}
})().catch(err=>{console.error(err);process.exitCode=1})
