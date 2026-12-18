"""Adaptive splat placement and multiview fusion for the tree creature clip."""
from pathlib import Path
import numpy as np
from scipy.spatial import cKDTree
from surface_model import Model,ROOT,read,unit
from surface_budget import refit
from progress import report

OUT=Path('outputs/Detail')
PARTICLES=15500
CAP=200000


def importance(m):
    """Score high-frequency training signal, normal variation and sampling confidence."""
    fit=np.load(ROOT/'fit.npz')
    ix=fit['indices']
    ids=m.ids[ix]
    n=len(m.f)
    count=np.bincount(ids,minlength=n)
    def mean(x):
        return np.bincount(ids,x,minlength=n)/np.maximum(count,1)
    # Display-space contrast across all six training poses, independent of total brightness.
    variance=np.zeros(n)
    for colors in fit['colors']:
        for c in np.sqrt(colors.clip(0,1)).T:
            variance+=mean(c*c)-mean(c)**2
    contrast=np.sqrt(variance.clip(0)/18)
    curvature=np.zeros(n)
    quality=np.zeros(n)
    for t in read(ROOT/'info.json')['train']:
        normal=m.normals[t,m.f]
        curvature+=np.linalg.norm(normal-normal.mean(1,keepdims=True),axis=2).max(1)/6
        obs=np.load(ROOT/f'train-{t}.npz')['base'][ix]
        quality+=mean(obs[:,3].clip(0,5))/30
    # Density is proportional to projected sample demand. Preserve a minimum on every face.
    weight=np.array([0,1,1.3,1.6,2.,1,1.55,1.3,.80,.92])[m.reg]
    weight*=.55+np.clip(contrast/.055,0,2)+.55*np.clip(curvature/.3,0,1)
    weight*=.40+.6*np.sqrt(quality)
    return weight


def particles(m,count):
    # The branch is a rigid body. Verify that property on all 72 source meshes.
    ids=np.unique(m.f[m.reg==9])
    p=m.p[:,ids].astype('f8')
    center=p.mean(1,keepdims=True)
    rel=p-center
    u,_,vh=np.linalg.svd(rel[0].T@rel)
    rot=u@vh
    err=np.linalg.norm(rel[0]@rot-rel,axis=-1).max()
    assert err<1e-4 and np.all(np.linalg.det(rot)>.999)
    points=[];colors=[];views=[];origins=[]
    for j,c in enumerate(read(ROOT/'train/0/rig.json')['cameras']):
        d=np.load(OUT/'train'/f"0-{c['name']}.npy").astype('f4')
        y,x=np.where((d[:,:,5]==0)&(d[:,:,3]>.75)&(d[:,:,4]<50))
        z=d[y,x,4]
        local=np.column_stack([(x+.5-c['cx'])*z/c['fx'],(c['cy']-y-.5)*z/c['fx'],-z])
        mat=np.array(c['c2w'])
        points.append(local@mat[:3,:3].T+mat[:3,3])
        origins.append(mat[:3,3])
        colors.append(d[y,x,:3]/d[y,x,3:4])
        views.append(np.full(len(z),j))
    xyz,rgb,view=map(np.concatenate,(points,colors,views))
    # Fuse only cells seen by two or more different cameras. Keep a real observation
    # near each cell center so a mean across a gap cannot create a new isolated point.
    width=.052
    cells,label,hits=np.unique(np.floor(xyz/width),axis=0,return_inverse=True,return_counts=True)
    label=label.ravel()
    pairs=np.unique(label*32+view)
    support=np.bincount(pairs//32)
    def mean(a):
        return np.column_stack([np.bincount(label,x)/hits for x in a.T])
    pos=mean(xyz)
    delta=np.linalg.norm(xyz-pos[label],axis=1)
    order=np.lexsort((delta,label))
    pos=xyz[order[hits.cumsum()-hits]]
    rgb=mean(rgb)
    eye=unit(mean(unit(np.array(origins)[view]-xyz)))
    tree=cKDTree(p[0])
    dist,near=tree.query(pos)
    # Prefer broad multi-view coverage but keep some sparse thin twigs.
    rng=np.random.default_rng(945)
    priority=(1+rng.random(len(hits)))*np.minimum(support,5)**.38
    valid=np.flatnonzero((support>=2)&(dist<1.12))
    assert len(valid)>=count
    keep=np.sort(valid[np.argsort(-priority[valid])[:count]])
    pos,rgb=pos[keep],rgb[keep]
    base=m.normals[0,ids[near[keep]]]
    normal=unit(eye[keep]+.55*base)
    # Each new point is a vertex of its own local support triangle. Two neighbors
    # define the radius only. A (255,0,0) binding keeps the measured center exact.
    distances,nbr=cKDTree(pos).query(pos,k=12)
    axis=pos[nbr[:,2]]-pos
    area=.5*np.linalg.norm(np.cross(axis[:,None],pos[nbr]-pos[:,None]),axis=2)
    third=np.argmax(area,axis=1)
    idx=np.arange(count)
    triangles=np.column_stack([idx,nbr[:,2],nbr[idx,third]])
    radius=(distances[:,2]*.49).clip(.017,.039)
    div=np.rint(.79*16*np.sqrt(area[idx,third])/radius).clip(1,255).astype('u1')
    xyz=((pos-center[0])@rot+center).astype('f4')
    normals=(normal@rot).astype('f4')
    np.savez(OUT/'particles.npz',p=xyz,n=normals,tri=triangles,support=support[keep],motion_error=err)
    print('Particle support',len(valid),np.percentile(support[keep],[0,50,100]),'branch fit',err)
    return div,np.where(rgb<=.04045,rgb/12.92,((rgb+.055)/1.055)**2.4)


def model():
    m=Model()
    extra=np.load(OUT/'particles.npz')
    m.f=np.concatenate([m.f,extra['tri']+m.p.shape[1]])
    m.p=np.concatenate([m.p,extra['p']],axis=1)
    m.normals=np.concatenate([m.normals,extra['n']],axis=1)
    return m


def build():
    m=Model()
    report('Adaptive detail · Allocating 200,000 splats','Scoring local texture contrast, curvature and visibility across six training poses. Reserving 15,500 points for branch growth.')
    refit(cap=CAP-PARTICLES,importance=importance(m),output=OUT/'mesh.npz')
    data=dict(np.load(OUT/'mesh.npz'))
    report('Adaptive detail · Fusing branch growth','Checking depth samples against multiple training cameras and verifying branch motion on all 72 poses.')
    div,color=particles(m,PARTICLES)
    extra=dict(face=len(m.f)+np.arange(PARTICLES),uv=np.tile([255,0,0],(PARTICLES,1)),
               div=div,gains=np.full(PARTICLES,.14),materials=np.full(PARTICLES,5),
               colors=np.broadcast_to(color,(6,*color.shape)),by_part=[PARTICLES])
    # Reduce blur on the finest, most closely spaced features.
    reg=m.reg[data['face']]
    data['div']=np.rint(data['div']*np.array([1,1.12,1.1,1.18,1,1,1.08,1.1,1.13,1.12])[reg]).clip(1,255)
    for k,v in extra.items():
        data[k]=np.concatenate([data[k],v],axis=1 if k=='colors' else 0)
    assert len(data['face'])==CAP and data['by_part'].sum()==CAP
    np.savez(OUT/'initial.npz',**data)
    print('Final allocation',data['by_part'])


if __name__=='__main__':
    build()
