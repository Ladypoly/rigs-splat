"""Learn RGS5 from stereo tracks using only the supplied videos, masks and calibration."""
from types import SimpleNamespace
from pathlib import Path
import argparse
import numpy as np
import cv2
import torch
from video_stereo import PILOT,OUT,read_take,unit,project,PATCHES,report
from detail_train import visibility,pose,tensor
from v5_train import basis,cache,optimize


def linear(rgb):
    return np.where(rgb<=.04045,rgb/12.92,((rgb+.055)/1.055)**2.4)


def camera(c,src):
    k=src['K']
    return dict(c2w=c.view['c2w'],fx=k[0][0],fy=k[1][1],cx=k[0][2]+.5,cy=k[1][2]+.5,near=.02)


def image(c):
    target=c.feature.copy()
    target[:,:,:3]*=target[:,:,3:]
    return target


def geometry(tracks):
    center,n,axis=tracks['p'],tracks['n'],tracks['axis']
    side=np.cross(n,axis)
    r=tracks['scale'].astype('f4')[:,None,None]*1.24
    p=np.stack([center+r*axis,center+r*(-.5*axis+.8660254*side),center+r*(-.5*axis-.8660254*side)],2)
    return SimpleNamespace(p=p.reshape(len(p),-1,3),normals=np.repeat(n,3,axis=1),
                           f=np.arange(PATCHES*3).reshape(-1,3))


def appearance(manifest,tracks):
    # Collect positive luminance residuals as a function of mirror direction and incidence.
    h,w=48,96
    total=np.zeros((5,h,w,3))
    count=np.zeros((5,h,w))
    for t,cams,s in read_take(manifest):
        p,n=tracks['p'][t],tracks['n'][t]
        ref=linear(tracks['rgb'][t])
        for j,c in enumerate(cams):
            x,y,z,ok=c.project(p)
            weight=tracks['weights'][t,:,j]
            use=ok & c.mask[y,x] & (weight>.22)
            eye=unit(c.origin-p)
            dot=(eye*n).sum(1)
            ray=2*dot[:,None]*n-eye
            u=((np.arctan2(ray[:,1],ray[:,0])/(2*np.pi)+.5)*w).astype(int)%w
            v=((np.arcsin(ray[:,2].clip(-1,1))/np.pi+.5)*h).astype(int).clip(0,h-1)
            layer=np.rint((dot-.2)*5).astype(int).clip(0,4)
            key=layer[use],v[use],u[use]
            residual=(linear(c.image[y[use],x[use]]/255)-ref[use]).clip(0,1)
            np.add.at(total,key,residual**2)
            np.add.at(count,key,1)
    atlas=np.zeros((30,h,w,3),'f4')
    for i in range(5):
        blur=lambda a:cv2.GaussianBlur(a,(5,5),.85)
        atlas[i]=np.sqrt(blur(total[i])/(blur(count[i])[:,:,None]+.75))
    return atlas


def allocate(manifest,model,tracks,clip,atlas):
    # Render one splat per tracked patch and aggregate the v5 training residual.
    d=dict(face=np.arange(PATCHES),uv=np.full((PATCHES,3),85),div=np.full(PATCHES,22))
    mat=tensor(np.zeros(PATCHES)).int()
    err=tensor(np.zeros(PATCHES))
    mass=err.clone()
    for t,cams,s in read_take(manifest):
        report('Recorded v5 | Allocating detail',f"Pose {t+1}/{s['frames']}. Scoring the visible error in the recorded cameras before distributing the 200,000 splats.")
        geom=pose(model,t,d)
        rgb=tensor(tracks['rgb'][t])
        for src,c in zip(s['cameras'],cams):
            vis,ids,pix,w,ref,_=visibility(camera(c,src),image(c),geom,clip,atlas,mat)
            signal=torch.zeros_like(ref).index_add_(0,pix,w[:,None]*rgb[vis[ids]])
            residual=(signal-ref).square().mean(1).clip(0,.15)
            err.index_add_(0,vis[ids],w*residual[pix])
            mass.index_add_(0,vis[ids],w)
    demand=(err/(mass+4).sqrt()).cpu().numpy()
    order=demand.argsort()
    # Six to fourteen samples per patch, shared for its full trajectory.
    counts=np.empty(PATCHES,int)
    counts[order]=np.rint(np.linspace(6,14,PATCHES)).astype(int)
    assert counts.sum()==200000
    return counts,demand


def layout(counts):
    rng=np.random.default_rng(42)
    slots=np.repeat(np.arange(PATCHES),counts)
    lane=np.arange(len(slots))-np.repeat(counts.cumsum()-counts,counts)
    theta=lane*2.39996323+rng.uniform(0,np.pi*2,PATCHES)[slots]
    rad=.49*np.sqrt(lane/counts[slots])
    uv=(1+2*rad[:,None]*np.cos(theta[:,None]-np.arange(3)*2*np.pi/3))*85
    uv=np.rint(uv).astype('i4')
    uv[:,2]=255-uv[:,0]-uv[:,1]
    assert uv.min()>=0 and uv.max()<=255
    order=rng.permutation(len(slots))
    slots=slots[order]
    return slots,uv[order],np.rint(22*np.sqrt(counts[slots])).astype('u1')


def initial_colors(cams,t,model,tracks,face,uv):
    pts=(model.p[t].reshape(-1,3,3)[face]*(uv/255)[:,:,None]).sum(1).astype('f4')
    ref=tracks['rgb'][t,face]
    rgb=ref*.2
    total=np.full(len(face),.2,'f4')
    for j,c in enumerate(cams):
        x,y,z,ok=c.project(pts)
        w=tracks['weights'][t,face,j]**3*c.mask[y,x]*ok
        col=c.image[y,x]/255
        w/=1+12*((col-ref)**2).sum(1)
        rgb+=col*w[:,None]
        total+=w
    return linear((rgb/total[:,None]).clip(0,1))


def train(manifest,out,epochs,control):
    tracks=dict(np.load(out/'tracks.npz'))
    m=geometry(tracks)
    lo=m.p.min((0,1))
    hi=m.p.max((0,1))
    clip=dict(center=((hi+lo)/2).tolist(),radius=float(np.linalg.norm(hi-lo)/2)*1.01)
    report('Recorded v5 | Estimating reflections','Estimating directional lighting from the recorded color differences across cameras.')
    maps=appearance(manifest,tracks)
    atlas=(tensor(maps).clamp(0,6)/6).sqrt().mul(255).round()/255
    if control:
        counts=np.ones(PATCHES,int)
        demand=np.zeros(PATCHES)
    else:
        counts,demand=allocate(manifest,m,tracks,clip,atlas)
    face,uv,div=layout(counts)
    mat=tensor(np.zeros(len(face))).int()
    d=dict(face=face,uv=uv,div=div,materials=np.zeros(len(face),'u1'),atlas=maps,
           gains=np.full(len(face),.6,'f4'),demand=demand,counts=counts)
    data=[];colors=[]
    for t,cams,s in read_take(manifest):
        report('Recorded v5 | Caching visibility',f"Pose {t+1}/{s['frames']}. Projecting {len(face):,} splats in {len(cams)} recorded cameras.")
        colors.append(initial_colors(cams,t,m,tracks,face,uv))
        geom=pose(m,t,d)
        frame=basis(m,d,t,geom[1])
        views=[]
        for src,c in zip(s['cameras'],cams):
            view=cache(camera(c,src),image(c),geom,frame,clip,atlas,mat)
            if torch.cuda.memory_allocated()>8e9:view=tuple(a.cpu().pin_memory() for a in view)
            views.append(view)
        data.append(views)
        print(t,'GPU GB',torch.cuda.memory_allocated()/1e9,flush=True)
    d.update(colors=np.stack(colors),center=clip['center'],radius=clip['radius'])
    links=tensor(tracks['links'][1:,face])
    prefix='control' if control else 'tracked'
    np.savez(out/f'{prefix}-0.npz',**d,params=np.tile([1.,1.,0.,.97],(len(face),1)))
    optimize(data,d,epochs,out,prefix=prefix,links=links)


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('manifest',type=Path,nargs='?',default=PILOT)
    parser.add_argument('out',type=Path,nargs='?',default=OUT)
    parser.add_argument('--control',action='store_true')
    parser.add_argument('--epochs',type=int,default=36)
    args=parser.parse_args()
    train(args.manifest,args.out,args.epochs,args.control)
