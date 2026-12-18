"""Independent transforms, Python/JS agreement and malformed RIGS input checks."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import zlib
import numpy as np

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'research'))
from rigs import encode, Reader


def synthetic(root):
    clip = dict(frames=3,fps=24,name='Fixture',width=32,height=32,center=[0,0,0],radius=3,cameras=[])
    rows = np.array([[1,0,0,1,.5,.5,0,0,0,1,.5,.8,.2,1],
                     [0,1,0,1,.5,.5,0,0,0,1,.2,.3,.1,.7]])
    path = root/'tiny.rigs'
    r = np.eye(4)
    turn = np.diag([-1,-1,1,1])
    shift = np.eye(4)
    shift[:3,3] = [1,2,-1]
    groups = [dict(id=22,matrices=[r,turn,shift]), dict(id=9,matrices=[r,r,r])]
    encode(path,clip,rows,[9,22],groups,block=2)
    parity(path, root)
    reader = Reader(path)
    assert np.allclose(reader.frame(2)[:,:3],[[1,0,0],[1,3,-1]])
    assert np.allclose(reader.frame(1)[:,:3],[[1,0,0],[0,-1,0]])
    assert np.allclose(reader.frame(0),rows,atol=.002)
    original = path.read_bytes()
    for pos in (0,15,reader.offsets[1]-1,len(original)-1,None):
        damaged = bytearray(original)
        if pos is None:
            damaged.pop()
        else:
            damaged[pos] ^= 1
        path.write_bytes(damaged)
        try:
            Reader(path).frame(2)
        except (ValueError,zlib.error):
            continue
        raise AssertionError('Corruption accepted')


def parity(path, root, level=None):
    reader = Reader(path,level)
    m = reader.meta
    # Compare every component for regularly spaced persistent IDs, at every pose.
    code = """
    import {openRigs} from './web/rigs.mjs';
    import {readFileSync,writeFileSync} from 'node:fs';
    const buf=readFileSync(process.argv[1]);
    const d=await openRigs(async(at,n)=>buf.subarray(at,at+n),Number(process.argv[3]));
    const out=new Float32Array(d.clip.frames*Math.ceil(d.ids.length/97)*14);
    let at=0;
    for(let i=0;i<d.clip.frames;i++){
      const rows=await d.frame(i);
      for(let j=0;j<d.ids.length;j+=97){out.set(rows.subarray(14*j,14*j+14),at);at+=14;}
    }
    writeFileSync(process.argv[2],out);
    """
    target = root/'sample.f32'
    subprocess.run(['node','--input-type=module','-e',code,str(path),str(target),str(reader.level)],check=True)
    js = np.fromfile(target,'<f4').reshape(m['frames'],-1,14)
    peak = 0.
    for i in reversed(range(m['frames'])):
        frame = reader.frame(i)[::97]
        np.testing.assert_allclose(frame,js[i],atol=6e-6,rtol=1e-6)
        peak = max(peak,float(np.abs(frame-js[i]).max()))
    print(path,js.shape,'max component difference',peak)


if __name__ == '__main__':
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        synthetic(root)
        if '--synthetic-only' not in sys.argv:
            for name in ('Robot','Nautilus'):
                parity(Path('outputs')/(name+'.rigs'),root)
