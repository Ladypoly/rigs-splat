"""One-to-one multiview surface tracking, with explicit breaks on weak matches."""
from pathlib import Path
import json
import cv2
import numpy as np
from scipy.spatial import cKDTree
from video_stereo import PILOT,OUT,read_take,project,unit,tangent,PATCHES,report


def predict(cams,prev,images,now):
    p=prev['p']
    a=np.zeros((len(p),len(cams),2,3),'f4')
    b=np.zeros(a.shape[:-1],'f4')
    w=np.zeros(a.shape[:2],'f4')
    params=dict(winSize=(21,21),maxLevel=4,criteria=(3,24,.02))
    for j,c in enumerate(cams):
        ids=np.where(prev['weights'][:,j]>.18)[0]
        if len(ids)==0:continue
        uv=project(c,p[ids]).copy()
        stop,ok,err=cv2.calcOpticalFlowPyrLK(images[j],now[j],uv,None,**params)
        back,good,_=cv2.calcOpticalFlowPyrLK(now[j],images[j],stop,None,**params)
        fb=np.linalg.norm(uv-back,axis=1)
        keep=(ok.ravel()>0)&(good.ravel()>0)&(fb<1.6)&(err.ravel()<27)
        sub=ids[keep]
        q=stop[keep]
        # Equations for a displaced point on the observed ray, in pixel units.
        r=(p[sub]-c.origin)@c.proj
        a[sub,j]=(c.proj[:,:2].T-q[:,:,None]*c.proj[:,2])/r[:,2:,None]
        b[sub,j]=q-uv[keep]
        w[sub,j]=prev['weights'][sub,j]/(1+fb[keep]+err[keep,0]/20)
    prior=np.zeros_like(p)
    weight=w
    eye=np.eye(3,dtype='f4')
    for _ in range(4):
        gram=np.einsum('nvij,nvik,nv->njk',a,a,weight)
        rhs=np.einsum('nvij,nvi,nv->nj',a,b,weight)
        reg=12/(prev['scale']/.075)**2
        diff=np.linalg.solve(gram+reg*eye,(rhs+prior*reg)[:,:,None])[:,:,0]
        residual=np.linalg.norm((a@diff[:,None,:,None])[...,0]-b,axis=2)
        weight=w/(1+(residual/2.5)**2)
    supported=(weight>.08).sum(1)>=2
    # Propagate motion into low-texture patches, restricted by 3D proximity and normal.
    s=prev['scale']
    features=np.column_stack([p,s*1.6*prev['n']])
    dist,near=cKDTree(features).query(features,k=18,workers=6)
    confidence=weight.sum(1).clip(0,2)*np.where(supported,1,.10)
    wc=confidence[near]*np.exp(-.5*(dist/(1.85*s))**2)
    smooth=(wc[:,:,None]*diff[near]).sum(1)/wc.sum(1).clip(.05)[:,None]
    predicted=p+np.where(supported[:,None],.72*diff+.28*smooth,smooth)
    return predicted.astype('f4'),supported


def assign(pred,prev,cur):
    step=prev['scale']
    x=np.column_stack([pred,prev['n']*step,prev['rgb']*step*2.6])
    y=np.column_stack([cur['p'],cur['n']*step,cur['rgb']*step*2.6])
    left=np.arange(len(pred))
    right=left.copy()
    result=np.empty(len(left),'i4')
    # Resolve competing matches by mutual nearest neighbors until every slot is filled.
    for _ in range(32):
        ab=cKDTree(y[right]).query(x[left],workers=4)[1]
        ba=cKDTree(x[left]).query(y[right],workers=4)[1]
        match=ba[ab]==np.arange(len(left))
        result[left[match]]=right[ab[match]]
        used=np.zeros(len(right),bool)
        used[ab[match]]=True
        left,right=left[~match],right[~used]
        if len(left)==0:break
    if len(left):result[left]=right
    assert len(np.unique(result))==len(pred)
    error=np.linalg.norm(pred-cur['p'][result],axis=1)
    agree=(prev['n']*cur['n'][result]).sum(1)
    keep=(error<2*step)&(agree>.18)&(np.linalg.norm(prev['rgb']-cur['rgb'][result],axis=1)<.38)
    return result,keep,error


def track(manifest,out):
    log=[];frames=[];axes=[];links=[]
    for t,cams,s in read_take(manifest):
        report('Recorded v5 | Tracking the surface',f"Pose {t+1}/{s['frames']}. Checking forward and backward image motion and matching 20,000 patches in 3D.")
        raw=dict(np.load(out/f'stereo-{t}.npz'))
        now=np.load(out/f'gray-{t}.npy')
        if t==0:
            order=np.arange(PATCHES)
            axis=tangent(raw['n'])[0]
            link=np.ones(PATCHES,bool)
        else:
            pred,observed=predict(cams,prev,images,now)
            order,link,error=assign(pred,prev,raw)
            n=raw['n'][order]
            # Project previous axis into the new tangent plane, preserving roll through motion.
            axis=axes[-1]-(axes[-1]*n).sum(1,keepdims=True)*n
            use=link & (np.linalg.norm(axis,axis=1)>.25)
            axis=np.where(use[:,None],unit(axis),tangent(n)[0])
            log.append(dict(frame=t,multiview=int(observed.sum()),links=int(link.sum()),
                direct_links=int((link&observed).sum()),breaks=int((~link).sum()),
                median_prediction_error=float(np.median(error))))
            print(log[-1],flush=True)
        prev={k:v[order] if v.ndim else v for k,v in raw.items()}
        images=now
        frames.append(prev);axes.append(axis);links.append(link)
    d={k:np.stack([f[k] for f in frames]) for k in frames[0]}
    links=np.array(links)
    # A reset creates a new physical track ID even when a storage slot is reused.
    ids=np.arange(PATCHES)[None]+PATCHES*np.cumsum(~links,axis=0)
    np.savez(out/'tracks.npz',**d,axis=axes,links=links,ids=ids)
    stats=dict(patches=PATCHES,frames=len(frames),steps=log,uninterrupted=int(links.all(0).sum()),
               stereo_fraction=float(d['stereo'].mean()),median_abs_shift=float(np.median(abs(d['delta']))))
    (out/'tracking.json').write_text(json.dumps(stats,indent=2))
    print(stats['uninterrupted'],'continuous patches',stats['stereo_fraction'],'stereo support')

if __name__=='__main__':
    import sys
    track(*map(Path,sys.argv[1:]) if len(sys.argv)>1 else (PILOT,OUT))
