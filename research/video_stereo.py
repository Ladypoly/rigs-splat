"""Calibrated patch stereo and persistent surface tracking from masked color videos."""
import argparse, json
from pathlib import Path
import cv2
import numpy as np
from scipy.spatial import cKDTree
from recorded_capture import Camera, hull, unit
from progress import report

PILOT=Path('outputs/CameraPilot/take.json')
OUT=Path('outputs/Stereo')
PATCHES=20000


def tangent(n):
    x=unit(np.cross(n,np.eye(3,dtype='f4')[np.abs(n).argmin(1)]))
    return x,np.cross(n,x)


def distribute(p,f,n,count,pitch):
    """Cover the carved surface using area sampling and constrained Lloyd relaxation."""
    rng=np.random.default_rng(128)
    tri=p[f]
    areas=np.linalg.norm(np.cross(tri[:,1]-tri[:,0],tri[:,2]-tri[:,0]),axis=1)*.5
    scale=np.sqrt(areas.sum()/count)
    size=14*count
    cdf=np.cumsum(areas,dtype='f8')
    ids=np.searchsorted(cdf,(np.arange(size)+rng.random(size))*cdf[-1]/size)
    w=rng.exponential(size=(size,3))
    w=(w/w.sum(1,keepdims=True)).astype('f4')
    cloud=(tri[ids]*w[:,:,None]).sum(1)
    norm=unit((n[f[ids]]*w[:,:,None]).sum(1))
    features=np.column_stack([cloud,norm*scale*.42])
    idx=rng.choice(size,count,replace=False)
    for _ in range(5):
        _,cells=cKDTree(features[idx]).query(features,workers=6)
        num=np.bincount(cells,minlength=count)
        mean=np.column_stack([np.bincount(cells,x,minlength=count)/num.clip(1) for x in features.T])
        cost=np.linalg.norm(features-mean[cells],axis=1)
        sorted_ids=np.lexsort((cost,cells))
        idx[num>0]=sorted_ids[(num.cumsum()-num)[num>0]]
    return cloud[idx],norm[idx],scale,cloud


def weights(cams,p,n,cloud,pitch):
    """Discard occluded rays using a conservative depth buffer of the surface."""
    values=[]
    for c in cams:
        u,v,z,ok=c.project(cloud)
        depth=np.full((c.h,c.w),np.inf,'f4')
        np.minimum.at(depth,(v[ok],u[ok]),z[ok])
        depth=cv2.erode(depth,np.ones((5,5),'u1'))
        u,v,z,ok=c.project(p)
        incidence=(unit(c.origin-p)*n).sum(1)
        values.append((ok & (z<=depth[v,u]+pitch*2.3) & (c.distance[v,u]<2.1))*incidence.clip(0,1))
    return np.array(values,dtype='f4').T.copy()


def project(c,p):
    xyz=(p-c.origin.astype('f4'))@c.proj
    return xyz[...,:2]/xyz[...,2:].clip(.001)


def sample(c,p):
    xy=project(c,p).reshape(-1,2)
    return cv2.remap(c.image,xy.reshape(-1,1,2),None,cv2.INTER_LINEAR).reshape(-1,3)


def stereo(cams,p,n,hits,pitch):
    # Local plane sweep. Compare the same 3D texels across up to five cameras
    # at each hypothesis, using a mix of normalized gradients and RGB differences.
    x,y=tangent(n)
    offsets=np.linspace(-3.5,.75,35,dtype='f4')*pitch
    steps=np.array([[0,0],[1,0],[-1,0],[0,1],[0,-1],[1,1],[1,-1],[-1,1],[-1,-1]],'f4')
    shift=(steps[:,0,None]*x[:,None]+steps[:,1,None]*y[:,None])*pitch*.54
    best=np.argsort(-hits,axis=1)[:,:5]
    scores=np.take_along_axis(hits,best,axis=1)
    cost=np.zeros((len(p),len(offsets)),'f4')
    valid=np.zeros_like(cost)
    for start in range(0,len(p),1024):
        span=slice(start,start+1024)
        centers=p[span,None]+n[span,None]*offsets[None,:,None]
        patch=centers[:,:,None]+shift[span,None]
        desc=np.zeros((len(centers),5,len(offsets),12),'f4')
        support=np.zeros(desc.shape[:3],'f4')
        for j,c in enumerate(cams):
            row,k=np.where((best[span]==j)&(scores[span]>.24))
            if not len(row):continue
            uv=project(c,patch[row]).reshape(len(row),-1,2)
            tex=cv2.remap(c.feature,uv,None,cv2.INTER_LINEAR).reshape(len(row),len(offsets),9,4)
            luma=tex[:,:,:,:3].mean(3)
            grad=luma-luma.mean(2,keepdims=True)
            desc[row,k,:,:9]=grad/(grad.std(2,keepdims=True)+.044)
            desc[row,k,:,9:]=tex[:,:,:,:3].mean(2)*4
            support[row,k]=(tex[:,:,0,3]>.6)*(tex[:,:,:,3].mean(2)>.72)*scores[span][row,k,None]
        for j in range(1,5):
            pair=support[:,0]*support[:,j]
            delta=desc[:,0]-desc[:,j]
            diff=np.minimum(.75,np.mean(np.abs(delta),axis=2))
            cost[span]+=pair*diff
            valid[span]+=pair
    cost/=valid.clip(.01)
    cost+=.027*(offsets[None]/pitch)**2
    cost+=.12*(1-valid/valid.max(1,keepdims=True).clip(.01))
    cost[valid<.08]=10
    ix=cost.argmin(1)
    reliable=(cost.min(1)<.47)&(scores[:,1]>.24)
    raw=np.where(reliable,offsets[ix],0)
    # Robust neighborhood consensus on surfaces with compatible normals.
    dist,near=cKDTree(np.column_stack([p,n*pitch])).query(np.column_stack([p,n*pitch]),k=8)
    w=np.exp(-.5*(dist/(pitch*1.6))**2)*reliable[near]
    mean=(raw[near]*w).sum(1)/w.sum(1).clip(.01)
    delta=np.where(reliable,.58*raw+.42*mean,.3*mean)
    refined=(p+n*delta[:,None]).astype('f4')
    d=refined[near]-refined[:,None]
    cov=d.transpose(0,2,1)@d
    fitted=np.linalg.eigh(cov)[1][:,:,0]
    fitted*=np.sign((fitted*n).sum(1,keepdims=True))
    normal=unit(n+.65*fitted)
    return refined,normal,reliable,delta


def frame(cams,spec,grid=None):
    extent=np.asarray(spec['size'],float)
    low=np.asarray(spec['center'])-extent/2
    verts,faces,norm,pitch=hull(cams,low,extent,grid or spec.get('grid',256),spec.get('allowed_misses',0),
        margin=spec.get('stereo_margin',.72),min_views=spec.get('min_views'))
    p,n,scale,cloud=distribute(verts,faces,norm,PATCHES,pitch)
    hits=weights(cams,p,n,cloud,pitch)
    q,n,good,delta=stereo(cams,p,n,hits,pitch)
    hits=weights(cams,q,n,cloud,pitch)
    rgb=np.zeros_like(q)
    total=np.zeros(len(q),'f4')
    for j,c in enumerate(cams):
        u,v,z,ok=c.project(q)
        w=hits[:,j]**3*c.mask[v,u]*ok
        rgb+=w[:,None]*sample(c,q)
        total+=w
    seen=total>.005
    if not seen.any():raise ValueError('No supported patches, check camera poses')
    rgb/=total.clip(.005)[:,None]*255
    rgb[~seen]=rgb[seen][cKDTree(q[seen]).query(q[~seen])[1]]
    return dict(p=q,n=n,rgb=rgb,weights=hits,scale=scale,stereo=good,delta=delta,hull=p)


def read_take(manifest):
    s=json.loads(manifest.read_text('utf8'))
    cams=[]
    if not 1<=s['frames']<=64 or len(s['cameras'])<3 or s.get('grid',256) not in (64,128,256):
        raise ValueError('Expected 1–64 aligned frames, 3+ cameras and grid 64, 128 or 256')
    try:
        for record in s['cameras']:
            cams.append(Camera(record,manifest.parent,s['fps'],s['frames']))
        if np.linalg.matrix_rank(np.diff([c.origin for c in cams],axis=0),tol=1e-5)<2:
            raise ValueError('Camera centers must be non-collinear')
        for t in range(s['frames']):
            for c in cams:
                c.advance()
                c.feature=np.dstack([c.image.astype('f4')/255,c.mask])
            yield t,cams,s
    finally:
        for c in cams:
            for v in c.streams:v.release()


def reconstruct(manifest,out,grid=None):
    out.mkdir(parents=True,exist_ok=True)
    for t,cams,s in read_take(manifest):
        report('Recorded v5 | Multiview stereo',f"Pose {t+1}/{s['frames']} on a {grid or s.get('grid',256)}-cell grid per axis. Testing 35 depths per surface patch.")
        d=frame(cams,s,grid)
        print(t,'spacing',d['scale'],'stereo support',d['stereo'].mean(),'shift',np.percentile(d['delta'],[5,50,95]),flush=True)
        np.savez(out/f'stereo-{t}.npz',**d,grid=grid or s.get('grid',256))
        np.save(out/f'gray-{t}.npy',np.stack([cv2.cvtColor(c.image,cv2.COLOR_RGB2GRAY) for c in cams]))


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('manifest',type=Path,nargs='?',default=PILOT)
    parser.add_argument('out',type=Path,nargs='?',default=OUT)
    parser.add_argument('--grid',type=int,choices=(64,128,256,384,512))
    args=parser.parse_args()
    reconstruct(args.manifest,args.out,args.grid)
