"""Bake a standalone RGS6 static-gs-1 file. No mesh, fake animation or synthetic SH."""
from pathlib import Path
import argparse, json, struct, tempfile, subprocess, zlib, os, zipfile
import numpy as np

HERE=Path(__file__).resolve().parent
CLI=HERE/'node_modules/@playcanvas/splat-transform/bin/cli.mjs'
REQUIRED='x y z scale_0 scale_1 scale_2 rot_0 rot_1 rot_2 rot_3 f_dc_0 f_dc_1 f_dc_2'.split()
def check(ok,message):
    if not ok: raise ValueError(message)

SPLAT_FILES=('.ply','.splat','.spz','.sog','.ksplat')
# Unbundled SOG, and the streamed SOG that SuperSplat offers as a zip download.
SPLAT_JSON=('lod-meta.json','meta.json')
def accepted(path):return path.suffix.lower() in SPLAT_FILES or path.name.lower() in SPLAT_JSON

def unzip(src,folder):
    """Extracts a zip and returns the one splat file in it: lod-meta.json first, then meta.json at the top, then any other."""
    root=Path(folder).resolve()
    with zipfile.ZipFile(src) as z:
        infos=[i for i in z.infolist() if not i.is_dir()]
        check(sum(i.file_size for i in infos)<=64<<30,'The zip is too large')
        for i in infos:check((root/i.filename).resolve().is_relative_to(root),'Unsafe path in the zip: '+i.filename)
        z.extractall(root)
    files=sorted((root/i.filename for i in infos),key=lambda p:(len(p.relative_to(root).parts),str(p).lower()))
    for pick in (lambda p:p.name.lower()=='lod-meta.json',lambda p:p.name.lower()=='meta.json',lambda p:p.suffix.lower() in SPLAT_FILES):
        found=[p for p in files if pick(p)]
        if found:
            # Chunks of a streamed SOG each have a meta.json of their own, one folder down.
            top=[p for p in found if len(p.relative_to(root).parts)==len(found[0].relative_to(root).parts)]
            check(len(top)==1,'The zip holds more than one splat file: '+', '.join(p.name for p in top[:4]))
            return top[0]
    raise ValueError('No splat file in this zip')

def transform(src,dst,*actions):
    # A streamed SOG holds the scene several times. Level 0 is the full one.
    lod=('-L','0') if Path(src).name.lower()=='lod-meta.json' else ()
    run=subprocess.run(['node',str(CLI),'-w',*lod,str(Path(src).resolve()),*actions,str(Path(dst).resolve())],
                       stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,errors='replace',timeout=900)
    check(run.returncode==0 and Path(dst).is_file(),'Reader failed: '+run.stdout[-700:])

def header(path):
    with path.open('rb') as f:
        lines=[]
        for _ in range(512):
            line=f.readline(1024)
            if line.strip()==b'end_header':break
            check(line and len(line)<1024,'Invalid PLY header')
            lines.append(line.decode('ascii','replace').strip())
        else:raise ValueError('Missing PLY header terminator')
        offset=f.tell()
    check(lines[0]=='ply','Invalid PLY')
    props=[];element=None;n=0
    for line in lines:
        words=line.split()
        if line.startswith('element '):
            element=words[1]
            if element=='vertex': n=int(words[2])
        if element=='vertex' and line.startswith('property '):props.append(words[1:])
    check(n>0,'Empty PLY')
    return n,props,offset,lines

def inspect_input(path):
    check(path.is_file(),'Missing source file')
    if path.suffix.lower()=='.psht':
        sibling=path.with_suffix('.ply')
        raise ValueError('Postshot project. Export a trained Gaussian PLY or SPZ with Postshot first.'+
                         (f' A matching filename exists: {sibling}' if sibling.is_file() else ''))
    if path.suffix.lower()=='.zip':
        check(zipfile.is_zipfile(path),'Not a zip file')
        return None
    check(accepted(path),'Unsupported file. Use PLY, SPLAT, SPZ, SOG, KSPLAT, lod-meta.json, meta.json or a zip of one of them.')
    if path.suffix.lower()=='.splat':
        check(path.stat().st_size>0 and path.stat().st_size%32==0,'SPLAT must contain whole 32-byte records')
    if path.suffix.lower()=='.ply':
        n,props,offset,lines=header(path)
        fields={p[-1] for p in props}
        packed={'packed_position','packed_rotation','packed_scale','packed_color'}<=fields
        check(packed or (set(REQUIRED)<=fields and ('opacity' in fields or 'opacity_linear' in fields)),
              'Not a 3D Gaussian PLY. Expected rotation, scale, opacity and DC color.')
        if not packed and all(p[0]=='float' for p in props) and 'format binary_little_endian 1.0' in lines:
            check(path.stat().st_size>=offset+n*4*len(props),'Truncated PLY')
        return n

def read(path):
    n,props,offset,lines=header(path)
    check('format binary_little_endian 1.0' in lines,'Expected little endian reader output')
    types={'float':'<f4','double':'<f8','uchar':'u1','uint':'<u4','int':'<i4','ushort':'<u2','short':'<i2','char':'i1'}
    dtype=np.dtype([(name,types[kind]) for kind,name in props])
    check(offset+dtype.itemsize*n<=path.stat().st_size,'Short normalized PLY')
    return np.memmap(path,dtype,mode='r',offset=offset,shape=(n,))

def columns(rows,keys):
    return np.column_stack([rows[k] for k in keys]).astype(np.float32,copy=False)

def quantise(pos,q,scale,alpha,rgb,sh):
    """A compact page, codec zlib-quant-1: the positions as the player reads them, and the bytes after the group boxes.
    The layout is described in web/convert/core.mjs. All arithmetic is in doubles on float32 inputs."""
    n=len(pos);starts=np.arange(0,n,64);run=np.arange(n)//64
    def stride(lo,hi,top):
        step=np.atleast_1d(((np.asarray(hi,'f8')-lo)/top).astype('f4'));step[~(step>0)]=1
        return step
    def pick(x,lo,step,top):return np.clip(np.floor((np.asarray(x,'f8')-lo)/step+.5),0,top)
    lo=np.minimum.reduceat(pos,starts,axis=0);step=stride(lo,np.maximum.reduceat(pos,starts,axis=0),16383).reshape(-1,3)
    p=pick(pos,lo[run],step[run].astype('f8'),16383)
    where=(lo[run].astype('f8')+(p*step[run].astype('f8')).astype('f4')).astype('f4')
    a=np.rint(q*np.float32(32767)).astype('f8');big=np.abs(a).argmax(axis=1);length=np.sqrt((a*a).sum(axis=1))
    sign=np.where(a[np.arange(n),big]<0,-1.,1.)/length
    t=pick(a*sign[:,None]*0.7071067811865476+.5,0,1/1023,1023).astype('<u4')[np.arange(4)!=big[:,None]].reshape(n,3)
    word=big.astype('<u4')|t[:,0]<<2|t[:,1]<<12|t[:,2]<<22
    def ranged(v,top):
        if v.size==0:return np.float32(0),np.float32(1),v
        low=np.float32(v.min());step=stride(low,np.float32(v.max()),top)[0]
        return low,step,pick(v,low,np.float64(step),top)
    sLo,sStep,s=ranged(scale,1023);cLo,cStep,c=ranged(rgb,255);hLo,hStep,h=ranged(sh,255)
    cols=np.hstack([p.astype('<u2').view('u1').reshape(n,6),word.view('u1').reshape(n,4),s.astype('<u2').view('u1').reshape(n,6),
                    pick(alpha,0,1/255,255).astype('u1').reshape(n,1),c.astype('u1'),h.astype('u1').reshape(n,-1)])
    head=np.hstack([lo,step]).astype('<f4').tobytes()+np.array([sLo,sStep,cLo,cStep,hLo,hStep],'<f4').tobytes()
    return where,head+np.ascontiguousarray(cols.T).tobytes()

def pack(rows,compact=True):
    n=len(rows)
    names=rows.dtype.names
    check(set(REQUIRED)<=set(names),'Missing Gaussian attributes after decoding')
    rest=sum(k.startswith('f_rest_') for k in names)
    check(rest in (0,9,24,45),'Only SH degrees 0-3 supported')
    stride=36+4*((rest+1)//2)
    buf=np.zeros((n,stride),dtype='u1')
    def put(offset,a,dtype):
        data=np.ascontiguousarray(a,dtype=dtype)
        check(np.isfinite(data).all(),'Attribute cannot be represented')
        raw=data.view('u1').reshape(n,-1)
        buf[:,offset:offset+raw.shape[1]]=raw
    pos=columns(rows,'xyz')
    q=columns(rows,['rot_'+str(k) for k in range(4)])
    norm=np.linalg.norm(q,axis=1,keepdims=True)
    check(np.all(np.isfinite(norm)&(norm>1e-10)),'Invalid rotation')
    q/=norm
    scale=columns(rows,['scale_'+str(i) for i in range(3)])
    check(np.all((scale>=-60)&(scale<=40)),'Invalid log scale')
    rgb=columns(rows,['f_dc_'+str(i) for i in range(3)])
    if 'opacity_linear' in names: alpha=rows['opacity_linear']
    else: alpha=1/(1+np.exp(-np.clip(rows['opacity'],-80,80)))
    check(np.isfinite(alpha).all(),'Invalid opacity')
    sh=columns(rows,['f_rest_'+str(i) for i in range(rest)]) if rest else np.zeros((n,0),'f4')
    if compact:
        check(np.isfinite(sh).all(),'Attribute cannot be represented')
        # The boxes must hold the positions the player reads back.
        pos,planes=quantise(pos,q,scale,np.clip(alpha,0,1).astype('f4'),rgb,sh)
    else:
        put(0,pos,'<f4');put(12,np.rint(q*32767),'<i2')
        put(20,scale,'<f2');put(26,np.clip(alpha,0,1),'<f2');put(28,rgb,'<f2')
        if rest:put(36,sh,'<f2')
        planes=buf.T.tobytes()
    # Reconstruct the stored scales before expanding bounds. The padding covers every orientation.
    pad=4*np.exp(scale.astype('f2').astype('f4').max(axis=1,keepdims=True))
    starts=np.arange(0,n,64)
    box=np.zeros((len(starts),8),dtype='<f4')
    box[:,:3]=np.minimum.reduceat(pos-pad,starts,axis=0)
    box[:,4:7]=np.maximum.reduceat(pos+pad,starts,axis=0)
    check(np.isfinite(box).all(),'Invalid bounds')
    payload=box.tobytes()+planes
    data=zlib.compress(payload,5)
    check(zlib.decompress(data)==payload,'Compression check')
    return data,rest,pos

def bake(src,dest,compact=True):
    src=Path(src);dest=Path(dest)
    before=inspect_input(src)
    check(dest.suffix.lower()=='.rigs' and not dest.exists(),'Choose a new .rigs output')
    check(CLI.is_file(),'Run npm ci in tools/gs_import first')
    dest.parent.mkdir(parents=True,exist_ok=True)
    with tempfile.TemporaryDirectory(dir=dest.parent) as tmp:
        tmp=Path(tmp);canonical=tmp/'source.ply'
        if src.suffix.lower()=='.zip':
            inner=unzip(src,tmp/'zip');before=inspect_input(inner)
            transform(inner,canonical)
        else:transform(src,canonical)
        n=header(canonical)[0]
        check(not before or before==n,'Source count changed during import')
        if src.suffix.lower()=='.splat':check(n==src.stat().st_size//32,'SPLAT count mismatch')
        source=read(canonical)
        try:
            originalSH=sum(k.startswith('f_rest_') for k in source.dtype.names)
            for start in range(0,n,131072):
                part=source[start:start+131072]
                for k in REQUIRED:
                    check(np.isfinite(part[k]).all(),'Non-finite '+k)
                check(np.all(sum(part['rot_'+str(i)]**2 for i in range(4))>1.e-20),'Zero quaternion')
        finally:source._mmap.close()
        del part,source
        chunks=[];counts=[];current=canonical;count=n
        for cap in (200000,50000):
            if count<=cap and chunks:break
            if count>cap:
                reduced=tmp/f'tier{cap}.ply'
                transform(current,reduced,'--decimate-adaptive',str(cap))
                current=reduced
            ordered=tmp/f'ordered{cap}.ply'
            transform(current,ordered,'--morton-order')
            rows=read(ordered);count=len(rows)
            try:
                check(count==min(n,cap),'Unexpected tier count')
                data,rest,pos=pack(rows,compact)
            finally:rows._mmap.close()
            check(rest==originalSH,'Reader changed SH degree')
            if not chunks:
                center=np.percentile(pos,[1,99],axis=0).mean(axis=0)
                radius=max(float(np.percentile(np.linalg.norm(pos-center,axis=1),99)),1e-5)
            chunks.append(data);counts.append(count)
        h=dict(profile='static-gs-1',sourceCount=n,counts=counts,rest=rest,center=center.tolist(),radius=radius,
               sizes=list(map(len,chunks)),frames=1,fps=1,space='PLY',codec='zlib-quant-1' if compact else 'zlib-planes')
        raw=json.dumps(h,separators=(',',':'),allow_nan=False).encode()
        with (tmp/'clip').open('wb') as f:
            f.write(struct.pack('<4sII',b'RGS6',len(raw),zlib.crc32(raw)));f.write(raw)
            for d in chunks:f.write(d)
        os.rename(tmp/'clip',dest)
    return dict(h,bytes=dest.stat().st_size,sourceBytes=src.stat().st_size)

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source',type=Path);parser.add_argument('output',type=Path)
    parser.add_argument('--legacy',action='store_true',help='larger pages that players before 0.1.15 read')
    # This script keeps the harmonics of every splat. For a palette, convert with --legacy and rewrite the result
    # with tools/gs_import/compact.mjs.
    args=parser.parse_args()
    print(json.dumps(bake(args.source,args.output,not args.legacy),indent=2))
