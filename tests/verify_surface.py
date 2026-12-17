"""Verify every compressed source tier page and the full cost of the new pinned set."""
import struct,json,zlib
from pathlib import Path
import numpy as np
def header(f):
    m,n,c=struct.unpack('<4sII',f.read(12))
    h=f.read(n)
    assert m==b'RGS6' and c==zlib.crc32(h)
    h=json.loads(h)
    off=f.tell()+np.r_[0,np.cumsum(h['sizes'])]
    assert off[-1]==f.seek(0,2)
    return h,off
with Path('outputs/Residency/Church-Spatial.rigs').open('rb') as a, Path('outputs/Surface/Church-Fine.rigs').open('rb') as b:
    old,o=header(a)
    new,n=header(b)
    c=old['cells']
    assert new['cells']==c+1
    counts=np.array(new['counts']).reshape(4,c+1)
    assert counts.sum(axis=1).tolist()==[50000,200000,1500000,23925644]
    assert counts[:,-1].tolist()==[1536,0,0,0]
    assert np.array_equal(counts[3,:c],np.array(old['counts']).reshape(4,c)[3])
    b.seek(n[0])
    for i,sz in enumerate(new['sizes'][:1+2*(c+1)]):
        expected=50000 if i==0 else counts[1:].reshape(-1)[i-1]
        assert len(zlib.decompress(b.read(sz)))==84*expected
    a.seek(o[1+2*c])
    for i in range(c):
        assert a.read(old['sizes'][1+2*c+i])==b.read(new['sizes'][1+2*(c+1)+i])
    assert zlib.decompress(b.read())==b''
    print('Church Fine verified, all 4096 original leaf pages match byte for byte.')
