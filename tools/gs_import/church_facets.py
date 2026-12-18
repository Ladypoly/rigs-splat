"""Subdivide Steady pages using 18 balanced refinement steps on the 1.5M surface level.
The source is unchanged. Every row goes into exactly one child at its original tier.
"""
from church_nested import pack,unpack,position
import json,struct,zlib,os
from pathlib import Path
import numpy as np
from scipy.spatial import cKDTree
from concurrent.futures import ProcessPoolExecutor
out=Path('outputs/DetailPC')
source=Path('outputs/Steady/Church-Nested.rigs')

def init():
    global stream
    stream=source.open('rb')

def split(job):
    i,base,read,box,divide=job
    data=[]
    for offset,size in read:
        stream.seek(offset)
        data.append(stream.read(size))
    if not divide:return [(box,base,None,data)]
    rows=[base]+[unpack(page) for page in data]
    points=[position(x) for x in rows]
    # Partition at the finer scale. Clip outliers for the fit only.
    # Split the base representatives in balance too, so both pages stay covered.
    rng=np.random.default_rng(18000+i)
    p=points[2].astype(float)
    low,high=np.percentile(p,[3,97],axis=0)
    q=np.clip(p,low,high)
    axis=np.linalg.eigh(np.cov(q.T))[1][:,-1]+rng.normal(0,.13,3)
    def half(score):
        n=len(score)//2
        mask=np.zeros(len(score),bool)
        mask[np.argpartition(score,n)[:n]]=True
        return mask
    # Use two additional initializations to avoid a poor local minimum.
    best=float('inf')
    for seed in [axis,rng.normal(size=3),rng.normal(size=3)]:
        for _ in range(6):
            mask=half(q@seed)
            a,b=q[mask].mean(0),q[~mask].mean(0)
            seed=b-a
            cost=np.sum((q-np.where(mask[:,None],a,b))**2)
            if cost<best:best,side,normal=cost,mask,seed
    tree=cKDTree(p)
    masks=[side[tree.query(x)[1]] for x in points[:2]]
    for j in (0,1):
        if masks[j].all() or not masks[j].any():masks[j]=half(points[j]@normal)
    masks.extend((side,side[tree.query(points[3])[1]]))
    if any(m.all() or not m.any() for m in masks):return [(box,base,None,data)]
    result=[]
    for flag in (False,True):
        parts=[r[m==flag] for r,m in zip(rows,masks)]
        counts=np.array([len(r) for r in parts])
        if np.any(np.diff(counts)<=0):return [(box,base,None,data)]
        xyz=position(parts[-1])
        low,med,high=np.percentile(xyz,[10,50,90],axis=0)
        span=np.linalg.norm(high-low)
        # Account for proxies whose centers can lie beyond the children.
        pos=np.concatenate([position(r) for r in parts])
        pad=min(.12*span,2.5*np.exp(np.percentile(parts[-1][:,20:26].copy().view('<f2').astype('f').max(1),90)))
        b=np.r_[pos.min(0)-pad,pos.max(0)+pad,med,span]
        result.append((b,parts[0],counts,[pack(r) for r in parts[1:]]))
    return result

def bake():
    out.mkdir(exist_ok=True,parents=True)
    with source.open('rb') as f:
        magic,n,crc=struct.unpack('<4sII',f.read(12))
        meta=f.read(n)
        assert magic==b'RGS6' and zlib.crc32(meta)==crc
        h=json.loads(meta)
        assert h['cells']==6145 and h['rest']==24
        sizes=h['sizes']
        offsets=np.r_[12+n,12+n+np.cumsum(sizes)]
        assert offsets[-1]==source.stat().st_size
        base=unpack(f.read(sizes[0]))
    counts=np.array(h['counts']).reshape(4,-1)
    boxes=np.array(h['boxes']).reshape(-1,10)
    starts=np.r_[0,np.cumsum(counts[0])]
    def jobs():
        for i,b in enumerate(boxes):
            reads=[(offsets[j],sizes[j]) for j in (1+i,1+i+h['cells'],1+i+2*h['cells'])]
            yield i,base[starts[i]:starts[i+1]],reads,b,i<len(boxes)-1
    newcounts,levels,coarse,newboxes=[],[[],[],[]],[],[]
    with ProcessPoolExecutor(10,initializer=init) as pool:
        for i,pages in enumerate(pool.map(split,jobs(),chunksize=6)):
            for b,small,c,parts in pages:
                newboxes.extend(b)
                coarse.append(small)
                newcounts.append(counts[:,i] if c is None else c)
                for level,part in zip(levels,parts):level.append(part)
            if i%512==511:print(i+1,flush=True)
    assert np.array_equal(np.sum(newcounts,axis=0),counts.sum(1))
    h.update(boxes=np.round(newboxes,6).tolist(),cells=len(newcounts),counts=np.array(newcounts).T.ravel().tolist())
    pages=[pack(np.concatenate(coarse))]+sum(levels,[])
    h['sizes']=list(map(len,pages))
    meta=json.dumps(h,separators=(',',':'),allow_nan=False).encode()
    file=out/'Church-Facets.rigs'
    with file.open('wb') as f:
        f.write(struct.pack('<4sII',magic,len(meta),zlib.crc32(meta)))
        f.write(meta)
        for block in pages:f.write(block)
    assert file.stat().st_size==12+len(meta)+sum(h['sizes'])<2**31
    print(file,h['cells'],file.stat().st_size,flush=True)
if __name__=='__main__':bake()
