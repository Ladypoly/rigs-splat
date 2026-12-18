"""Repartition the Church source into compact, irregular, progressively refined pages.
Run from the root with the original church.npy and Church-Fine.rigs (sky only).
"""
import os
os.environ['OPENBLAS_NUM_THREADS']='1'
os.environ['OMP_NUM_THREADS']='1'
import json, struct, zlib
from pathlib import Path
from concurrent.futures import ProcessPoolExecutor
import numpy as np
from scipy.spatial import cKDTree
from church_spatial import planes
from surface import pack, proxy

out=Path('outputs/Steady')
N=4096
M=128
source=Path('outputs/Overdraw/church.npy')

def partition(xyz,rounds=6):
    # Start with small, contiguous surface patches of ~46 Gaussians. Move whole
    # patches between neighboring pages, so boundaries can bend around detail.
    rng=np.random.default_rng(41309)
    tree=cKDTree(xyz,leafsize=46)
    ids=tree.indices.astype(np.int32)
    offsets=np.array([0,len(ids)],np.int64)
    while len(offsets)-1<N*M:
        offsets=np.sort(np.r_[offsets,(offsets[1:]+offsets[:-1])//2])
    centers=np.add.reduceat(xyz[ids].astype('d'),offsets[:-1],axis=0)/np.diff(offsets)[:,None]
    groups=np.arange(len(centers)).reshape(N,M)
    extent=np.linalg.norm(np.ptp(centers[groups],axis=1),axis=1)
    # Subdivide the more spread-out pages, using oblique cuts.
    split=extent.argsort()[N//2:]
    pages=list(groups[extent.argsort()[:N//2]])
    for g in groups[split]:
        p=centers[g]
        axis=np.linalg.eigh(np.cov(p.T))[1][:,-1]+rng.normal(0,.15,3)
        seq=g[(p@axis).argsort()]
        pages.extend((seq[:M//2],seq[M//2:]))
    for it in range(rounds):
        c=np.array([centers[g].mean(0) for g in pages])
        neighbors=cKDTree(c).query(c,k=12)[1]
        used=np.zeros(len(c),bool)
        moved=0
        for i in rng.permutation(len(c)):
            if used[i]:continue
            choices=neighbors[i,1:]
            choices=choices[~used[choices] & (choices!=i)]
            if not len(choices):continue
            j=rng.choice(choices[:4])
            used[[i,j]]=True
            combined=np.r_[pages[i],pages[j]]
            # Balanced two-center assignment, with a small seeded perturbation.
            # Only accept steps that reduce the total within-page squared radius.
            delta=c[j]-c[i]
            direction=delta+rng.normal(0,.045,3)*np.linalg.norm(delta)
            rank=centers[combined]@direction
            n=len(pages[i])
            seq=combined[np.argpartition(rank,n)]
            if np.sum((centers[seq[:n]]-centers[pages[i]])@delta)<0:
                moved+=np.sum(~np.isin(seq[:n],pages[i]))*2
                pages[i],pages[j]=seq[:n],seq[n:]
        print('pass',it+1,'reassigned',moved,flush=True)
    order=np.concatenate(pages)
    sizes=np.diff(offsets)[order]
    cuts=np.r_[0,np.cumsum([len(g) for g in pages])]
    bounds=np.r_[0,np.cumsum(sizes)[cuts[1:]-1]]
    # Expand the variable-size patches to a complete, nonduplicated permutation.
    jump=np.ones(len(ids),np.int32)
    jump[0]=offsets[order[0]]
    jump[np.cumsum(sizes)[:-1]]=offsets[order[1:]]-offsets[order[:-1]+1]+1
    rows=ids[np.cumsum(jump)]
    assert np.all(np.bincount(rows,minlength=len(ids))==1)
    return rows,bounds

def init():
    global data
    data=np.load(source,mmap_mode='r')

def build(item):
    rows,counts=item
    a=data[rows]
    p=a[:,:3]
    low,med,high=np.percentile(p,[10,50,90],axis=0)
    span=np.linalg.norm(high-low)
    pad=min(.12*span,2.5*np.exp(np.percentile(a[:,7:10].max(1),90)))
    box=np.r_[p.min(0)-pad,p.max(0)+pad,med,span]
    raw=planes(a[cKDTree(p,leafsize=10).indices])
    base,mid,fine=proxy(raw,counts)
    return box,base,pack(mid),pack(fine),pack(raw)

def bake():
    out.mkdir(exist_ok=True,parents=True)
    with Path('outputs/Surface/Church-Fine.rigs').open('rb') as f:
        magic,length,crc=struct.unpack('<4sII',f.read(12))
        meta=f.read(length)
        assert magic==b'RGS6' and zlib.crc32(meta)==crc
        h=json.loads(meta)
        sky=h['counts'][h['cells']-1]
        shell=np.frombuffer(zlib.decompress(f.read(h['sizes'][0])),'u1').reshape(84,-1).T[-sky:]
    a=np.load(source,mmap_mode='r')
    assert a.shape==(h['sourceCount'],38)
    p=a[:,:3].copy()
    ids,bounds=partition(p)
    n=len(bounds)-1
    tiles=np.split(ids,bounds[1:-1])
    spans=np.array([np.linalg.norm(np.diff(np.percentile(p[t],[10,90],axis=0),axis=0)) for t in tiles])
    weights=np.clip((spans/np.median(spans))**.45,.65,4.)
    counts=np.zeros((4,n+1),int)
    counts[0,-1]=sky
    for level,target in enumerate((50000-sky,200000,1500000)):
        counts[level,:-1]=np.diff(np.r_[0,np.rint(np.cumsum(weights)*target/weights.sum())])
    counts[3,:-1]=np.diff(bounds)
    assert (np.diff(counts[:,:-1],axis=0)>0).all() and counts.min()>=0 and counts.max()<=8192
    assert np.array_equal(counts.sum(1),[50000,200000,1500000,len(a)])
    base,boxes=[],[]
    levels=[[],[],[]]
    with ProcessPoolExecutor(10,initializer=init) as pool:
        for i,(box,b,*parts) in enumerate(pool.map(build,zip(tiles,counts[:3,:-1].T),chunksize=8)):
            boxes.extend(box)
            base.append(b)
            for level,part in zip(levels,parts):level.append(part)
            if i%512==511:print('encoded',i+1,flush=True)
    pages=[pack(np.concatenate(base+[shell]))]+sum([l+[zlib.compress(b'')] for l in levels],[])
    h.update(boxes=np.round(boxes,6).tolist()+h['boxes'][-10:],cells=n+1,
             sizes=list(map(len,pages)),counts=counts.ravel().tolist())
    meta=json.dumps(h,separators=(',',':'),allow_nan=False).encode()
    file=out/'Church-Patches.rigs'
    with file.open('wb') as f:
        f.write(struct.pack('<4sII',magic,len(meta),zlib.crc32(meta)))
        f.write(meta)
        for block in pages:f.write(block)
    assert file.stat().st_size==12+len(meta)+sum(h['sizes'])<2**31
    print(file,file.stat().st_size,flush=True)
if __name__=='__main__':bake()
