"""Compare the streamed Unity frames with the existing Unity and Cycles captures."""
from pathlib import Path
import numpy as np
from PIL import Image
import json,csv
from surface_score import dilate,channels
out=Path('outputs/UnityStream')
base=out.parent/'UnityV6'
v6=out.parent/'V6'
def pixels(p):
    with Image.open(p) as im:
        return np.asarray(im.convert('RGB'),dtype=np.float32)
def psnr(ss,n):
    return float(10*np.log10(65025*n/ss))
result={}
for file in ['cuts','vk']:
    if (out/(file+'.csv')).exists():
        cuts=list(csv.DictReader((out/(file+'.csv')).open()))
        assert len(cuts)==288
        assert all(0<int(r['selected'])<=int(r['limit'])<=200000 for r in cuts)
        result[file]=max(int(r['selected']) for r in cuts)
for z,label in zip([1,2,4],['wide','mid','close']):
    sums={k:np.zeros(6) for k in ['mobile','quality']}
    for t in (1,6,13,19,26,32,36,43,50,56,63,71):
        for cam in range(3):
            root=Path('outputs/SurfaceStudy/test') if z==1 else v6/label
            mask=dilate(channels(root/str(t)/f'cam-{cam:03d}'/'000000.exr')['Combined.A']>.01,5)
            ref=pixels(v6/label/'reference'/f'{t}_{cam}.png')
            for k in sums:
                f=Path(k)/f'{z}_{t}_{cam}.png'
                old,new=pixels(base/f),pixels(out/f)
                assert new.shape==old.shape==ref.shape==(576,576,3) and new.max()>80
                def score(a):
                    return np.sum((a[mask]-ref[mask])**2,dtype=np.float64)
                sums[k]+=[score(old),score(new),mask.sum()*3,np.abs(new-old).sum(),new.size,int(np.array_equal(new,old))]
                if (k,z,t,cam)==('quality',4,32,0):
                    result['first']=[psnr(score(a),mask.sum()*3) for a in (pixels(out/'first.png'),new)]
    for k,(a,b,n,err,m,eq) in sums.items():
        result.setdefault(k,{})[label]=dict(eager=psnr(a,n),stream=psnr(b,n),mae=err/m,identical=int(eq))
print(result)
(out/'score.json').write_text(json.dumps(result,indent=2))
