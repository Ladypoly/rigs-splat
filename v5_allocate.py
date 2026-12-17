"""Reassign low-contribution splats using visible training residuals, keeping v4 IDs."""
import numpy as np
import torch
from detail_train import model, ROOT, OUT, read, pose, visibility, tensor, Reader, report
from pathlib import Path

DEST=Path('outputs/V5')
DEST.mkdir(exist_ok=True,parents=True)

@torch.no_grad()
def residuals(m,d):
    mat=tensor(d['materials']).int()
    atlas=(tensor(d['atlas']).clamp(0,6)/6).sqrt().mul(255).round()/255
    clip=Reader('outputs/Progressive/Perch.rigs').meta
    err=tensor(np.zeros(len(mat)))
    cover=err.clone()
    gain=tensor(d['gains'])
    for i,t in enumerate(read(ROOT/'info.json')['train']):
        report('RIGS v5 | Measuring residuals',f'Training pose {i+1}/6. Measuring each splat’s contribution to the error across 32 views. Keeping all comparison cameras out of training.')
        geometry=pose(m,t,d)
        base=tensor(d['colors'][i])
        for cam in read(ROOT/'train'/str(t)/'rig.json')['cameras']:
            target=np.load(OUT/'train'/f"{t}-{cam['name']}.npy")
            vis,src,dst,w,ref,probe=visibility(cam,target,geometry,clip,atlas,mat)
            signal=(base[vis]+gain[vis,None]*probe).clamp(1e-6,1)
            rgb=torch.where(signal<.0031308,12.92*signal,1.055*signal.pow(1/2.4)-.055)
            image=torch.zeros_like(ref).index_add_(0,dst,w[:,None]*rgb[src])
            loss=(image-ref).square().mean(1).clamp_max(.12)
            ids=vis[src]
            err.index_add_(0,ids,w*loss[dst])
            cover.index_add_(0,ids,w)
        print('Training residual pose',t,err.sum().item(),flush=True)
    np.savez(DEST/'errors.npz',err=err.cpu().numpy(),cover=cover.cpu().numpy())


def allocate():
    d=dict(np.load(OUT/'protected-32.npz'))
    m=model()
    if not (DEST/'errors.npz').exists():
        residuals(m,d)
    e=np.load(DEST/'errors.npz')
    err,cover=e['err'],e['cover']
    face,uv=d['face'],d['uv']
    mesh=face<len(m.reg)
    count=np.bincount(face)
    score=err+.002*cover
    # Keep at least 75% of each donor face, including unseen back sides.
    eligible=np.flatnonzero(mesh & (count[face]>=4) & (d['materials']!=2))
    order=eligible[np.lexsort((score[eligible],face[eligible]))]
    start=np.maximum.accumulate(np.where(np.r_[True,np.diff(face[order])!=0],np.arange(len(order)),0))
    candidates=order[np.arange(len(order))-start<count[face[order]]//4]
    donor=candidates[np.argsort(score[candidates])[:6500]]
    # Split along an edge with room to move in both directions inside the triangle.
    triangles=m.p[0,m.f[face]]
    edges=np.array([[0,1],[0,2],[1,2]])
    lengths=np.linalg.norm(triangles[:,edges[:,0]]-triangles[:,edges[:,1]],axis=2)
    room=uv[:,edges].min(2)
    axis=(lengths*room).argmax(1)
    ii=np.arange(len(face))
    radius=12.64*np.sqrt(.5*np.linalg.norm(np.cross(triangles[:,1]-triangles[:,0],triangles[:,2]-triangles[:,0]),axis=1))/d['div']
    step=np.minimum(room[ii,axis],np.rint(.55*radius*255/np.maximum(lengths[ii,axis],1e-9))).astype(int)
    ok=mesh & (step>=2) & (step*lengths[ii,axis]>radius*55)
    ok[donor]=False
    priority=err/np.sqrt(cover+5)
    src=np.flatnonzero(ok)
    src=src[np.argsort(-priority[src])[:len(donor)]]
    assert len(src)==len(donor)>0
    for k in ['face','uv','div','materials','gains']:
        d[k][donor]=d[k][src]
    d['colors'][:,donor]=d['colors'][:,src]
    for j,sign in enumerate([1,-1]):
        corner=edges[axis[src],j]
        uv[src,corner]+=sign*step[src]
        uv[donor,corner]-=sign*step[src]
    d['div'][np.r_[donor,src]]=np.rint(d['div'][np.r_[donor,src]]*1.22).clip(1,255)
    assert uv.min()>=0 and np.all(uv.sum(1)==255) and len(uv)==200000
    d['by_part']=np.bincount(np.r_[m.reg, np.full(len(m.f)-len(m.reg),10)][face],minlength=11)
    print('Reassigned',len(src),'mean donor and recipient residual',err[donor].mean(),err[src].mean(),d['by_part'],flush=True)
    np.savez(DEST/'allocated.npz',**d,donor=donor,src=src)

if __name__=='__main__':allocate()
