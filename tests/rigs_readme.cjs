// Render a documentation banner in the actual offline WebGL player.
const puppeteer=require('puppeteer'),{pathToFileURL}=require('node:url');
(async()=>{
 const browser=await puppeteer.launch({headless:true,args:['--enable-unsafe-swiftshader']});
 try{
  const p=await browser.newPage();
  await p.setViewport({width:1320,height:552,deviceScaleFactor:1.5});
  await p.goto(pathToFileURL('outputs/Detail/protected-32.html').href);
  await p.waitForFunction(()=>document.body.dataset.level==='4');
  await p.click('#toggle');
  await p.$eval('#seek',el=>{el.value=36;el.dispatchEvent(new Event('input'))});
  await p.waitForFunction(()=>document.querySelector('#clock').textContent==='37 / 72');
  await p.addStyleTag({content:`
    body{background:radial-gradient(ellipse at 75% 55%,#164e5b 0%,#082732 45%,#03141e 81%)}
    header,footer,#dial,#note{display:none!important}canvas{left:16vw}
    section{position:absolute;inset:0;padding:64px 65px;background:linear-gradient(90deg,#061721 8%,#061721ee 27%,transparent 62%);pointer-events:none}
    section span{font:17px Consolas;letter-spacing:3px;color:#91c8d0}
    section h1{font:650 96px/1.04 "Segoe UI";letter-spacing:-6px;margin:53px 0 25px;color:#f4faf8}
    section strong{color:#65dfbe;font-weight:600}
    section p{color:#d1e8ed;font:23px "Segoe UI";margin:8px 0}
    section b{position:absolute;bottom:57px;left:65px;font:18px Consolas;letter-spacing:1px;color:#f3bf69}
    `});
  await p.evaluate(()=>{
    document.body.insertAdjacentHTML('beforeend','<section><span>ANIMATED GAUSSIAN SPLATS</span><h1>RIGS v4<br><strong>Adaptive</strong></h1><p>Tree creature &amp; branch</p><b>200,000 SPLATS &nbsp; / &nbsp; 72 FRAMES &nbsp; / &nbsp; 9.41 MB</b></section>');
    document.querySelector('canvas').dispatchEvent(new WheelEvent('wheel',{deltaY:-415}));
  });
  await p.screenshot({path:'docs/rigs-adaptive.png'});
 }finally{await browser.close()}
})().catch(err=>{console.error(err);process.exitCode=1});
