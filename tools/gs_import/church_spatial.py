"""Spatial SH2 fixture for the supplied Church ruin PLY. All original rows in the finest level."""
import json,struct,zlib,zipfile,shutil
import numpy as np
from pathlib import Path
from scipy.spatial import cKDTree
from concurrent.futures import ThreadPoolExecutor
out=Path('outputs/Residency')
out.mkdir(exist_ok=True,parents=True)
n=23925644
cells=4096
def planes(a):
    assert np.isfinite(a).all()
    q=a[:,3:7];norm=np.linalg.norm(q,axis=1,keepdims=True)
    assert np.min(norm)>1e-10
    parts=[a[:,:3].copy().view('u1'),np.rint(q/norm*32767).astype('<i2').view('u1'),
           a[:,7:14].astype('<f2').view('u1'),np.zeros((len(a),2),'u1'),a[:,14:].astype('<f2').view('u1')]
    return np.concatenate(parts,axis=1)
def pack(raw):
    b=raw.T.tobytes()
    data=zlib.compress(b,2)
    assert zlib.decompress(data)==b
    return data
def proxy(a,k):
    # One opaque surface sample per local stratum, spreading the combined footprint across its two major axes.
    starts=np.arange(k)*len(a)//k
    scales=a[:,7:10]
    strength=np.maximum(a[:,10],1e-6)*np.exp(np.clip(scales.sum(1)-scales.min(1),-35,15))
    # Restrict the influence of isolated large background splats.
    cap=np.median(strength)*24+1e-8
    strength=np.minimum(strength,cap)
    bins=np.repeat(np.arange(k),np.diff(np.r_[starts,len(a)]))
    maxima=np.maximum.reduceat(strength,starts)
    pick=np.minimum.reduceat(np.where(strength==maxima[bins],np.arange(len(a)),len(a)),starts)
    p=a[pick].copy()
    total=np.add.reduceat(strength,starts)
    gain=np.clip(total/strength[pick],1,100)
    p[:,7:10]+=(np.arange(3)!=scales[pick].argmin(1)[:,None])*(.48*np.log(gain[:,None]))
    p[:,11:14]=np.add.reduceat(a[:,11:14]*strength[:,None],starts,axis=0)/total[:,None]
    return planes(p)
def make():
    with zipfile.ZipFile(Path.home()/'Downloads/Church ruin (24M SH2).zip') as z:
        (out/'church-license.txt').write_bytes(z.read('license.txt'))
        with z.open('scene.ply') as f:
            head=f.read(z.getinfo('scene.ply').file_size-n*152)
            assert b'element vertex 23925644' in head and head.endswith(b'end_header\n') and b'opacity_linear' in head
            a=np.empty((n,38),'<f4')
            for j in range(0,n,250000):
                b=a[j:j+250000]
                assert f.readinto(b)==b.nbytes
            assert not f.read(1)
    print('Read all source rows',flush=True)
    pos=a[:,:3].copy()
    ids=np.arange(n,dtype='i')
    def split(lo,hi,depth):
        if not depth:return
        x=ids[lo:hi]
        sample=pos[x[::max(1,len(x)//512)]]
        dim=np.ptp(np.percentile(sample,[4,96],axis=0),axis=0).argmax()
        mid=len(x)//2
        x[:]=x[np.argpartition(pos[x,dim],mid)]
        split(lo,lo+mid,depth-1);split(lo+mid,hi,depth-1)
    split(0,n,12)
    assert np.all(np.bincount(ids,minlength=n)==1)
    print('Partitioned',flush=True)
    def cell(i):
        # Recursive halves can differ from floor(i*n/cells) by a row. Use exact partition cuts.
        lo,hi=0,n
        for bit in range(11,-1,-1):
            mid=(lo+hi)//2
            if (i>>bit)&1:lo=mid
            else:hi=mid
        part=ids[lo:hi];xyz=pos[part]
        rows=a[part[cKDTree(xyz,leafsize=10).indices]]
        low,med,high=np.percentile(xyz,[10,50,90],axis=0)
        span=np.linalg.norm(high-low)
        pad=min(.12*span,2.5*np.exp(np.percentile(rows[:,7:10].max(1),90)))
        box=np.r_[xyz.min(0)-pad,xyz.max(0)+pad,med,span]
        counts=[(i+1)*k//cells-i*k//cells for k in (50000,200000,1500000)]+[len(rows)]
        return counts,box,proxy(rows,counts[0]),[pack(proxy(rows,c)) for c in counts[1:3]]+[pack(planes(rows))]
    boxes=[];coarse=[];counts=[];levels=[[],[],[]]
    with ThreadPoolExecutor(5) as pool:
        for i,(c,b,base,pages) in enumerate(pool.map(cell,range(cells))):
            counts.append(c);boxes.extend(b);coarse.append(base)
            for level,p in zip(levels,pages):level.append(p)
            if i%512==511:print('encoded',i+1,flush=True)
    pages=[pack(np.concatenate(coarse))]+sum(levels,[])
    assert np.array_equal(np.sum(counts,0),[50000,200000,1500000,n])
    h=dict(profile='spatial-gs-1',sourceCount=n,rest=24,frames=1,fps=1,center=[0,0,0],radius=300,
        sizes=list(map(len,pages)),counts=np.array(counts).T.ravel().tolist(),cells=cells,boxes=np.round(boxes,6).tolist(),space='PLY',codec='zlib-planes')
    meta=json.dumps(h,separators=(',',':'),allow_nan=False).encode()
    path=out/'Church-Spatial.rigs'
    with path.open('wb') as f:
        f.write(struct.pack('<4sII',b'RGS6',len(meta),zlib.crc32(meta)));f.write(meta)
        for page in pages:f.write(page)
    print(path,path.stat().st_size,flush=True)
if __name__=='__main__':make()
