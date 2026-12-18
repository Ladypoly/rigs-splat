"""Learn per-surface color keyframes and angular glossy radiance from visible Cycles samples."""
import os
os.environ['OPENBLAS_NUM_THREADS']='1'
import numpy as np
from scipy.ndimage import gaussian_filter
from surface_model import ROOT,Model,read
from progress import report

W,H=192,96
# Body, keratin and mouth, cornea, eyelids, head ornaments, and bark.
MATERIAL=np.array([0,0,1,1,1,2,2,3,4,5],'u1')


def uv(r):
    return np.column_stack(((np.arctan2(r[:,1],r[:,0])/(2*np.pi)+.5)*W-.5,
                            (np.arcsin(r[:,2].clip(-1,1))/np.pi+.5)*H-.5))


def gather(q):
    x,y=q.T
    i,j=np.floor(x).astype('i4'),np.floor(y).astype('i4')
    dx,dy=x-i,y-j
    for a,b,w in [(0,0,(1-dx)*(1-dy)),(1,0,dx*(1-dy)),(0,1,(1-dx)*dy),(1,1,dx*dy)]:
        yield (j+b).clip(0,H-1)*W+(i+a)%W,w


def blur(a,sigma):
    return gaussian_filter(a.reshape(H,W,-1),(sigma,sigma,0),mode=('nearest','wrap','nearest')).reshape(W*H,-1)


def fit_map(q,w,target,sigma,prior=None):
    a=np.zeros((W*H,4))
    for idx,coeff in gather(q):
        wt=w*coeff
        a[:,3]+=np.bincount(idx,wt,minlength=W*H)
        for k in range(3):
            a[:,k]+=np.bincount(idx,wt*target[:,k],minlength=W*H)
    # Smooth the directional fit and borrow from larger neighborhoods when observations are sparse.
    steps=[6,2,sigma] if prior is None else [1.35,sigma]
    if prior is None:
        prior=target.mean(0)
    for s in steps:
        b=blur(a,s)
        prior=(b[:,:3]+prior*.15)/(b[:,3:]+.15)
    return prior


def sample(atlas,q):
    return sum(atlas[idx]*w[:,None] for idx,w in gather(q))


def fit(root=ROOT):
    model=Model(root)
    info=read(root/'info.json')
    train=info['train']
    obs=[np.load(root/f'train-{i}.npz') for i in train]+[np.load(root/'wide-0.npz')]
    base=np.array([x['base'] for x in obs])
    # Wide views support the distant branch, with lower weight in the near field.
    base[-1,:,:4]*=.25
    base[0]+=base[-1]
    base=base[:-1]
    total=base.sum(0)
    keep=(total[:,4]>=2)&(total[:,3]>.08)
    global_color=total[:,:3]/total[:,3:4].clip(.0001)
    # Shrink noisy measurements toward the all-pose mean. Missing observations borrow nearby poses.
    frames=[]
    for i in range(len(train)):
        weights=np.exp(-np.abs(np.array(train)-train[i])/6)
        c=np.einsum('t,tij->ij',weights,base,optimize=True)
        frames.append((c[:,:3]+.28*global_color)/(c[:,3:4]+.28))
    frames=np.array(frames,dtype='f4')
    fields=np.concatenate([x['samples'] for x in obs])
    labels=MATERIAL[model.region]
    index=fields[:,0].astype(int)
    cls=labels[index]
    layers=[]
    gains=np.ones(len(model.ids))
    for c in range(6):
        rows=fields[cls==c]
        if len(rows)<100:
            raise ValueError(f'No training support for material {c}')
        report('Fitting glossy reflections',f'Material {c+1} of 6 · {len(rows):,} surface observations at multiple view directions.')
        ids=rows[:,0].astype(int)
        q=uv(rows[:,8:11])
        w=np.sqrt(rows[:,1])
        target=(rows[:,2:5]+rows[:,5:8]).clip(0,6)
        # A reflection direction alone loses Fresnel variation near grazing incidence.
        # Soft bins in cos(view,normal); share the pooled estimate where samples run out.
        angle=np.clip((rows[:,11]-.2)*5,0,4)
        # Alternating least squares with a unit-gain prior. The atlas holds HDR radiance.
        for step in range(3):
            g=gains[ids]
            atlas=fit_map(q,w*g*g,target/g[:,None],.55 if c==2 else .85)
            pred=np.zeros_like(target)
            maps=[]
            for bin_id in range(5):
                blend=(1-np.abs(angle-bin_id)).clip(0,1)
                ok=blend>0
                layer=fit_map(q[ok],w[ok]*g[ok]**2*blend[ok],target[ok]/g[ok,None],
                              .45 if c==2 else .7,atlas)
                maps.append(layer.reshape(H,W,3))
                pred[ok]+=sample(layer,q[ok])*blend[ok,None]
            num=np.bincount(ids,w*(pred*target).sum(1),minlength=len(gains))
            den=np.bincount(ids,w*(pred*pred).sum(1),minlength=len(gains))
            prior=.09 if c==2 else .03
            use=labels==c
            gains[use]=((num[use]+prior)/(den[use]+prior)).clip(.22,1.9)
            if step==2:
                print(c,len(rows),'peak',atlas.max(),'linear RMSE',np.mean((target-pred*gains[ids,None])**2)**.5,flush=True)
        layers.extend(maps)
    # Stable face order keeps nearby attributes together in the compressed stream.
    print('retained',keep.sum(),np.bincount(model.region[keep]),flush=True)
    np.savez(root/'fit.npz',indices=np.flatnonzero(keep),materials=labels[keep],gains=gains[keep].astype('f4'),
             colors=frames[:,keep],atlas=np.array(layers,'f4'),observations=len(fields))


if __name__=='__main__':
    fit()
