// Run from the project root with puppeteer and PUPPETEER_EXECUTABLE_PATH set.
const puppeteer=require('puppeteer'),assert=require('node:assert/strict');
const {spawn}=require('node:child_process'), {once}=require('node:events');
const {pathToFileURL}=require('node:url');
const fs=require('node:fs');
async function playback(browser,url,frames,mode){
  const page=await browser.newPage(),errors=[],ranges=[];
  page.on('pageerror',e=>errors.push(e.message));
  page.on('response',r=>{if(r.status()===206)ranges.push(+r.headers()['content-length'])});
  await page.setViewport({width:980,height:720});
  await page.goto(url);
  if(url.endsWith('RIGS-player.html')){
    const [chooser]=await Promise.all([page.waitForFileChooser(),page.click('aside button')]);
    await chooser.accept(['outputs/Robot.rigs']);
  }
  await page.waitForFunction(()=>document.querySelector('#clock').textContent.length>0,{timeout:10000});
  await page.click('#toggle');
  const label=await page.$eval('#source',el=>el.textContent);
  assert(label.includes(mode),label);
  const bytes=()=>ranges.reduce((a,b)=>a+b,0);
  const initial=bytes();
  for(const n of [frames-1,Math.floor(frames*.35),0]){
    await page.$eval('#seek',(el,i)=>{el.value=i;el.dispatchEvent(new Event('input'))},n);
    await page.waitForFunction((i,total)=>document.querySelector('#clock').textContent===(i+1)+' / '+total,{timeout:10000},n,frames);
  }
  if(mode==='HTTP STREAM'){
    const score=JSON.parse(fs.readFileSync('outputs/RigsComparison/results.json'));
    assert.equal(initial,score.first_frame_bytes);
    assert.equal(ranges.length,6);
    assert(bytes()<score.bytes);
    await page.screenshot({path:'outputs/RigsComparison/browser.png'});
  }else assert.equal(initial,0);
  console.log(mode,frames,'frames, initial bytes',initial,'after seeks',bytes(),ranges);
  assert.deepEqual(errors,[]);
  await page.close();
}
(async()=>{
  const browser=await puppeteer.launch({headless:true,args:['--enable-unsafe-swiftshader']});
  const proc=spawn('python',['research/viewer.py','outputs/Robot.rigs','--port','8812'],{windowsHide:true,stdio:['ignore','pipe','inherit']});
  try{
    await once(proc.stdout,'data');
    await playback(browser,'http://127.0.0.1:8812/',148,'HTTP STREAM');
    await playback(browser,pathToFileURL('outputs/Robot-RIGS.html').href,148,'LOCAL');
    await playback(browser,pathToFileURL('outputs/Nautilus-RIGS.html').href,32,'LOCAL');
    await playback(browser,pathToFileURL('outputs/RIGS-player.html').href,148,'LOCAL');
  }finally{proc.kill();await browser.close()}
})().catch(err=>{console.error(err);process.exitCode=1});
