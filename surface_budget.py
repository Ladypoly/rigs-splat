"""Allocate a hard clip-wide budget, then refit samples on their original triangles."""
import numpy as np
from surface_model import Model,ROOT
from progress import report


def allocate(model,fit,cap,importance=None):
    ix=fit['indices']
    ids=model.ids[ix]
    faces,starts,counts=np.unique(ids,return_counts=True,return_index=True)
    if cap<len(faces):
        raise ValueError(f'At least {len(faces)} samples required for one per visible triangle')
    if not np.all(ids[1:]>=ids[:-1]):
        raise ValueError('Expected training samples in face order')
    region=model.reg[faces]
    # Start with one per visible face. Reserve more density for fine features and large texture gradients.
    color=fit['colors'].mean(0)
    spread=(np.maximum.reduceat(color,starts,axis=0)-np.minimum.reduceat(color,starts,axis=0)).max(1)
    emphasis=np.array([0,1,1.35,1.6,1.7,1,1.95,1.15,1.17,.82])[region]
    emphasis*=1+.5*np.clip(spread/.12,0,1)
    if importance is not None:
        emphasis=importance[faces]
    # Diminishing benefit of the next cell. Deterministic tie break in face order.
    ranks=np.arange(len(ids))-np.repeat(starts,counts)
    priorities=np.repeat(emphasis*counts,counts)/(ranks+.5)
    priorities[ranks==0]=np.inf
    picked=np.argsort(-priorities,kind='stable')[:cap]
    quota=np.bincount(ids[picked],minlength=len(model.f))[faces]
    return faces,starts,counts,quota


def refit(root=ROOT,cap=200000,importance=None,output=None):
    m=Model(root)
    fit=np.load(root/'fit.npz')
    ix=fit['indices']
    cap=min(len(ix),cap)
    faces,starts,counts,quota=allocate(m,fit,cap,importance)
    assignment=np.full(len(ix),-1,'i4')
    offsets=quota.cumsum()-quota
    before=m.pose(0)[0][ix]
    middle=m.pose(36)[0][ix]
    last=m.pose(71)[0][ix]
    features=np.concatenate([before,middle,last],axis=1)
    # Restrict clustering to a single face so no centroid can land in space between limbs.
    for count,k in np.unique(np.column_stack([counts,quota]),axis=0):
        batch=np.flatnonzero((counts==count)&(quota==k))
        indices=starts[batch,None]+np.arange(count)
        a=features[indices]
        if k==1 or k==count:
            labels=np.broadcast_to(np.arange(count)%k,indices.shape)
        else:
            # Farthest point initialization followed by Lloyd iterations over three poses.
            seeds=np.empty((len(batch),k,a.shape[-1]),'f4')
            dist=np.full(indices.shape,np.inf,'f4')
            far=np.argmax(((a-a.mean(1,keepdims=True))**2).sum(2),axis=1)
            for j in range(k):
                seeds[:,j]=a[np.arange(len(batch)),far]
                dist=np.minimum(dist,((a-seeds[:,j:j+1])**2).sum(2))
                far=dist.argmax(1)
            for it in range(4):
                d=((a[:,:,None,:]-seeds[:,None,:,:])**2).sum(-1)
                labels=np.argmin(d,axis=2)
                for j in range(k):
                    mask=labels==j
                    missing=~mask.any(1)
                    if missing.any():
                        # Near-collapsed triangles may contain coincident training positions.
                        labels[missing]=np.arange(count)%k
                for j in range(k):
                    mask=labels==j
                    seeds[:,j]=np.einsum('bi,bij->bj',mask,a)/mask.sum(1,keepdims=True)
        assignment[indices]=labels+offsets[batch,None]
    assert assignment.min()>=0 and assignment.max()==cap-1
    mass=np.bincount(assignment)
    assert np.all(mass>0)
    def average(values):
        return np.stack([np.bincount(assignment,v)/mass for v in values.T],axis=1)
    uv=np.rint(average(m.uv[ix,:2])).astype('i4')
    uv[:,1]=np.minimum(uv[:,1],255-uv[:,0])
    uv=np.column_stack([uv,255-uv.sum(1)]).astype('u1')
    face=np.repeat(faces,quota)
    assert np.array_equal(face[assignment],m.ids[ix])
    # Quantize the effective number of subdivisions in sixteenths.
    div=np.rint(16*m.div[face]/np.sqrt(mass)).clip(1,255).astype('u1')
    gains=average(fit['gains'][:,None])[:,0]
    colors=np.stack([average(rgb) for rgb in fit['colors']]).astype('f4')
    materials=np.empty(cap,'u1')
    materials[assignment]=fit['materials']
    by_part=np.bincount(m.reg[face],minlength=10)
    np.savez(output or root/'budget.npz',face=face,uv=uv,div=div,gains=gains,colors=colors,materials=materials,
             atlas=fit['atlas'],observations=fit['observations'],by_part=by_part)
    print('Total',len(face),'per part',by_part,'budget',cap)


if __name__=='__main__':
    report('Optimizing the 200k model','Clustering the dense fit within each triangle across three poses. Reserving density for the eyes, mouth and fingers.')
    refit()
