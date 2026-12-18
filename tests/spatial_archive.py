"""Audit the delivered archive independently of its page builder."""
from pathlib import Path
import numpy as np, struct, json, zlib, sys, hashlib
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'tools/gs_import'))
from convert import read, pack

def verify(src,path):
    rows=read(src)
    # Match the entire multiset of packed records, including coincident centers.
    def digest(data):
        return [hashlib.blake2b(row,digest_size=16).digest() for row in data]
    with path.open('rb') as f:
        sig,size,crc=struct.unpack('<4sII',f.read(12))
        meta=f.read(size)
        assert sig==b'RGS6' and zlib.crc32(meta)==crc
        h=json.loads(meta)
        assert h['profile']=='spatial-gs-1' and len(rows)==h['sourceCount']==3000000
        counts=np.array(h['counts']).reshape(4,1024)
        assert counts.sum(axis=1).tolist()==[50000,200000,750000,3000000]
        sizes=h['sizes']
        assert len(sizes)==3073
        stored=[]
        for i,(size,n) in enumerate(zip(sizes,[50000]+counts[1:].flatten().tolist())):
            data=zlib.decompress(f.read(size))
            assert len(data)==128*n
            if i>=2049:
                records=np.frombuffer(data,'u1').reshape(128,n).T.copy()
                xyz=records[:,:12].copy().view('<f4')
                box=np.array(h['boxes'][10*(i-2049):][:6])
                assert (xyz>=box[:3]-1e-5).all() and (xyz<=box[3:]+1e-5).all()
                stored.extend(digest(records))
        assert not f.read(1)
    print('All pages and leaf bounds OK',flush=True)
    source=[]
    for i in range(0,len(rows),125000):
        part=rows[i:i+125000]
        compressed,k,_=pack(part)
        assert k==45
        records=np.frombuffer(zlib.decompress(compressed),'u1',offset=32*((len(part)+63)//64)).reshape(128,-1).T.copy()
        source.extend(digest(records))
    assert sorted(source)==sorted(stored)
    print('Verified',len(source),'original packed SH3 records including duplicate multiplicity')
if __name__=='__main__':verify(*map(Path,sys.argv[1:]))
