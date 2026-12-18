"""Refit Haus, Lioness or Church. The nine scored views per scan never appear in training."""
import argparse,sys
from pathlib import Path
import cv2,numpy as np,torch
root=Path(__file__).resolve().parents[2];sys.path.insert(0,str(root/'tools/gs_import'))
from refine import *
FLIP=np.array([1,-1,1.])
def poses():
    """Camera path of the device route, without the imports its full script needs."""
    text=(root/'tests/quest_silk_reference.py').read_text('utf8').split('def render')[0]
    text=text.replace('from haus_reference import read,draw','').replace('from scan_archives import lioness','')
    ns={};exec(text,ns);return ns['pose'],ns['axes']
pose,axes=poses()
def gradient(im):
    x=cv2.cvtColor(im,cv2.COLOR_BGR2GRAY).astype(np.float32)
    return cv2.magnitude(cv2.Sobel(x,-1,1,0,scale=.125),cv2.Sobel(x,-1,0,1,scale=.125))
def unity(eye,yaw,pitch):
    """Viewer coordinates (y up) to a camera in the scan's PLY space."""
    return Camera(np.asarray(eye)*FLIP,axes(yaw,pitch).T*[[1],[-1],[1]]*[1,-1,1])

SCANS=dict(
    Haus=dict(file='Spatial/Haus-Spatial.rigs',reach=[99,99,5.25,2.2],views=1200,steps=20000,budget=(35000,140000)),
    Lioness=dict(file='Motion/scans/Lioness-Spatial.rigs',reach=[99,99,5.25,2.2],views=900,steps=16000,budget=(25000,140000)),
    Church=dict(file='DetailPC/Church-Refit.rigs',reach=[999,999,5.25,3.5,.72],views=2200,steps=36000,budget=(35000,140000)))

def cameras(name,n,solid,rng):
    cams=[]
    if name=='Lioness':
        import json,struct
        with (root/'outputs/Motion/scans/lioness.rigs').open('rb') as f:
            k=struct.unpack('<4sII',f.read(12))[1];info=json.loads(f.read(k))
        scale=.094*5.9/info['radius'];mid=np.array(info['center'])*FLIP
        while len(cams)<n:
            R=axes(rng.uniform(-180,180),np.degrees(np.arcsin(rng.uniform(-.55,.7))))
            d=np.exp(rng.uniform(np.log(.42),np.log(1.7)));off=rng.normal(0,.16,2)
            cams.append((mid-R@np.array([off[0],off[1],d])/scale,R))
    while len(cams)<n:
        if name=='Haus':
            r=3.2 if len(cams)%3 else 1.3
            e=np.array([-2,1,3.4641])+[rng.uniform(-r,r),rng.uniform(-.6,.7),rng.uniform(-r,r)]
            to=np.array([.5,.5,0])-e;R=axes(np.degrees(np.arctan2(to[0],to[2]))+rng.normal(0,55),rng.normal(4,13));gap=.22
        else:
            # Half along the courtyard side of the nave, half close to its walls and the grass below them.
            t=rng.uniform(0,1);base=np.array([-8.1+14*t,2.1,-9.5+6*t])
            if len(cams)%2:e=base+[rng.normal(0,1.6),rng.uniform(-.9,.9),rng.normal(0,1.6)];R=axes(rng.normal(0,48),rng.normal(-5,15))
            else:e=base+[rng.normal(0,.8),rng.uniform(-1.1,.5),rng.uniform(1.,5.)*(1-.55*t)];R=axes(rng.normal(0,40),rng.normal(14,26))
            gap=.3
        p=torch.tensor(e*FLIP,dtype=torch.float32,device=dev)
        if ((solid-p).norm(dim=1)<gap).sum()>60:continue
        cams.append((e,R))
    return [Camera(e*FLIP,R.T*[[1],[-1],[1]]*[1,-1,1]) for e,R in cams]

def image(model,cuts,cam,budget):
    pick,used=cuts.plan(cam,budget)
    with torch.no_grad():
        q=model.take(model.ids(pick));q['alpha']=torch.sigmoid(q['alpha'])
        return (render(q,cam).clamp(0,1).permute(1,2,0).cpu().numpy()[:,:,::-1]*255+.5).astype('u1')
def score(ref,im):
    g,h=gradient(ref),gradient(im);m=g>12
    return cv2.PSNR(ref,im),100*np.minimum(g[m],h[m]).sum()/g[m].sum()

def main(name,out,steps=None,source=None,budgets=(57000,100000,150000)):
    cfg=SCANS[name];torch.manual_seed(0);rng=np.random.default_rng(5)
    a=Archive(source or root/'outputs'/cfg['file'])
    # Extra levels keep the viewing limits of their detail class. The last level of a five-class scan has its own.
    tiers=a.h.get('tiers') or list(range(a.levels));reach=[cfg['reach'][t] for t in tiers]
    cuts=Cuts(a,reach);model=Model(a,a.levels-1)
    print(name,'levels',a.counts.sum(1).tolist(),'GB',round(torch.cuda.memory_allocated()/1e9,2),flush=True)
    s=int(model.first[-2]);solid=model.p['xyz'][s:][(model.p['alpha'][s:,0]>0)][::1 if name!='Church' else 6]
    cams=cameras(name,cfg['views'],solid,rng);del solid
    tests=[(Camera(*pose(name,t+f/72)),cv2.imread(str(root/f'outputs/QuestSilk/ref{name}-{j}-{f}.png'))) for j,t in enumerate((0,5.4,13.6)) for f in (0,24,48)]
    def check(m,at=(57000,)):return [[b]+np.mean([score(ref,image(m,cuts,c,b)) for c,ref in tests],0).round(2).tolist() for b in at]
    print('before',check(model,budgets),flush=True)
    train(model,cuts,cams,steps or cfg['steps'],cfg['budget'],check=check)
    print('after',check(model,budgets),flush=True)
    save(model,out,dict(fitted=1));print('saved',out,Path(out).stat().st_size,flush=True)
if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('scan',choices=list(SCANS));p.add_argument('out');p.add_argument('--steps',type=int);p.add_argument('--source')
    o=p.parse_args();main(o.scan,o.out,o.steps,o.source)
