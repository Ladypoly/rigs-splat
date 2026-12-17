"""Topology-aware Gaussian seeding, persistent barycentric bindings and pose evaluation."""
from pathlib import Path
import numpy as np
import json

ROOT=Path('outputs/SurfaceStudy')


def read(path):
    return json.loads(path.read_text('utf8'))


def unit(x):
    return x/np.maximum(np.linalg.norm(x,axis=1,keepdims=True),1e-12)


def surface(p,faces):
    a,b,c=p[faces].transpose(1,0,2)
    cross=np.cross(b-a,c-a)
    area=.5*np.linalg.norm(cross,axis=1)
    n=np.zeros_like(p)
    # Angle-weighted normals keep a small adjacent triangle from changing the smoothing.
    face=unit(cross)
    for k,(u,v) in enumerate(((b-a,c-a),(c-b,a-b),(a-c,b-c))):
        angle=np.arccos(np.clip((unit(u)*unit(v)).sum(1),-1,1))
        for j in range(3):
            n[:,j]+=np.bincount(faces[:,k],angle*face[:,j],minlength=len(p))
    return area,unit(n)


def interp(a,vertices,bary):
    return np.einsum('ijk,ij->ik',a[vertices],bary)


def seed(root):
    mesh=np.load(root/'geometry.npz')
    p,f,reg=mesh['p'],mesh['faces'],mesh['regions']
    areas=[]
    normals=[]
    for xyz in p:
        a,n=surface(xyz,f)
        areas.append(a)
        normals.append(n)
    areas=np.array(areas)
    avg=np.sqrt(areas.mean(0)*np.quantile(areas,.95,axis=0))
    dist=np.linalg.norm(p[0,f].mean(1)-[0,-1.3,3],axis=1)
    pitch=np.array([0,.0165,.010,.008,.009,.012,.008,.010,.012,.029])[reg]
    pitch[reg==9]*=np.clip(dist[reg==9]/6,1,2.7)
    div=np.clip(np.rint(np.sqrt(avg)/pitch),1,64).astype(int)
    # Each small triangle gets its centroid. Quantized barycentric weights always sum to 255.
    ids=[]; weights=[]
    for k in np.unique(div):
        idx=np.flatnonzero(div==k)
        i,j=np.triu_indices(k)
        a=np.column_stack([i,k-1-j])
        w=np.vstack([(a+1/3)/k,(a[i!=j]+2/3)/k])
        w=np.rint(w*255).astype('i4')
        assert len(w)==k*k and w.sum(1).max()<=255
        ids.append(np.repeat(idx,k*k))
        weights.append(np.tile(w,(len(idx),1)))
    ids=np.concatenate(ids)
    weights=np.concatenate(weights)
    order=np.argsort(ids,kind='stable')
    ids,weights=ids[order],weights[order]
    uv=np.column_stack([weights,255-weights.sum(1)]).astype('u1')
    np.savez(root/'support.npz',ids=ids,uv=uv,normal=np.array(normals),areas=areas,div=div)
    print('Seeded',len(ids),np.bincount(reg[ids]),flush=True)


class Model:
    def __init__(self,root=ROOT):
        g=np.load(root/'geometry.npz')
        s=np.load(root/'support.npz')
        self.p,self.f,self.reg=g['p'],g['faces'],g['regions']
        self.ids,self.uv,self.normals,self.areas,self.div=(s[x] for x in ('ids','uv','normal','areas','div'))
        self.bary=self.uv.astype('f4')/255
        self.tri=self.f[self.ids]
        self.region=self.reg[self.ids]

    def pose(self,i):
        center=interp(self.p[i],self.tri,self.bary)
        normal=unit(interp(self.normals[i],self.tri,self.bary))
        length=(np.sqrt(self.areas[i])/self.div)[self.ids].astype('f4')
        return center,normal,length


if __name__=='__main__':
    seed(ROOT)
