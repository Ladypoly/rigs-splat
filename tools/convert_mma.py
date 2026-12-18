"""Private RGS6 preview from layout 3 via the supplied mintfmt source."""
import json,struct,zlib,sys,shutil
from pathlib import Path
from concurrent.futures import ProcessPoolExecutor
import numpy as np
root=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(root/'.research/mint-supplied/src'))
from mintfmt import codec as cd, container
out=root/'outputs/MMA'
N=50000

def table(code,name,extra=()):
    b=code.buffers[name]
    return b.array('<f2').reshape(b.dims+extra).astype('f')

def encode(job):
    file,i=job
    seg=container.read(file).segments[i]
    code,*chunks=seg.chunks
    frames=chunks[0].frames
    assert abs(frames/50-seg.duration)<1e-5
    b=code.buffers['motion']
    motion=cd.unpack_xyz21(b.array('<u8').reshape(b.dims),*code.value_range).astype('f')
    op=table(code,'opacity_curves')
    color=table(code,'color_curves',(3,))
    lut=code.buffers['color_lut'].array('<f2').astype('f')
    rng=np.random.default_rng(576+i)
    parts=[]
    for a in chunks:
        buf=a.buffers
        life=buf['lifetime'].array('u1').reshape(-1,2)
        def fields(name,n):
            return (cd.unpack_fields12(buf[name+'_curve_idx'].array('<u8'))[0]+np.arange(5)*(n//5)).astype('i')
        oi=fields('opacity',len(op))
        ci=fields('color',len(color))
        dc=lut[buf['color_idx'].array('u1').reshape(-1,3)]
        scales=np.sort(cd.scales(code,a),axis=1)
        radius=np.sqrt(scales[:,2]*scales[:,1]).astype('f')
        alpha=np.maximum.reduce([op[oi,t].sum(1) for t in (0,frames//2,frames-1)])
        weight=np.clip(radius*700,.16,2.4)*np.sqrt(np.clip(alpha,.015,1))
        key=-np.log(rng.uniform(1e-9,1,len(weight)))/weight
        if 'traj_pos' in buf:
            b=buf['traj_pos']
            model=(b.array('<u8').reshape(b.dims),a.value_range)
        else:
            base=cd.unpack_xyz21(buf['position'].array('<u8'),*a.value_range).astype('f')
            skin=buf['skin'].array('<u2').reshape(-1,2)
            w=skin[:,1].copy().view('<f2').astype('f')
            counts=cd.skin_groups(buf['skin_group_ends'].array('<u4'),4)[1]
            model=(base,skin[:,0],w,counts,np.cumsum(counts)-counts)
        parts.append((life,key,weight,radius,oi,ci,dc,model))
    life,key=[np.concatenate(x) for x in list(zip(*parts))[:2]]
    path=out/f'{i:03}.bin'
    with path.open('wb') as fh:
        for t in range(frames):
            live=np.flatnonzero((life[:,0]<=t)&(t<life[:,1]))
            assert live.size>=N, (i,t,live.size)
            ids=np.sort(live[np.argpartition(key[live],N-1)[:N]])
            threshold=key[ids].max()
            start=0
            for l,_,weight,radius,oi,ci,dc,model in parts:
                lo,hi=np.searchsorted(ids,[start,start+len(l)])
                ix=ids[lo:hi]-start
                start+=len(l)
                if not len(ix):continue
                if len(model)==2:
                    pos=cd.unpack_xyz21(model[0][ix,t],*model[1])
                else:
                    base,bones,w,counts,offset=model
                    pos=base[ix].copy()
                    for j in range(4):
                        valid=counts[ix]>j
                        k=offset[ix[valid]]+j
                        pos[valid]+=motion[bones[k],t]*w[k,None]
                rgba=np.empty((len(ix),4),'f')
                rgba[:,:3]=.5+cd.SH_C0*(dc[ix]+color[ci[ix],t].sum(1))
                rgba[:,3]=op[oi[ix],t].sum(1)
                prob=-np.expm1(-weight[ix]*threshold)
                size=np.clip(.86*radius[ix]/np.sqrt(np.maximum(.065,prob)),.0002,.011)
                if not (np.isfinite(rgba).all() and np.isfinite(size).all() and np.abs(pos).max()<1.5):raise ValueError((i,t))
                data=np.empty((len(ix),6),'<u2')
                data[:,:3]=np.rint((pos[:,[2,0,1]]*[-1,-1,1]+1.5)*21845)
                data[:,3]=size.astype('<f2').view('<u2')
                data[:,4:].view('u1')[:]=np.rint(255*rgba.clip(0,1))
                fh.write(data.tobytes())
    assert path.stat().st_size==N*12*frames
    return path,frames

if __name__=='__main__':
    src=Path(sys.argv[1])
    out.mkdir(exist_ok=True,parents=True)
    clip=container.read(src)
    assert clip.layout==3
    with ProcessPoolExecutor(max_workers=4) as pool:
        parts=[]
        for item in pool.map(encode,[(src,i) for i in range(len(clip.segments))]):
            parts.append(item)
            print(len(parts),len(clip.segments),flush=True)
    meta=json.dumps(dict(profile='frame-gs-1',codec='xyz16-r16-rgba8',count=N,frames=sum(n for _,n in parts),fps=50,radius=1,center=[0,.18,-.14]),separators=(',',':')).encode()
    tmp=out/'mma.tmp'
    with tmp.open('wb') as fh:
        fh.write(struct.pack('<4sII',b'RGS6',len(meta),zlib.crc32(meta))+meta)
        for path,_ in parts:
            with path.open('rb') as f:shutil.copyfileobj(f,fh)
    tmp.replace(out/'mma.rigs')
    print(meta)
