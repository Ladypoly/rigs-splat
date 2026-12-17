// Drive the actual offline player and count coverage from WebGL before presentation.
const puppeteer=require('puppeteer'),assert=require('node:assert/strict');
const {pathToFileURL}=require('node:url');
const v6=process.argv.includes('--v6'),v5=process.argv.includes('--v5'),out=v6?'outputs/V6/':v5?'outputs/V5/':'outputs/Detail/',before=process.argv.includes('--before');
(async()=>{
 const browser=await puppeteer.launch({headless:true,args:['--enable-unsafe-swiftshader']});
 try{
  const page=await browser.newPage();
  const errors=[];
  page.on('pageerror',e=>errors.push(e.message));
  await page.setViewport({width:648,height:600});
  await page.goto(pathToFileURL(out+(v6?'Perch-v6.html':v5?'fit-36.html':'protected-32.html')).href);
  await page.waitForFunction(()=>document.body.dataset.level==='4',{timeout:30000});
  await page.click('#toggle');
  await page.$eval('#seek',el=>{el.value=32;el.dispatchEvent(new Event('input'))});
  await page.waitForFunction(()=>document.querySelector('#clock').textContent==='33 / 72');
  await page.addStyleTag({content:'body{background:#063040}body>:not(canvas){display:none!important}'});
  async function check(dx,dy,zoom){
    await page.evaluate(()=>document.querySelector('#reset').click());
    await page.mouse.move(300,300);
    await page.mouse.down();
    await page.mouse.move(300+dx,300+dy);
    await page.mouse.up();
    return page.evaluate(dy=>{
      const c=document.querySelector('canvas'),gl=c.getContext('webgl2');
      c.dispatchEvent(new WheelEvent('wheel',{deltaY:dy}));
      const a=new Uint8Array(c.width*c.height*4);
      gl.readPixels(0,0,c.width,c.height,gl.RGBA,gl.UNSIGNED_BYTE,a);
      let clear=0,solid=0,light=0;
      for(let i=3;i<a.length;i+=4){
        if(a[i]<8)clear++;
        if(a[i]>225)solid++;
        if(a[i-2]>75)light++;
      }
      return [document.querySelector('#angle').textContent,...[clear,solid,light].map(x=>+(4*x/a.length).toFixed(4))];
    },zoom);
  }
  for(const level of before?[4]:[4,1]){
    if(level===1){
      await page.select('#detail','1');
      await page.waitForFunction(()=>document.body.dataset.level==='1');
    }
    for(const [dx,dy,z] of [[71,70,-300],[71,20,-500],[71,45,-750],[71,75,-1200],[71,120,-1000],[71,165,-1000],[71,-190,-1000],[88,70,-930],[0,0,0]]){
      const stats=await check(dx,dy,z);
      console.log(level,dx,dy,z,stats);
      if(level===4&&dy===70&&dx===71)await page.screenshot({path:out+(before?'orbit-before':'orbit-after')+'.png'});
      if(!before){
        assert(stats[1]>.10,'lost clear background');
        assert(stats[3]>.005,'lost subject');
      }
    }
  }
  assert.deepEqual(errors,[]);
 }finally{await browser.close()}
})().catch(err=>{console.error(err);process.exitCode=1});
