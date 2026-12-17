import {openRigs} from './rigs.mjs';
import {depthSort} from './depth.mjs';

// The same bundled script runs as a dedicated decoder. Only the main thread
// owns the File / byte range reader. The worker never needs the full clip.
export function serveXR(){
  const pending=new Map();
  let next=0,scene,last=-1,pose;
  const read=(start,size)=>new Promise((resolve,reject)=>{
    const id=++next;pending.set(id,{resolve,reject});postMessage({id,start,size});
  });
  self.onmessage=async({data})=>{
    if(data.id){
      const p=pending.get(data.id);pending.delete(data.id);
      if(data.error)p.reject(Error(data.error));else p.resolve(data.bytes);
      return;
    }
    try{
      const {frame,eyes,budget}=data;
      // The 50k fitted proxies and a further 50k candidates for local refinement.
      scene??=await openRigs(read,3);
      if(frame!==last){pose=await scene.frame(frame);last=frame}
      const {rows,stats}=pose.select(eyes,budget);
      const sorted=depthSort(rows,16,eyes,scene.clip);
      postMessage({sorted,stats,frame},[sorted.buffer]);
    }catch(error){postMessage({error:error.message})}
  };
}

export function startXRWorker(script,read,onReady,fail){
  const url=script.src||URL.createObjectURL(new Blob([script.textContent],{type:'text/javascript'}));
  const worker=new Worker(url);
  let busy=false;
  worker.onerror=e=>fail(Error(e.message));
  worker.onmessage=async({data})=>{
    if(data.id){
      const {id,start,size}=data;
      try{
        const bytes=(await read(start,size)).slice();
        worker.postMessage({id,bytes},[bytes.buffer]);
      }catch(error){worker.postMessage({id,error:error.message})}
    }else{
      busy=false;
      if(data.error)fail(Error(data.error));else onReady(data);
    }
  };
  return {
    request(frame,eyes,budget){
      if(busy)return false;
      busy=true;worker.postMessage({frame,eyes,budget});return true;
    },
    close(){worker.terminate();if(!script.src)URL.revokeObjectURL(url)}
  };
}
