"""RGS6. Index v5 proxies by space, then page the fitted children separately."""
from pathlib import Path
import numpy as np
from temporal import read_blocks
from rigs import pack,unpack,write_blocks
from rigs2 import layer_ids
from v5_codec import ellipses
from v6_train import DEST,BASE
from detail_model import model
from progress import report
from viewer import standalone

GROUP=64
PAGE=16

def partition(x):
    order=np.arange(len(x))
    def visit(lo,hi):
        if hi-lo<=GROUP:return
        i=order[lo:hi]
        axis=np.ptp(x[i],axis=0).argmax()
        mid=((hi-lo)//GROUP//2)*GROUP
        order[lo:hi]=i[np.argpartition(x[i,axis],mid)]
        visit(lo,lo+mid)
        visit(lo+mid,hi)
    assert len(x)%GROUP==0
    visit(0,len(x))
    return order

def records(a,d):
    rows=a[d['parent']].copy()
    rows[:,10]=np.rint(d['gains']*128).clip(0,255)
    rgb=np.rint(np.sqrt(d['colors'].clip(0,1))*255).astype('u1').transpose(1,0,2).copy()
    rgb[:,:,0]-=rgb[:,:,1]
    rgb[:,:,2]-=rgb[:,:,1]
    rgb[:,1:]=rgb[:,1:]-rgb[:,:1]
    rows[:,11:-4]=rgb.reshape(len(rows),-1)
    rows[:,-4:]=ellipses(d['params'])
    return rows

def encode():
    d=dict(np.load(DEST/'dense-48.npz'))
    proxy=dict(np.load(BASE))
    scene=model()
    meta,b=read_blocks(BASE.with_suffix('.rigs'),5)
    n=meta['count']
    stride=15+3*len(meta['keyframes'])
    a=np.empty((n,stride),'u1')
    for j,ids in enumerate(layer_ids(n),1):
        a[ids]=unpack(b[j],len(ids),stride)
    parent=d['parent']
    counts=np.bincount(parent,minlength=n)
    assert np.all(np.diff(parent)>=0) and counts.min()>=1 and counts.max()<=2
    assert np.array_equal(d['face'],proxy['face'][parent])
    mobile=dict(np.load(DEST/'mobile-36.npz'))
    mi=mobile['parent']
    assert np.array_equal(mi,np.sort(np.concatenate(layer_ids(n)[:2])))
    small=records(a,mobile)
    rows=records(a,d)
    rows[:,6:8]=d['uv'][:,:2]
    rows[:,8]=d['div']
    tri=scene.f[proxy['face']]
    uv=proxy['uv']/255
    order=partition(np.einsum('ijk,ij->ik',scene.p[0,tri],uv))
    group=order.reshape(-1,GROUP)
    # A sorted ID with the high bit set owns two consecutive children.
    b.append(pack((order+((counts[order]-1)<<31)).astype('<u4')))
    first=counts.cumsum()-counts
    offsets=np.r_[0,counts[order].cumsum()]
    children=np.repeat(first[order]-offsets[:-1],counts[order])+np.arange(len(parent))
    assert np.array_equal(np.sort(children),np.arange(len(parent)))
    # Bound centres and a four-sigma envelope, including the coarsest preview.
    # Compute against the quantised support stream so motion cannot outrun bounds.
    low,step=np.array(meta['low']),np.array(meta['step'])
    center,radius=np.array(meta['center']),meta['radius']
    scales=np.maximum.reduceat(rows[:,-4]/128/rows[:,8],first)
    scales=np.maximum(scales,np.sqrt(8)*a[:,-4]/128/a[:,8])
    scales[mi]=np.maximum(scales[mi],2.*small[:,-4]/128/small[:,8])
    for i,xyz in enumerate(scene.p):
        if i%12==0:report('RIGS v6 | Building the spatial index',f'Bounding 3,125 animated clusters at pose {i+1}/72, including the branch and fine geometry.')
        x=(np.rint((xyz-low)/step)*step+low).astype('f4')[tri]
        area=.5*np.linalg.norm(np.cross(x[:,1]-x[:,0],x[:,2]-x[:,0]),axis=1)
        r=12.64*np.sqrt(area)
        c=np.einsum('ijk,ij->ik',x,uv)
        leaf=np.einsum('ijk,ij->ik',x[parent],d['uv']/255)
        pad=(4*r*scales+.002)[:,None]
        lo=(np.minimum(c,np.minimum.reduceat(leaf,first,axis=0))-pad)[group].min(1)
        hi=(np.maximum(c,np.maximum.reduceat(leaf,first,axis=0))+pad)[group].max(1)
        error=np.mean((r*a[:,-4]/128/a[:,8])[group],axis=1)
        bounds=np.column_stack([np.floor((lo-center)*32767/radius+32768),
                                np.ceil((hi-center)*32767/radius+32768),np.ceil(error*65535)])
        assert bounds.min()>=0 and bounds.max()<=65535
        b.append(pack(bounds.astype('<u2')))
    b.append(pack(small))
    for start in range(0,n,PAGE*GROUP):
        ids=children[offsets[start]:offsets[min(n,start+PAGE*GROUP)]]
        b.append(pack(rows[ids]))
    # Geometric midpoint of the two training cameras' pixel densities.
    crossover=np.sqrt(896*832*3)/(2*np.tan(np.deg2rad(24.5))*15.55)
    meta.update(hierarchy=dict(cluster=GROUP,page=PAGE,source=len(rows),mobile=True,minDensity=crossover))
    path=DEST/'Perch-v6.rigs'
    temp=path.with_suffix('.partial')
    write_blocks(temp,meta,b,6)
    temp.replace(path)
    print('bytes',path.stat().st_size,'groups',len(group),'leaves',len(rows),'pages',len(b)-8-2*meta['frames'])
    standalone(path,path.with_suffix('.html'))

if __name__=='__main__':encode()
