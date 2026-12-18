"""Spatial page membership on the near wall. Each dot is a 200k-level center."""
from pathlib import Path
import struct,zlib,json
import numpy as np
out=Path('outputs/Steady')
def sample(file):
    with file.open('rb') as f:
        h=json.loads(f.read(struct.unpack('<4sII',f.read(12))[1]))
        f.seek(h['sizes'][0],1)
        data=[]
        for i,size in enumerate(h['sizes'][1:1+h['cells']]):
            p=np.frombuffer(zlib.decompress(f.read(size)),np.uint8).reshape(84,-1)[:12].T.copy().view('<f4')
            x,y,z=p.T
            # Elevation view of the south face of the nave.
            keep=(x>-5)&(x<11)&(-y>0)&(-y<5.5)&(abs(z-.21*x+3.46)<.52)
            data.extend(zip(np.round((x[keep]+5)*75).astype(int).tolist(),np.round((y[keep]+5.5)*75).astype(int).tolist(),[i]*int(keep.sum())))
        return data
a=sample(Path('outputs/Surface/Church-Fine.rigs'))
b=sample(out/'Church-Nested.rigs')
assert sorted(p[:2] for p in a)==sorted(p[:2] for p in b)
print(len(a),len(set(p[2] for p in a)),len(set(p[2] for p in b)))
(out/'pages.js').write_text('window.pages='+json.dumps([a,b],separators=(',',':'))+';')
