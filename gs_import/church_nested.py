"""Split Church pages along irregular boundaries without refitting the proxy levels."""
import json,struct,zlib,os
os.environ['OPENBLAS_NUM_THREADS']='1'
from pathlib import Path
import numpy as np
from scipy.spatial import cKDTree
from concurrent.futures import ProcessPoolExecutor
out=Path('outputs/Steady')
source=Path('outputs/Surface/Church-Fine.rigs')

def unpack(data):
    return np.frombuffer(zlib.decompress(data),'u1').reshape(84,-1).T
def pack(rows):
    return zlib.compress(rows.T.tobytes(),2)
def position(rows):
    return rows[:,:12].copy().view('<f4')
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
    rng=np.random.default_rng(6144+i)
    p=points[1]
    normal=np.linalg.eigh(np.cov(p.T))[1][:,-1]+rng.normal(0,.27,3)
    # Six balanced two-centroid iterations on the 200k level.
    for _ in range(6):
        score=p@normal
        side=score>np.median(score)
        if side.all() or not side.any():return [(box,base,None,data)]
        normal=p[side].mean(0)-p[~side].mean(0)
    # Keep whole neighborhoods on one side at every scale. The nearest
    # parent moves together with its children even along a curved edge.
    tree=cKDTree(p)
    masks=[side[tree.query(points[0])[1]],side,side[tree.query(points[2])[1]]]
    masks.append(masks[2][cKDTree(points[2]).query(points[3])[1]])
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
        assert h['cells']==4097 and h['rest']==24
        sizes=h['sizes']
        offsets=np.r_[12+n,12+n+np.cumsum(sizes)]
        assert offsets[-1]==source.stat().st_size
        base=unpack(f.read(sizes[0]))
    counts=np.array(h['counts']).reshape(4,-1)
    boxes=np.array(h['boxes']).reshape(-1,10)
    starts=np.r_[0,np.cumsum(counts[0])]
    # Split the pages containing the most proxies first. Retain the sky page.
    selected=set(np.argsort(-counts[1,:-1],kind='stable')[:2048])
    def jobs():
        for i,b in enumerate(boxes):
            reads=[(offsets[j],sizes[j]) for j in (1+i,1+i+h['cells'],1+i+2*h['cells'])]
            yield i,base[starts[i]:starts[i+1]],reads,b,i in selected
    newcounts,levels,coarse,newboxes=[],[[],[],[]],[],[]
    with ProcessPoolExecutor(8,initializer=init) as pool:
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
    file=out/'Church-Nested.rigs'
    with file.open('wb') as f:
        f.write(struct.pack('<4sII',magic,len(meta),zlib.crc32(meta)))
        f.write(meta)
        for block in pages:f.write(block)
    assert file.stat().st_size==12+len(meta)+sum(h['sizes'])<2**31
    print(file,h['cells'],file.stat().st_size,flush=True)
if __name__=='__main__':bake()
