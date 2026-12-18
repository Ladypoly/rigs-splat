"""Sharpen the reduced levels of any spatial archive, without scene-specific cameras. Started by RIGS > Convert in Unity.
Uses the same rasterizer as refine.py, which has a non-commercial licence."""
import argparse
from pathlib import Path
import numpy as np,torch
from refine import Archive,Camera,Cuts,Model,dev,render,save,train

def cameras(model,n,rng):
    """Look at random surfaces from the open space around them, from close up to most of the scan away."""
    a=model.a;first=model.first
    target=model.p['xyz'][int(first[1]):int(first[2])].cpu().numpy()  # the 200,000 level covers the scan evenly
    lo,mid,hi=np.percentile(target,[2,50,98],axis=0);size=float(np.linalg.norm(hi-lo))/2
    target=target[((target>=lo)&(target<=hi)).all(1)]
    s=int(first[-2]);solid=model.p['xyz'][s:][model.p['alpha'][s:,0]>0];solid=solid[::max(1,len(solid)//1500000)]
    crowd=max(8,60*len(solid)//1500000);cams=[];tries=0
    while len(cams)<n:
        tries+=1;to=target[rng.integers(len(target))]
        # PLY scans usually have y pointing down, so most cameras sit level with the surface or above it.
        up=rng.uniform(-.25,.8) if rng.random()<.85 else rng.uniform(-1,1);turn=rng.uniform(0,2*np.pi);flat=np.sqrt(1-up*up)
        away=np.array([flat*np.cos(turn),-up,flat*np.sin(turn)]);far=size*np.exp(rng.uniform(np.log(.03),np.log(1.1)))
        eye=to+away*far
        p=torch.tensor(eye,dtype=torch.float32,device=dev)
        # Skip cameras inside walls or leaves. Relax the limit when a scan has little open space.
        if ((solid-p).norm(dim=1)<.011*size).sum()>crowd*(1+tries//(8*n)):continue
        z=-away+rng.normal(0,.25,3);z/=np.linalg.norm(z)
        x=np.cross([0,1,0],z)
        if np.linalg.norm(x)<.05:continue
        x/=np.linalg.norm(x);cams.append(Camera(eye,np.stack([x,np.cross(z,x),z])))
    print('cameras',n,'of',tries,'scan size',round(size,3),flush=True)
    return cams

class TooBig(Exception):pass
PER_SPLAT=lambda rest:4*(14+rest)*1.15+120
def main(source,out,steps,views,gentle=False):
    torch.manual_seed(0);rng=np.random.default_rng(5);a=Archive(source)
    need=float(a.counts.sum())*PER_SPLAT(a.rest)+4e9;free,total=torch.cuda.mem_get_info()
    if need>free:raise TooBig(f'needs about {need/1e9:.0f} GB of free graphics memory, {free/1e9:.0f} GB is free')
    # Windows would otherwise move the rest into ordinary memory, which is hundreds of times slower.
    # PyTorch also keeps freed memory until it reaches this limit, so the gentle one leaves more for other programs.
    torch.cuda.set_per_process_memory_fraction(min(1.,(max(need,min(.6*total,free-3e9)) if gentle else free-5e8)/total))
    # Nearest distances at which the viewer allows each detail class.
    reach=[[99,99,5.25,2.2][t] for t in a.h.get('tiers') or range(a.levels)]
    print('steps',steps,flush=True)
    cuts=Cuts(a,reach);model=Model(a,a.levels-1)
    train(model,cuts,cameras(model,views,rng),steps,pause=.35 if gentle else 0.)
    save(model,out,dict(fitted=1));print('saved',Path(out).stat().st_size,'graphics memory',round(torch.cuda.max_memory_reserved()/1e9,1),'GB',flush=True)
def check():
    """Draw one splat and its gradient. Other versions of the rasterizer import fine but take different settings."""
    p={k:torch.tensor([v],dtype=torch.float32,device=dev) for k,v in dict(xyz=[0,0,2],quat=[1,0,0,0],scale=[-2,-2,-2],alpha=[.9],dc=[[1,1,1]],rest=[[0,0,0]]*8).items()}
    for v in p.values():v.requires_grad_()
    img=render(p,Camera([0,0,0],np.eye(3),64,64,64.));img.sum().backward()
    assert img.max()>.3 and p['scale'].grad.abs().sum()>0,'The rasterizer draws nothing'
    print('ready',flush=True)
if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('source',nargs='?');p.add_argument('out',nargs='?');p.add_argument('--check',action='store_true');p.add_argument('--gentle',action='store_true',help='leave room for other programs')
    p.add_argument('--steps',type=int,default=16000);p.add_argument('--views',type=int,default=1200);o=p.parse_args()
    if o.check:check()
    elif not o.out:p.error('source and out are required')
    else:
        # The converter keeps the scan without sharpening when it reads this line.
        try:main(o.source,o.out,o.steps,o.views,o.gentle)
        except TooBig as e:print('skipped:',e,flush=True)
        except RuntimeError as e:
            if 'out of memory' not in str(e):raise
            print('skipped: ran out of graphics memory',flush=True)
