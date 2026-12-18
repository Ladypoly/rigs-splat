"""Rebuild camera-independent proxy levels from packed leaf samples. Keep source pages intact."""
import numpy as np, struct,json,sys,zlib,os
from pathlib import Path

from scipy.spatial.transform import Rotation

out=Path('outputs/Surface')
out.mkdir(exist_ok=True,parents=True)
def pack(x):
    return zlib.compress(x.T.tobytes(),2)
def split_order(p,k):
    # Equal-sized partitions with independent median splits along each group's longest axis.
    # cKDTree leaves may straddle a desired cut. Use powers of two, then split extra groups.
    n=len(p)
    order=np.arange(n)
    start=np.array([0])
    while len(start)<k:
        ends=np.r_[start[1:],n]
        lengths=ends-start
        count=min(len(start),k-len(start))
        lo=np.minimum.reduceat(p[order],start)
        spans=np.maximum.reduceat(p[order],start)-lo
        axes=spans.argmax(axis=1)
        choose=np.argsort(np.where(lengths>1,np.linalg.norm(spans,axis=1)*np.sqrt(lengths),-1))[-count:]
        tags=np.repeat(np.arange(len(start)),lengths)
        values=p[order,axes[tags]]
        order=order[np.lexsort((values,tags))]
        start=np.sort(np.r_[start,start[choose]+lengths[choose]//2])
    return order,start

def proxy(raw,counts):
    n=len(raw)
    p=raw[:,:12].copy().view('<f4').astype('d')
    q=raw[:,12:20].copy().view('<i2').astype('d')/32767
    attr=raw[:,20:].copy().view('<f2').astype('d')
    scales=np.exp(np.clip(attr[:,:3],-15,12))
    opacity=attr[:,3]
    rot=Rotation.from_quat(q[:,[1,2,3,0]]).as_matrix()*scales[:,None,:]
    cov=rot@rot.transpose(0,2,1)
    strength=np.maximum(1e-8,opacity)*np.sort(scales)[:,1:].prod(axis=1)
    weights=np.minimum(strength,np.median(strength)*30+1e-11)
    def merge(k):
        ids,start=split_order(p,k)
        idx=np.repeat(np.arange(k),np.diff(np.r_[start,n]))
        def group(x):return np.add.reduceat(x,start,axis=0)
        w=weights[ids];total=group(w)
        wn=w/total[idx]
        center=group(p[ids]*wn[:,None])
        d=p[ids]-center[idx]
        # Fit an oriented patch to the surface. Suppress contributions from isolated outliers.
        var=group((d[:,:,None]*d[:,None,:])*wn[:,None,None])
        sigma=np.sqrt(np.maximum(np.trace(var,axis1=1,axis2=2),1e-14))
        factor=np.minimum(1.,(2*sigma[idx])**2/np.maximum(np.sum(d*d,axis=1),1e-15))
        var=group((d[:,:,None]*d[:,None,:])*(wn*factor)[:,None,None])
        mats=var*1.25+group(cov[ids]*wn[:,None,None])
        vals,vec=np.linalg.eigh(mats)
        axes=np.sqrt(np.maximum(vals[:,::-1],1e-16))
        vec=vec[:,:,::-1].copy()
        vec[:,:,2]=np.cross(vec[:,:,0],vec[:,:,1])
        newq=Rotation.from_matrix(vec).as_quat()[:,[3,0,1,2]]
        values=group(attr[ids]*wn[:,None])
        # Prevent individual long splats from masking an entire opening.
        axes[:,0]=np.minimum(axes[:,0],axes[:,1]*3.8)
        axes[:,2]=np.minimum(axes[:,2],axes[:,1]*.55)
        values[:,:3]=np.log(axes)
        area=axes[:,0]*axes[:,1]
        alpha=total/np.maximum(area,1e-15)
        values[:,3]=np.clip(.76*alpha+.38*values[:,3],.12,.995)
        result=np.concatenate((center.astype('<f4').view('u1'),np.rint(newq*32767).astype('<i2',order='C').view('u1'),values.astype('<f2').view('u1')),axis=1)
        assert result.shape==(k,raw.shape[1]) and np.isfinite(values).all()
        return result
    return [merge(k) for k in counts]

def convert(scene):
    file=Path('outputs',('Spatial' if scene=='Haus' else 'Residency'),scene+'-Spatial.rigs')
    with file.open('rb') as f:
        magic,size,crc=struct.unpack('<4sII',f.read(12))
        meta=f.read(size)
        assert magic==b'RGS6' and zlib.crc32(meta)==crc
        h=json.loads(meta)
        cells=h['cells']
        offsets=np.r_[12+size,12+size+np.cumsum(h['sizes'])]
        assert offsets[-1]==file.stat().st_size
        counts=np.array(h['counts']).reshape(4,cells)
        row=4*(9+(h['rest']+1)//2)
        # More proxy samples for cells with wide surface coverage, within the original total.
        spans=np.array(h['boxes']).reshape(cells,10)[:,9]
        if scene=='Church':
            for j in range(3):
                raw=np.clip((spans/np.median(spans))**.45,.65,4.0)
                c=np.rint(np.cumsum(raw)*counts[j].sum()/raw.sum()).astype(int)
                counts[j]=np.diff(np.r_[0,c])
        if scene=='Haus':
            c=counts[0];c[c==0]=1;c[c.argmax()]-=c.sum()-50000
        assert (counts>0).all() and (np.diff(counts,axis=0)>0).all()
        def inputs():
            for i in range(cells):
                key=1+2*cells+i
                f.seek(offsets[key])
                yield (i,f.read(h['sizes'][key]),counts[:3,i],row)
        base=[];levels=[[],[]]
        from concurrent.futures import ProcessPoolExecutor
        with ProcessPoolExecutor(6) as pool:
            for i,small,medium,large in pool.map(work,inputs(),chunksize=12):
                if i%512==0:print(scene,i,flush=True)
                base.append(small);levels[0].append(medium);levels[1].append(large)
        h['counts']=counts.flatten().tolist()
        pages=[pack(np.concatenate(base))]+sum(levels,[])
        h['sizes']=[len(b) for b in pages]+h['sizes'][1+2*cells:]
        meta=json.dumps(h,separators=(',',':'),allow_nan=False).encode()
        target=out/(scene+'-Surface.rigs')
        with target.open('wb') as g:
            g.write(struct.pack('<4sII',magic,len(meta),zlib.crc32(meta)));g.write(meta)
            for block in pages:g.write(block)
            import shutil
            f.seek(offsets[1+2*cells]);shutil.copyfileobj(f,g,1024*1024)
        assert target.stat().st_size==12+len(meta)+sum(h['sizes'])
        print(target,target.stat().st_size,flush=True)
def work(args):
    i,data,counts,row=args
    raw=np.frombuffer(zlib.decompress(data),'u1').reshape(row,-1).T.copy()
    a,b,c=proxy(raw,counts)
    return i,a,pack(b),pack(c)
if __name__=='__main__':
    os.environ['OPENBLAS_NUM_THREADS']='1'
    for scene in sys.argv[1:] or ['Church']:convert(scene)
