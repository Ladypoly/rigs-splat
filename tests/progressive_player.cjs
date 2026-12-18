// Progressive HTTP playback, level changes while paused and offline auto refinement.
const puppeteer=require('puppeteer'),assert=require('node:assert/strict');
const {spawn}=require('node:child_process'), {once}=require('node:events');
const {pathToFileURL}=require('node:url');
const fs=require('node:fs');
const out='outputs/Progressive/';

async function test(browser,name,port){
  const file=out+name+'.rigs',buf=fs.readFileSync(file),start=12+buf.readUInt32LE(4);
  const clip=JSON.parse(buf.subarray(12,start));
  const proc=spawn('python',['research/viewer.py',file,'--port',String(port)],{windowsHide:true,stdio:['ignore','pipe','inherit']});
  try{
    await once(proc.stdout,'data');
    const page=await browser.newPage(),errors=[],ranges=[];
    page.on('pageerror',err=>errors.push(err.message));
    page.on('response',resp=>{if(resp.status()===206)ranges.push(+resp.headers()['content-length'])});
    await page.setViewport({width:1060,height:760});
    await page.goto('http://127.0.0.1:'+port+'/?level=1');
    const waitLevel=async n=>page.waitForFunction(k=>+document.body.dataset.level===k,{timeout:10000},n);
    await waitLevel(1);
    await page.click('#toggle');
    assert.deepEqual(ranges,[12,start-12,clip.sizes[0],clip.sizes[4]]);
    const sum=()=>ranges.reduce((a,b)=>a+b,0),initial=sum();
    const end=clip.frames-1;
    await page.$eval('#seek',(el,i)=>{el.value=i;el.dispatchEvent(new Event('input'))},end);
    await page.waitForFunction(i=>document.querySelector('#clock').textContent===i+' / '+i,{},clip.frames);
    assert.equal(sum(),initial+clip.sizes.at(-1));
    for(const n of [2,3,4,1,4]){
      await page.select('#detail',String(n));
      await waitLevel(n);
      const stats=await page.$eval('#stat',el=>el.textContent);
      assert(stats.startsWith(clip.layers.slice(0,n).reduce((a,b)=>a+b,0).toLocaleString('en-US')));
      assert.equal(await page.$eval('#clock',el=>el.textContent),clip.frames+' / '+clip.frames);
    }
    assert.deepEqual(ranges.slice(5),clip.sizes.slice(1,4));
    console.log(name,initial,'preview bytes, seek to end plus',ranges[4],', layers',ranges.slice(5));
    await page.screenshot({path:out+name+'-player.png'});
    await page.goto(pathToFileURL(out+name+'.html').href);
    await waitLevel(4);
    await page.waitForFunction(()=>+document.querySelector('#seek').value>0);
    assert.deepEqual(errors,[]);
    await page.close();
  }finally{proc.kill()}
}

(async()=>{
  const browser=await puppeteer.launch({headless:true,args:['--enable-unsafe-swiftshader']});
  try{
    let port=8820;
    for(const name of ['Perch','Tree','Nautilus','Robot'])await test(browser,name,port++);
    const page=await browser.newPage();
    await page.goto(pathToFileURL(out+'Player.html').href);
    const [chooser]=await Promise.all([page.waitForFileChooser(),page.click('aside button')]);
    await chooser.accept(['outputs/Robot.rigs']);
    await page.waitForFunction(()=>document.querySelector('#clock').textContent.includes('/ 148'));
    assert((await page.$eval('#source',el=>el.textContent)).includes('v1'));
    console.log('Legacy picker OK');
  }finally{await browser.close()}
})().catch(err=>{console.error(err);process.exitCode=1});
