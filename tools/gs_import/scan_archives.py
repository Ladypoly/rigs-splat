"""Local integration test. Import the finest Lioness LOD and process Church in bounded batches."""
from pathlib import Path
import tempfile,zipfile,shutil,json,zlib,struct,sys,re
import numpy as np
from convert import header,read,transform,bake,check
out=Path('outputs/Motion/scans')
out.mkdir(exist_ok=True,parents=True)
def join(parts,dest):
    count=0;props=None
    for p in parts:
        n,fields,_,lines=header(p)
        if props is None:props=fields
        check(fields==props and 'format binary_little_endian 1.0' in lines,'schema mismatch')
        count+=n
    with dest.open('wb') as f:
        f.write(('\n'.join('element vertex '+str(count) if l.startswith('element vertex ') else l for l in lines)+'\nend_header\n').encode())
        for p in parts:
            with p.open('rb') as src:
                src.seek(header(p)[2]);shutil.copyfileobj(src,f)
    return count
def lioness(z,tmp):
    meta=json.loads(z.read('lod-meta.json'))
    parts=[]
    for name in meta['filenames']:
        if not re.fullmatch('0_[0-9]+/meta[.]json',name):continue
        tile=tmp/(name.split('/')[0]+'.sog')
        with zipfile.ZipFile(tile,'w') as f:
            for leaf in ['meta.json','means_l.webp','means_u.webp','quats.webp','scales.webp','sh0.webp','shN_centroids.webp','shN_labels.webp']:
                f.writestr(leaf,z.read(name.replace('meta.json',leaf)))
        ply=tile.with_suffix('.ply')
        transform(tile,ply)
        parts.append(ply)
    src=tmp/'source.ply'
    n=join(parts,src)
    check(n==meta['counts'][0],'finest level count')
    return src,n
def church(z,tmp):
    parts=[]
    with z.open('scene.ply') as f:
        lines=[]
        for _ in range(100):
            line=f.readline(256).decode().strip()
            if line=='end_header':break
            lines.append(line)
        check('format binary_little_endian 1.0' in lines and lines[2]=='element vertex 23925644','wrong Church sample')
        check(len(lines)==41 and all(l.startswith('property float ') for l in lines[3:]),'expected SH2')
        n=23925644
        # Roughly one million candidates for the global adaptive reduction. Each record participates once.
        for i in range(16):
            size=(i+1)*n//16-i*n//16
            path=tmp/'chunk.ply'
            lines[2]='element vertex '+str(size)
            with path.open('wb') as dst:
                dst.write(('\n'.join(lines)+'\nend_header\n').encode())
                block=f.read(size*152);check(len(block)==size*152,'short read')
                dst.write(block);del block
            reduced=tmp/f'block{i}.ply'
            transform(path,reduced,'--decimate-adaptive','65536')
            parts.append(reduced)
            print('Church',i+1,'/ 16',flush=True)
        check(not f.read(1),'extra bytes')
    src=tmp/'source.ply'
    check(join(parts,src)==1048576,'lost block')
    return src,n
def test(name,filename,read_archive):
    path=out/(name+'.rigs')
    if path.exists():return
    with tempfile.TemporaryDirectory(dir=out) as folder,zipfile.ZipFile(Path.home()/'Downloads'/filename) as z:
        (out/(name+'-license.txt')).write_bytes(z.read('license.txt'))
        src,total=read_archive(z,Path(folder))
        info=bake(src,path)
        info['inputGaussians']=total
        info['source']=filename
        check(info['counts']==[200000,50000],'tier count')
        with path.open('rb') as f:
            sig,n,crc=struct.unpack('<4sII',f.read(12))
            h=f.read(n); check(sig==b'RGS6' and zlib.crc32(h)==crc,'bad index')
            for size,count in zip(info['sizes'],info['counts']):
                raw=zlib.decompress(f.read(size))
                stride=36+4*((info['rest']+1)//2)
                check(len(raw)==32*((count+63)//64)+count*stride,'bad tier')
                data=np.frombuffer(raw,'u1',offset=32*((count+63)//64)).reshape(stride,count).T.copy()
                alpha=data[:,26:28].copy().view('<f2')
                check(np.isfinite(alpha).all() and alpha.mean()>0 and alpha.max()<=1,'bad alpha')
            check(not f.read(1),'unexpected tail')
        (out/(name+'.json')).write_text(json.dumps(info,indent=2))
        print(info,flush=True)
if __name__=='__main__':
    if 'lioness' in sys.argv:test('lioness','Lioness (Panthera Spelaea).zip',lioness)
    if 'church' in sys.argv:test('church','Church ruin (24M SH2).zip',church)
