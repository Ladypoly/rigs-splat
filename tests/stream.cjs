// Isolated browser smoke test of the application being built.
const puppeteer=require('puppeteer'),assert=require('node:assert/strict');
const {spawn}=require('node:child_process'), {once}=require('node:events');
const {pathToFileURL}=require('node:url');
async function playback(browser,folder,port) {
  const proc=spawn('python',['research/viewer.py','outputs/'+folder,'--port',String(port)],{windowsHide:true,stdio:['ignore','pipe','ignore']});
  try {
    await once(proc.stdout,'data');
    const page=await browser.newPage(),errors=[],ranges=[];
    page.on('pageerror',err=>errors.push(err.message));
    page.on('response',resp=>{if(resp.status()===206)ranges.push(+resp.headers()['content-length'])});
    await page.setViewport({width:980,height:760});
    await page.goto('http://127.0.0.1:'+port+'/');
    await page.waitForFunction(()=>document.querySelector('#clock').textContent.length>0);
    await page.click('#toggle');
    const bytes=ranges.reduce((a,b)=>a+b,0);
    const clip=require('../outputs/'+folder+'/clip.json');
    for(const n of [0,Math.floor(clip.frames*.35),clip.frames-1]){
      await page.$eval('#seek',(el,i)=>{el.value=i;el.dispatchEvent(new Event('input'))},n);
      await page.waitForFunction(i=>document.querySelector('#clock').textContent.startsWith((i+1)+' /'),{},n);
      await page.screenshot({path:'outputs/'+folder+'-'+n+'.png'});
    }
    assert.equal(ranges.reduce((a,b)=>a+b,0),bytes);
    assert.deepEqual(errors,[]);
    console.log(folder,bytes,'bytes in',ranges.length,'ranges, no extra bytes during seeks');
    await page.close();
  }finally{proc.kill()}
}
async function comparison(browser,folder){
  const page=await browser.newPage();
  await page.setViewport({width:1200,height:840});
  await page.goto(pathToFileURL('outputs/'+folder+'/index.html').href);
  await page.waitForFunction(()=>document.querySelector('#counter').textContent.length>0);
  await page.click('#toggle');
  await page.select('#cam','1');await page.click('#zoom');
  await page.focus('#seek');await page.keyboard.press('End');
  await page.waitForFunction(()=>Number(document.querySelector('#counter').textContent.split(' / ')[0])===1+Number(document.querySelector('#seek').max));
  await page.click('#zoom');
  await page.screenshot({path:'outputs/'+folder+'.png'});
  console.log(folder,'comparison verified');
  await page.close();
}
(async()=>{
  const browser=await puppeteer.launch({headless:true,args:['--enable-unsafe-swiftshader']});
  try{
    await playback(browser,'Refined',8797);
    await comparison(browser,'Comparison');
    if(process.argv.includes('--robot')){
      await playback(browser,'Whirlwind',8798);
      await playback(browser,'Matched',8799);
      await comparison(browser,'RobotComparison');
      const dashboard=await browser.newPage();
      await dashboard.setViewport({width:1320,height:840});
      await dashboard.goto(pathToFileURL('Progress.html').href);
      await dashboard.waitForFunction(()=>document.querySelector('#stage').textContent!=='Reading progress…');
      await dashboard.click('button[value="Whirlwind.html"]');
      await dashboard.waitForFunction(()=>document.querySelector('iframe').src.includes('Whirlwind.html'));
      const child=dashboard.frames().find(f=>f.url().includes('Whirlwind.html'));
      await child.waitForFunction(()=>document.querySelector('#clock').textContent.includes('/ 148'));
      await dashboard.screenshot({path:'outputs/Dashboard.png'});
      console.log('Dashboard and offline playback verified');
      await dashboard.close();
    }
  }finally{await browser.close()}
})().catch(err=>{console.error(err);process.exitCode=1});
