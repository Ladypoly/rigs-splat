"""Insert a fitted near-surface level between the 1.5M proxies and the original Church scan."""
from church_facets import out, unpack, pack, position
import numpy as np
from scipy.spatial import cKDTree
from scipy.spatial.transform import Rotation
from concurrent.futures import ProcessPoolExecutor
import json,struct,zlib,shutil

source=out/'Church-Facets.rigs'
def init():
    global stream
    stream=source.open('rb')

def fit(rows,k):
    if k>=len(rows):return rows
    xyz=position(rows).astype('d')
    attrs=rows[:,20:].copy().view('<f2').astype('d')
    scales=np.exp(np.clip(attrs[:,:3],-15,12))
    q=rows[:,12:20].copy().view('<i2').astype('d')
    basis=Rotation.from_quat(q[:,[1,2,3,0]]).as_matrix()*scales[:,None,:]
    cov=basis@basis.transpose(0,2,1)
    strength=np.maximum(1e-8,attrs[:,3])*np.sort(scales)[:,1:].prod(axis=1)
    strength=np.minimum(strength,30*np.median(strength)+1e-11)
    # Spatially stratified seeds. Refine in position and luminance so that
    # dark cracks and bright stone on either side need not share one center.
    n=len(rows)
    order=cKDTree(xyz,leafsize=3).indices
    starts=np.arange(k)*n//k
    tags=np.repeat(np.arange(k),np.diff(np.r_[starts,n]))
    winners=np.maximum.reduceat(strength[order],starts)
    pick=np.minimum.reduceat(np.where(strength[order]==winners[tags],np.arange(n),n),starts)
    y=attrs[:,4:7]@np.array([.299,.587,.114])*.28209479
    size=np.median(np.sort(scales,axis=1)[:,1])
    features=np.column_stack([xyz,(y-np.median(y)).clip(-.32,.32)*size*4])
    centers=features[order[pick]]
    w=np.sqrt(strength)
    for it in range(10):
        distance,ids=cKDTree(centers).query(features)
        weight=np.bincount(ids,w,minlength=k)
        ok=weight>0
        means=np.stack([np.bincount(ids,w*v,minlength=k) for v in features.T],axis=1)
        centers[ok]=means[ok]/weight[ok,None]
        if not ok.all():
            m=int((~ok).sum())
            centers[~ok]=features[np.argpartition(distance*w,-m)[-m:]]
    labels,cls=np.unique(ids,return_inverse=True)
    order=cls.argsort()
    starts=np.r_[0,np.flatnonzero(np.diff(cls[order]))+1]
    def group(x):return np.add.reduceat(x[order],starts,axis=0)
    total=group(strength)
    wn=strength/total[cls]
    pos=group(xyz*wn[:,None])
    d=xyz-pos[cls]
    mats=group((cov+1.05*d[:,:,None]*d[:,None,:])*wn[:,None,None])
    val,vec=np.linalg.eigh(mats)
    axes=np.sqrt(np.maximum(val[:,::-1],1e-16))
    axes[:,0]=np.minimum(axes[:,0],axes[:,1]*5)
    vec=vec[:,:,::-1].copy()
    vec[:,:,2]=np.cross(vec[:,:,0],vec[:,:,1])
    quat=Rotation.from_matrix(vec).as_quat()[:,[3,0,1,2]]
    attr=group(attrs*wn[:,None])
    attr[:,:3]=np.log(axes)
    opacity=total/np.maximum(axes[:,0]*axes[:,1],1e-15)
    attr[:,3]=np.clip(.77*opacity+.40*attr[:,3],.08,.995)
    packed=np.concatenate([pos.astype('<f4').view('u1'),np.rint(quat*32767).astype('<i2',order='C').view('u1'),attr.astype('<f2').view('u1')],axis=1)
    assert np.isfinite(attr).all() and packed.shape==(len(labels),84)
    return packed

def make(job):
    start,size,k=job
    stream.seek(start)
    raw=unpack(stream.read(size))
    if not len(raw):return 0,pack(raw)
    result=fit(raw,k)
    return len(result),pack(result)

def bake(refit=False):
    with source.open('rb') as f:
        magic,n,crc=struct.unpack('<4sII',f.read(12))
        meta=f.read(n)
        assert magic==b'RGS6' and zlib.crc32(meta)==crc
        h=json.loads(meta)
        cells=h['cells']
        counts=np.array(h['counts']).reshape(4,cells)
        sizes=h['sizes']
        offsets=np.r_[12+n,12+n+np.cumsum(sizes)]
        assert offsets[-1]==source.stat().st_size
        # A predictable ratio per page limits adjacent jumps in sample density.
        targets=np.minimum(np.rint(counts[2]*2.8).astype(int),counts[3])
        jobs=zip(offsets[-cells-1:-1],sizes[-cells:],targets)
        pages=[];level=[]
        with ProcessPoolExecutor(12,initializer=init) as pool:
            for i,(count,data) in enumerate(pool.map(make,jobs,chunksize=8)):
                level.append(count);pages.append(data)
                if i%1024==1023:print('fit',i+1,flush=True)
        assert np.all(level>=counts[2]) and np.all(level<=counts[3])
        # Optional second fit uses the same objective at the next coarser scale.
        # Preserve the pinned level and 200k tier used for distant coverage.
        if refit:
            middle=[]
            jobs=zip(offsets[-cells-1:-1],sizes[-cells:],counts[2])
            with ProcessPoolExecutor(12,initializer=init) as pool:
                for i,(count,data) in enumerate(pool.map(make,jobs,chunksize=8)):
                    counts[2,i]=count
                    middle.append(data)
                    if i%1024==1023:print('medium',i+1,flush=True)
            pages=middle+pages
        h['counts']=np.vstack((counts[:3],level,counts[3])).ravel().tolist()
        keep=1+cells*(1 if refit else 2)
        h['sizes']=sizes[:keep]+list(map(len,pages))+sizes[-cells:]
        h['levels']=5
        meta=json.dumps(h,separators=(',',':'),allow_nan=False).encode()
        length=12+len(meta)+sum(h['sizes'])
        print('near level',sum(level),'bytes',length,flush=True)
        assert length<2**31
        target=out/('Church-Refit.rigs' if refit else 'Church-Detail.rigs')
        with target.open('wb') as g:
            g.write(struct.pack('<4sII',magic,len(meta),zlib.crc32(meta)))
            g.write(meta)
            for size in sizes[:keep]:g.write(f.read(size))
            for block in pages:g.write(block)
            f.seek(offsets[-cells-1])
            shutil.copyfileobj(f,g,1024*1024)
        assert target.stat().st_size==length
if __name__=='__main__':
    import argparse
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--refit',action='store_true')
    bake(parser.parse_args().refit)
