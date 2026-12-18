"""Collect visible multi-camera observations in scene-linear light. Held-out views are never read."""
import os
os.environ['OPENBLAS_NUM_THREADS']='1'
import numpy as np
import OpenEXR
from surface_model import Model,ROOT,read,unit
from progress import report


def channels(path):
    with OpenEXR.File(str(path),separate_channels=True) as f:
        return {k.partition('.')[2]:v.pixels for part in f.parts for k,v in part.channels.items()}


def observe(cam,folder,model,pose):
    p,n,length=pose
    c2w=np.array(cam['c2w'],'f4')
    xyz=(p-c2w[:3,3])@c2w[:3,:3]
    z=-xyz[:,2]
    inv=cam['fx']/z.clip(.0001)
    x=np.floor(cam['cx']+xyz[:,0]*inv).astype('i4')
    y=np.floor(cam['cy']-xyz[:,1]*inv).astype('i4')
    d=channels(folder/cam['name']/'000000.exr')
    depth=d['Depth.Z']
    h,w=depth.shape
    k=np.flatnonzero((z>0)&(x>=0)&(x<w)&(y>=0)&(y<h))
    coords=y[k],x[k]
    # Check occlusion, object identity, and pixel coverage before touching color.
    error=np.abs(depth[coords]-z[k])
    tol=np.clip(z[k]/cam['fx']*1.35,.006,.105)
    k=k[(error<tol)&(d['Combined.A'][coords]>.985)&(d['Object Index.X'][coords]==model.region[k])]
    eye=unit(c2w[:3,3]-p[k])
    facing=(n[k]*eye).sum(1)
    keep=facing>.15
    k,eye,facing=k[keep],eye[keep],facing[keep]
    coords=y[k],x[k]
    def sample(key,axes='RGB'):
        return np.stack([d[key+'.'+a][coords] for a in axes],axis=1)
    albedo=sample('Glossy Color')
    direct=sample('Glossy Direct')*albedo
    indirect=sample('Glossy Indirect')*albedo
    base=(sample('Combined')-direct-indirect).clip(0,2)
    normal=unit(sample('Normal','XYZ'))
    quality=(n[k]*normal).sum(1)
    weight=facing**1.5*np.clip((quality-.2)*1.5,0,1)
    refl=2*facing[:,None]*n[k]-eye
    # Return the full reflected direction for training a low-frequency environment and sun response.
    return k,weight,base,direct,indirect,refl,facing,quality


def collect(model,root,kind,i):
    folder=root/kind/str(i)
    assert (folder/'complete').is_file(),folder
    info=read(folder/'rig.json')
    pose=model.pose(i)
    count=len(model.ids)
    accum=np.zeros((count,5),'f4')
    samples=[]
    rng=np.random.default_rng(i)
    for j,c in enumerate(info['cameras']):
        k,w,rgb,direct,indirect,refl,facing,quality=observe(c,folder,model,pose)
        accum[k,:3]+=rgb*w[:,None]
        accum[k,3]+=w
        accum[k,4]+=(w>.03)
        valid=np.flatnonzero((w>.02)&(quality>.7))
        take=rng.choice(valid,min(len(valid),24000),replace=False)
        samples.append(np.column_stack([k[take],w[take],direct[take],indirect[take],refl[take],facing[take]]).astype('f4'))
        if j%8==0:
            print(kind,i,j,len(k),np.bincount(model.region[k],minlength=10),flush=True)
    np.savez(root/f'{kind}-{i}.npz',base=accum,samples=np.concatenate(samples))


if __name__=='__main__':
    m=Model()
    for kind,idx in [('train',i) for i in read(ROOT/'info.json')['train']]+[('wide',0)]:
        if (ROOT/f'{kind}-{idx}.npz').exists():continue
        report('Fitting visible surfaces',f'Verifying depth, surface normals and object labels at pose {idx+1}, {kind} views.')
        collect(m,ROOT,kind,idx)
