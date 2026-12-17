"""Warm-start a denser leaf level from v5. Keep the original proxies intact."""
from pathlib import Path
import numpy as np
DEST=Path('outputs/V6')
BASE=Path('outputs/V5/fit-36.npz')

def allocate(m):
    d=dict(np.load(BASE))
    face,uv=d['face'],d['uv']
    t=m.p[0,m.f[face]]
    edges=np.array([[0,1],[0,2],[1,2]])
    lengths=np.linalg.norm(t[:,edges[:,0]]-t[:,edges[:,1]],axis=2)
    room=uv[:,edges].min(2)
    axis=(lengths*room).argmax(1)
    ii=np.arange(len(face))
    radius=12.64*np.sqrt(.5*np.linalg.norm(np.cross(t[:,1]-t[:,0],t[:,2]-t[:,0]),axis=1))/d['div']
    step=np.minimum(room[ii,axis],np.rint(.62*radius*255/np.maximum(lengths[ii,axis],1e-9))).astype(int)
    split=(face<len(m.reg)) & (step>=1) & (step*lengths[ii,axis]>radius*42)
    shift=np.zeros_like(uv)
    for k in (0,1):
        shift[ii,edges[axis,k]]=step*(1-2*k)*split
    parent=np.repeat(ii,1+split)
    child=split[parent]
    signs=np.where(np.r_[False,np.diff(parent)==0],-1,1)
    out={k:d[k][parent] for k in ['face','materials','gains','params','div']}
    out.update(uv=uv[parent]+shift[parent]*signs[:,None],parent=parent,atlas=d['atlas'],colors=d['colors'][:,parent])
    out['div'][child]=np.rint(out['div'][child]*1.33).clip(1,255)
    assert out['uv'].min()>=0 and np.all(out['uv'].sum(1)==255)
    print('Dense leaves',len(parent),flush=True)
    return out

def train(mobile=False):
    from v5_train import torch,model,basis,tensor,Reader,pose,cache,read,OUT,ROOT,report,optimize
    m=model()
    if mobile:
        from rigs2 import layer_ids
        ids=np.sort(np.concatenate(layer_ids(200000)[:2]))
        base=np.load(BASE)
        d={k:base[k][ids] for k in ('face','uv','div','materials','params','gains')}
        d.update(colors=base['colors'][:,ids],atlas=base['atlas'],parent=ids)
        d['div']/=2  # match the player's 1/4 density footprint
    else:
        d=allocate(m)
    mat=tensor(d['materials']).int()
    atlas=(tensor(d['atlas']).clamp(0,6)/6).sqrt().mul(255).round()/255
    clip=Reader('outputs/Progressive/Perch.rigs').meta
    data=[]
    for i,t in enumerate(read(ROOT/'info.json')['train']):
        report('RIGS v6 | Caching visibility',f'Training pose {i+1}/6 with {len(mat):,} leaves. Checking occlusion at two focal lengths.')
        geom=pose(m,t,d)
        frame=basis(m,d,t,geom[1])
        views=[]
        cameras=range(32) if mobile else [0,2,4,6,8,11,14,17,20,24]
        for folder,cacheDir,indices in [(ROOT,OUT,cameras),(DEST,DEST,range(14))]:
            cams=read(folder/'train'/str(t)/'rig.json')['cameras']
            for j in indices:
                c=cams[j]
                image=np.load(cacheDir/'train'/f"{t}-{c['name']}.npy")
                v=cache(c,image,geom,frame,clip,atlas,mat)
                if torch.cuda.memory_allocated()>6.5e9:
                    v=tuple(x.cpu().pin_memory() for x in v)
                views.append(v)
        data.append(views)
        print('cache',t,torch.cuda.memory_allocated()/1e9,'GB',flush=True)
    optimize(data,d,36 if mobile else 48,DEST,prefix='mobile' if mobile else 'dense',warm=True)

if __name__=='__main__':
    import sys
    if '--targets' in sys.argv:
        import detail_targets as targets
        targets.ROOT=targets.OUT=DEST
        with targets.ThreadPoolExecutor(max_workers=4) as pool:
            for t in targets.read(Path('outputs/SurfaceStudy/info.json'))['train']:
                cams=targets.read(DEST/'train'/str(t)/'rig.json')['cameras']
                list(pool.map(targets.export,[(t,c) for c in cams]))
    else:train('--mobile' in sys.argv)
