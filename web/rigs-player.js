import {play} from './display.js';
import {openRigs} from './rigs.mjs';
import {serveXR,startXRWorker} from './xr-worker.mjs';
const script=globalThis.document?.currentScript;

async function start(){
  const data=JSON.parse(document.getElementById('data').textContent);
  let local;
  if(data==='picker'){
    document.title='RIGS · Local player';
    document.getElementById('source').textContent='RIGS v1–6  /  LOCAL';
    document.getElementById('name').textContent='Open a .rigs animation';
    const note=document.getElementById('note');
    note.textContent='Select a local file or drop it here. Files stay on this device.';
    const input=document.createElement('input');
    input.type='file';input.accept='.rigs';
    const button=document.createElement('button');
    button.textContent='Open file';
    button.onclick=()=>input.click();
    document.querySelector('aside').prepend(button);
    local=await new Promise(resolve=>{
      input.onchange=()=>{if(input.files[0])resolve(input.files[0])};
      window.ondragover=e=>e.preventDefault();
      window.ondrop=e=>{e.preventDefault();if(e.dataTransfer.files[0])resolve(e.dataTransfer.files[0])};
    });
    button.textContent='Change file';
    button.onclick=()=>location.reload();
    window.ondrop=e=>e.preventDefault();
  }
  const bytes=data&&!local?Uint8Array.from(atob(data),c=>c.charCodeAt(0)):null;
  async function read(start,size){
    if(local){
      if(start+size>local.size)throw Error('Truncated RIGS file');
      return new Uint8Array(await local.slice(start,start+size).arrayBuffer());
    }
    if(bytes){
      if(start+size>bytes.length)throw Error('Truncated RIGS file');
      return bytes.subarray(start,start+size);
    }
    const end=start+size-1;
    const r=await fetch('scene.rigs',{headers:{Range:'bytes='+start+'-'+end}});
    if(r.status!==206||!r.headers.get('Content-Range')?.startsWith('bytes '+start+'-'+end+'/'))
      throw Error('RIGS requires HTTP byte ranges');
    const block=new Uint8Array(await r.arrayBuffer());
    if(block.length!==size)throw Error('Short range response');
    return block;
  }
  const scene=await openRigs(read,1);
  const {clip,frame,version,levels}=scene;
  const label='RIGS v'+version+'  /  '+(data?'LOCAL':'HTTP STREAM');
  const refresh=await play(clip,label+(version>=3?'  /  SURFACE': '  /  '+clip.tracks.length+' TRACKS'),frame,
    {compareGloss:version===3,tree:scene.tree,worker:(ready,fail)=>startXRWorker(script,read,ready,fail)});
  if(levels===1)return;
  const picker=document.createElement('select');
  picker.id='detail';
  picker.setAttribute('aria-label','Geometry detail');
  ['Auto detail','Preview · ⅛','Quarter · ¼','Half · ½','Full detail'].forEach((text,i)=>picker.add(new Option(text,i)));
  document.querySelector('aside').prepend(picker);
  const initial=Number(new URLSearchParams(location.search).get('level'));
  if(Number.isInteger(initial)&&initial>0&&initial<=levels)picker.value=String(initial);
  const status=()=>{
    const first=version>=3?1:0;
    const bytes=clip.sizes.slice(first,first+scene.level).reduce((a,b)=>a+b);
    document.getElementById('source').textContent=label+'  /  '+scene.level+' of '+levels+'  ·  '+
      (scene.tree?clip.hierarchy.source.toLocaleString('en-US')+' source':Math.round(bytes/1000)+' kB geometry');
    document.body.dataset.level=String(scene.level);
  };
  status();
  let busy=false;
  async function refine(){
    if(busy)return;
    busy=true;
    try{
      while(true){
        // Paint the current geometry before requesting any more data.
        await new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve)));
        const target=Number(picker.value)||levels;
        if(scene.level===target)break;
        await scene.setLevel(Math.min(target,scene.level+1));
        await refresh();
        status();
      }
    }catch(error){
      document.getElementById('note').textContent='Refinement stopped. '+error.message;
    }finally{busy=false}
  }
  picker.onchange=refine;
  refine();
}
if(typeof document==='undefined')serveXR();
else start().catch(e=>{document.getElementById('note').textContent=e.message;console.error(e)});
