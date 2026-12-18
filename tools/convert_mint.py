"""Convert a user-supplied MINT clip into a segmented RGS6 movie without dropping attributes.

Every source splat keeps its position, motion, rotation, three sizes, opacity,
animated color and degree 3 harmonics. Rows are in importance order, so a player
can read a prefix of each segment to fit its splat budget.
"""
import argparse,json,struct,sys,zlib
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path
import numpy as np
root=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(root/'.research/mint-supplied/src'))
from mintfmt import codec as cd, container
HEAD,ROW=32,26

def halves(x):
    return np.ascontiguousarray(x,'<f2')
def half4(x):
    """Last axis of three or four values into two words."""
    out=np.zeros(x.shape[:-1]+(4,),'<f2');out[...,:x.shape[-1]]=x
    return out.view('<u4')
def curves(code,name,width,T):
    b=code.buffers[name];return b.array('<f2').reshape(b.dims[:2]+(width,))[:,:T].swapaxes(0,1)
def match(a,b,tol):
    """Nearest partner within tol for each row of b. A grid lookup over 27 cells."""
    def key(c):return ((c[:,0]&0x1fffff)<<42)|((c[:,1]&0x1fffff)<<21)|(c[:,2]&0x1fffff)
    ga,gb=[np.floor(x/tol).astype(np.int64)+(1<<20) for x in (a,b)]
    k=key(ga);order=np.argsort(k,kind='stable');k=k[order]
    best=np.full(len(b),tol*tol);who=np.full(len(b),-1)
    for d in np.ndindex(3,3,3):
        q=key(gb+np.array(d)-1);at=np.searchsorted(k,q)
        for step in range(3):
            j=np.minimum(at+step,len(k)-1);ok=k[j]==q
            dist=((a[order[j]]-b)**2).sum(1);ok&=dist<best
            best[ok]=dist[ok];who[ok]=order[j[ok]]
    return who
def ends(job):
    """Splat centres at both ends of a segment, to carry sampling keys over joins."""
    file,i=job;code,*ch=container.read(file).segments[i].chunks;F=ch[0].frames
    life=np.concatenate([a.buffers['lifetime'].array('u1').reshape(-1,2) for a in ch])
    pos=[np.concatenate([cd.positions(code,a,t) for a in ch]).astype('f8') for t in (0,F)]
    return life[:,0]==0,life[:,1]==F,*pos
def encode(job):
    file,i,u,dest=job
    code,*chunks=container.read(file).segments[i].chunks
    T=chunks[0].frames;n=sum(a.count for a in chunks)
    tables=[];at=HEAD;head=np.zeros(HEAD,'<u4')
    def put(slot,x):
        nonlocal at
        x=np.ascontiguousarray(x)
        raw=x.tobytes();assert len(raw)%4==0
        head[slot]=at;tables.append(raw);at+=len(raw)//4
    m=code.buffers['motion'];put(0,np.ascontiguousarray(m.array('<u8').reshape(m.dims)[:,:T].T))
    put(1,half4(curves(code,'color_curves',3,T)))
    op=curves(code,'opacity_curves',1,T)[...,0];put(2,halves(op))
    st=code.buffers['sh_static'];put(3,half4(st.array('<f2').reshape(st.dims[1:3]+(3,))))
    dy=code.buffers['sh_dynamic'];put(4,half4(dy.array('<f2').reshape(dy.dims[:3]+(3,))[:T]))
    lut=code.buffers['rot_lut'].array('<f4');base=code.buffers['rot_base'].array('<f2').reshape(-1,4).astype('f')
    steps=lut[code.buffers['rot_curves'].array('u1').reshape(len(base),-1,4)]
    # Rotation curves hold increments. Sample zero is the stored quaternion.
    rot=base[None]+np.concatenate([np.zeros((1,)+base.shape,'f'),np.cumsum(steps,1).swapaxes(0,1)[:T-1]])
    put(5,half4(rot))
    put(6,code.buffers['scale_lut'].array('<f4'));put(7,code.buffers['color_lut'].array('<f2').astype('<f4'))
    KM,KC,KO,KS,KD,KR=m.dims[0],code.buffers['color_curves'].dims[0],len(op[0]),st.dims[2],dy.dims[2],len(base)
    # One position range per segment, including far stray splats.
    reach=max(max(abs(v) for v in a.value_range) for a in chunks);LO,HI=-reach,reach
    head[23]=np.array(reach,'<f4').view('<u4')
    R=np.zeros((n,ROW),'<u4');weight=np.empty(n);s0=0;rots=[];trajs=[];nr=nt=0
    slut=code.buffers['scale_lut'].array('<f4')
    def fields(b,name):
        w=b[name].array('<u8')&((1<<60)-1);return np.column_stack([w&0xffffffff,w>>32])
    for a in chunks:
        b=a.buffers;N=a.count;r=R[s0:s0+N];life=b['lifetime'].array('u1').reshape(-1,2).astype('u4')
        si=b['scale_idx'].array('u1').reshape(-1,3).astype('u4');ci=b['color_idx'].array('u1').reshape(-1,3).astype('u4')
        r[:,3]=si[:,0]|si[:,1]<<8|si[:,2]<<16|life[:,0]<<24
        r[:,4]=ci[:,0]|ci[:,1]<<8|ci[:,2]<<16|life[:,1]<<24
        r[:,5:7]=fields(b,'color_curve_idx');r[:,7:9]=fields(b,'opacity_curve_idx')
        r[:,13:18]=b['sh_static_idx'].array('<u4').reshape(5,-1).T;r[:,18:23]=b['sh_dynamic_idx'].array('<u4').reshape(5,-1).T
        if 'traj_pos' in b:
            p=cd.unpack_xyz21(b['traj_pos'].array('<u8').reshape(N,-1)[:,:T],*a.value_range)
            trajs.append(cd.pack_xyz21(p,LO,HI));r[:,9]=nt+np.arange(N);nt+=N;r[:,24]|=1<<30
        else:
            p=cd.unpack_xyz21(b['position'].array('<u8'),*a.value_range)
            r[:,:2]=cd.pack_xyz21(p,LO,HI).view('<u4').reshape(-1,2)
            skin=b['skin'].array('<u4');cnt=cd.skin_groups(b['skin_group_ends'].array('<u4'),4)[1];off=np.cumsum(cnt)-cnt
            for k in range(4):q=cnt>k;r[q,9+k]=skin[off[q]+k]
        if 'traj_rot' in b:
            rots.append(b['traj_rot'].array('<u4').reshape(N,-1)[:,:T]);r[:,23]=nr+np.arange(N);nr+=N;r[:,24]|=1<<31
        else:
            r[:,2]=b['rotation'].array('<u4')
            ix=b['rot_curve_idx'].array('<u2').astype('u8');cnt=cd.skin_groups(b['rot_group_ends'].array('<u4'),5)[1];off=np.cumsum(cnt)-cnt
            word=np.zeros(N,'u8')
            for k in range(5):
                q=cnt>k;v=ix[off[q]+k]-k*(KR//5);assert (v<KR//5).all()
                word[q]|=(v+1)<<np.uint64(12*k)
            r[:,23]=word&0xffffffff;r[:,24]|=(word>>np.uint64(32)).astype('u4')
        sc=np.sort(slut[si],1);f=cd.unpack_fields12(b['opacity_curve_idx'].array('<u8'))[0]+np.arange(5)*(KO//5)
        peak=np.maximum.reduce([op[t][f].astype('f').sum(1) for t in (0,T//3,2*T//3,T-1)])
        weight[s0:s0+N]=np.clip(np.sqrt(sc[:,2]*sc[:,1])*700,.1,6)*peak.clip(.01,1)
        s0+=N
    put(8,np.concatenate(rots).T if rots else np.zeros(1,'<u4'));put(9,np.ascontiguousarray(np.concatenate(trajs).T) if trajs else np.zeros(2,'<u4'))
    key=-np.log(u)/weight
    R[:,25]=np.column_stack([halves(weight),halves(np.minimum(key,60000))]).view('<u4')[:,0]
    R=R[np.argsort(key,kind='stable')]
    head[10]=at;head[11]=n;head[12]=T;head[13:21]=KM,KC,KO,KS,KD,KR,max(nr,1),max(nt,1)
    head[21:23]=np.array(code.value_range,'<f4').view('<u4')
    path=Path(dest)/f'mint-{i:04}.bin'
    with path.open('wb') as fh:
        fh.write(head.tobytes());[fh.write(x) for x in tables];fh.write(R.tobytes())
    assert path.stat().st_size==4*(at+n*ROW)
    return T,n,at
def main():
    ap=argparse.ArgumentParser(description=__doc__);ap.add_argument('source',type=Path);ap.add_argument('dest',type=Path)
    ap.add_argument('--fps',type=float,default=0);ap.add_argument('--center',type=float,nargs=3,default=[0,.18,-.14]);ap.add_argument('--segments',type=int,nargs=2)
    ap.add_argument('--up',type=float,nargs=3,default=[.0901,.5425,.8352],help='floor normal in source axes')
    ap.add_argument('--workers',type=int,default=4);args=ap.parse_args()
    clip=container.read(args.source);ids=list(range(*(args.segments or (0,len(clip.segments)))))
    fps=args.fps or round(clip.segments[ids[0]].chunks[1].frames/clip.segments[ids[0]].duration,3)
    work=args.dest.parent/(args.dest.stem+'-work');work.mkdir(parents=True,exist_ok=True)
    rng=np.random.default_rng(576);jobs=[];prev=None;kept=[]
    with ProcessPoolExecutor(args.workers) as pool:
        for i,(first,last,p0,p1) in zip(ids,pool.map(ends,[(args.source,i) for i in ids])):
            u=rng.uniform(1e-7,1,len(p0))
            if prev is not None:
                a,b=np.flatnonzero(prev[0]),np.flatnonzero(first);w=match(prev[1][a],p0[b],1e-4);q=w>=0
                u[b[q]]=prev[2][a[w[q]]];kept.append(q.mean())
            prev=last,p1,u;jobs.append((args.source,i,u,work))
        print('splats followed across joins',np.round([min(kept),np.mean(kept)],3) if kept else '',flush=True)
        done=[]
        for r in pool.map(encode,jobs):
            done.append(r)
            if len(done)%10==0:print(len(done),'of',len(jobs),flush=True)
    frames,counts,starts=zip(*done)
    # Players flip Y and use a left-handed world, so source to archive must be a
    # proper rotation. Otherwise text appears mirrored. Keep the old floor placement.
    axes=np.array([[-1.,0,0],[0,0,-1],[0,1,0]])
    up=np.array(args.up);up/=np.linalg.norm(up);side=np.array([1.,0,0]);side-=up*side.dot(up);side/=np.linalg.norm(side)
    axes=axes@(np.eye(3)-2*np.outer(side,side));assert np.linalg.det(axes)>.999
    meta=json.dumps(dict(profile='mint-gs-1',codec='curves-26w',count=max(counts),frames=sum(frames),span=max(frames),fps=fps,radius=1,center=args.center,axes=axes.round(8).ravel().tolist(),
        sizes=frames,counts=counts,layers=starts),separators=(',',':')).encode()
    meta+=b' '*(-len(meta)%4)
    tmp=args.dest.with_suffix('.partial')
    with tmp.open('wb') as fh:
        fh.write(struct.pack('<4sII',b'RGS6',len(meta),zlib.crc32(meta))+meta)
        for i in ids:
            p=work/f'mint-{i:04}.bin';fh.write(p.read_bytes())
    tmp.replace(args.dest)
    for i in ids:(work/f'mint-{i:04}.bin').unlink()
    work.rmdir();print(args.dest,args.dest.stat().st_size,'bytes',sum(frames),'frames',max(counts),'splats')
if __name__=='__main__':main()
