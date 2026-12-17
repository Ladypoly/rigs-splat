"""Check nested layers, original identities, exact motion and browser parity."""
from rigs_codec import parity, Reader, encode
import tempfile
from pathlib import Path
import numpy as np
from rigs import unpack
from rigs2 import predict


def verify(name,root):
    old=Reader(Path('outputs')/{'Tree':'TreeCreature/scene.rigs','Perch':'Progressive/Perch/Perch-v1.rigs'}.get(name,name+'.rigs'))
    path=Path('outputs/Progressive')/(name+'.rigs')
    prior=[]
    for level in range(1,5):
        reader=Reader(path,level)
        assert np.isin(prior,reader.ids).all()
        prior=reader.ids
        assert np.array_equal(old.slots[prior],reader.slots)
        assert np.array_equal(old.base[prior,10:],reader.base[:,10:])
        parity(path,root,level)
    assert np.array_equal(prior,np.arange(len(old.base)))
    for i in range(len(old.meta['sizes'])-1):
        count=reader.tracks*min(old.meta['block'],old.meta['frames']-i*old.meta['block'])
        a=unpack(old.read(i+1),count,14)
        b=unpack(reader.read(i+4),count,14)
        assert np.array_equal(a,predict(b.view('<u2'),reader.tracks,True).view('u1'))
    # A broken last refinement must not interfere with the preview.
    data=bytearray(path.read_bytes())
    data[reader.offsets[4]-1]^=1
    bad=root/'broken.rigs'
    bad.write_bytes(data)
    Reader(bad,1).frame(reader.meta['frames']-1)
    import zlib
    try:
        Reader(bad)
    except (zlib.error,ValueError):
        return
    raise AssertionError('Damaged geometry passed validation')


if __name__=='__main__':
    with tempfile.TemporaryDirectory() as tmp:
        root=Path(tmp)
        for name in ['Nautilus','Robot','Tree','Perch']:
            verify(name,root)
        clip=dict(name='General',width=100,height=100,center=[0]*3,radius=1,cameras=[],frames=2,fps=24)
        for count in (1,9,47):
            p=root/f'{count}.rigs'
            rows=np.tile([0,0,0,.1,.2,.3,.5,.5,.5,.5,.1,.2,.3,.7],(count,1))
            encode(p,clip,rows,[1]*count,[dict(id=1,matrices=[np.eye(4)]*2)],version=2)
            assert not Reader(p).meta['disc']
            parity(p,root)
