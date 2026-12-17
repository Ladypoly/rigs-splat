"""Evaluate the 54 local D3D captures against the common 1152px full-source renders."""
from pathlib import Path
import cv2,numpy as np,csv,json
from collections import defaultdict
root=Path('outputs/Motion/detail')
data=defaultdict(list)
ref=[cv2.imread(str(root/f'ref1152/{i}.png')).astype('f') for i in range(3)]
y,x=np.mgrid[:1152,:1152];cen=((x-575.5)**2+(y-575.5)**2)<=(.35*576)**2
for r in csv.DictReader((root/'draws.csv').open()):
    i,n,b,w=[int(r[k]) for k in ('view','near','budget','width')]
    assert 0<int(r['selected'])<=b<=200000
    im=cv2.imread(str(root/f'{i}-{n}-{b}-{w}.png'))
    assert im.shape==(w,w,3) and im.std()>10
    im=cv2.resize(im.astype('f'),(1152,1152),interpolation=cv2.INTER_LINEAR)
    e=(ref[i]-im)**2
    data[n,b,w].append([e.mean(),e[cen].mean(),float(r['ms']),int(r['selected'])])
assert len(data)==18 and all(len(v)==3 for v in data.values())
d=[]
for (n,b,w),v in sorted(data.items()):
    m,c,t,count=np.mean(v,axis=0)
    d.append(dict(near=n,budget=b,width=w,db=round(float(10*np.log10(65025/m)),3),center=round(float(10*np.log10(65025/c)),3),ms=round(float(t),3),count=int(count)))
    print(n,b,w,d[-1]['db'],d[-1]['center'],d[-1]['ms'])
(root/'detail.js').write_text('window.detail='+json.dumps(d)+';')
