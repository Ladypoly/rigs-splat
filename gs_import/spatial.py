"""Spatial RGS6 for SH3 scans. Reuse an existing two-tier bake for exact fallback."""
from pathlib import Path
import numpy as np, struct,json,zlib,sys,time
from convert import read,pack,columns,transform,check
from concurrent.futures import ThreadPoolExecutor

def old(path):
    data=path.read_bytes()
    sig,l,crc=struct.unpack_from('<4sII',data)
    assert sig==b'RGS6' and zlib.crc32(data[12:12+l])==crc
    h=json.loads(data[12:12+l]);off=12+l;levels=[]
    assert h['profile']=='static-gs-1' and h['rest']==45 and h['counts']==[200000,50000]
    for n,size in zip(h['counts'],h['sizes']):
        raw=zlib.decompress(data[off:off+size]);off+=size
        buf=np.frombuffer(raw,'u1',offset=32*((n+63)//64)).reshape(128,n).T.copy()
        levels.append(buf)
    return h,levels[::-1]

def records(path):
    rows=read(path);n=len(rows)
    out=np.empty((n,128),'u1')
    try:
        for i in range(0,n,125000):
            section=rows[i:i+125000]
            d,k,_=pack(section)
            assert k==45
            raw=zlib.decompress(d)
            out[i:i+len(section)]=np.frombuffer(raw,'u1',offset=32*((len(section)+63)//64)).reshape(128,-1).T
    finally:rows._mmap.close()
    return out

def bake(source,base,dest,*,middle=None):
    h,levels=old(base)
    if middle is None:middle=dest.parent/'middle.ply'
    if not middle.exists():transform(source,middle,'--decimate-adaptive','750000')
    levels+=[records(middle),records(source)]
    assert list(map(len,levels))==[50000,200000,750000,h['sourceCount']] and h['sourceCount']>=750000
    xyz=[a[:,:12].copy().view('<f4') for a in levels]
    pages=[];bounds=[]
    def split(ids,depth):
        pts=xyz[-1][ids[-1]]
        if depth:
            a,b=np.percentile(pts,[3,97],axis=0)
            dim=np.argmax(b-a)
            mid=np.median(pts[:,dim])
            flags=[x[i,dim]<mid for x,i in zip(xyz,ids)]
            split([i[f] for i,f in zip(ids,flags)],depth-1)
            split([i[~f] for i,f in zip(ids,flags)],depth-1)
            return
        assert len(pts)>0
        # Centers, plus a robust per-cell splat support margin for the frustum.
        pad=np.exp(levels[-1][ids[-1],20:26].copy().view('<f2').astype('f4')).max(axis=1)
        margin=min(float(np.percentile(pad,90))*2.5,float(np.linalg.norm(np.ptp(pts,axis=0)))*.16)
        lo=pts.min(axis=0)-margin;hi=pts.max(axis=0)+margin
        centroid=np.median(pts,axis=0)
        span=np.linalg.norm(np.percentile(pts,90,axis=0)-np.percentile(pts,10,axis=0))
        bounds.extend(np.r_[lo,hi,centroid,span].tolist())
        pages.append(ids)
    split([np.arange(len(l),dtype=np.int32) for l in levels],10)
    counts=[];sizes=[];payload=dest.with_suffix('.payload')
    with payload.open('wb') as f,ThreadPoolExecutor(5) as pool:
        for level,sourceRows in enumerate(levels):
            groups=[p[level] for p in pages]
            assert np.array_equal(np.sort(np.concatenate(groups)),np.arange(len(sourceRows)))
            counts.extend(map(len,groups))
            if level==0:groups=[np.concatenate(groups)]
            def encode(ids):
                planes=sourceRows[ids].T.tobytes()
                block=zlib.compress(planes,2)
                assert zlib.decompress(block)==planes
                return block
            for block in pool.map(encode,groups):
                sizes.append(len(block));f.write(block)
            print('level',level,len(sourceRows),max(map(len,groups)),f.tell(),flush=True)
    index=dict(profile='spatial-gs-1',sourceCount=h['sourceCount'],rest=45,frames=1,fps=1,center=h['center'],radius=h['radius'],
        sizes=sizes,counts=counts,cells=len(pages),boxes=[round(v,6) for v in bounds],space='PLY',codec='zlib-planes')
    meta=json.dumps(index,separators=(',',':'),allow_nan=False).encode()
    import shutil
    with dest.open('wb') as f,payload.open('rb') as src:
        f.write(struct.pack('<4sII',b'RGS6',len(meta),zlib.crc32(meta)));f.write(meta)
        shutil.copyfileobj(src,f)
    payload.unlink()
    print('total',dest.stat().st_size,'base',12+len(meta)+sizes[0],'minmax',[(min(counts[j:j+1024]),max(counts[j:j+1024])) for j in range(0,4096,1024)])
if __name__=='__main__':bake(*map(Path,sys.argv[1:]))
