"""Measure real Unity render targets using the same Cycles foreground as the v6 study."""
import json,csv
from pathlib import Path
import numpy as np
from PIL import Image
from surface_score import dilate,channels
from progress import report
out=Path('outputs/UnityV6')
studio=Path('outputs/SurfaceStudy')
web=Path('outputs/V6')
def load(p):
    with Image.open(p) as im:return np.asarray(im.convert('RGB'),dtype=np.float32)
rows=list(csv.DictReader((out/'sweep.csv').open()))
assert len(rows)==288
data={'peaks':{},'views':[]}
for n in (25000,50000,100000,200000):
    group=[r for r in rows if int(r['limit'])==n]
    assert [int(r['frame']) for r in group]==list(range(72))
    peak=max(int(r['selected']) for r in group)
    assert 0<peak<=n
    data['peaks'][n]=peak
for zoom,folder in [(1,'wide'),(2,'mid'),(4,'close')]:
    report('Unity v6 | Measuring PC images',f'{zoom}× camera. Checking the Unity mobile and quality presets against Blender and the matching WebGL renders.')
    result=data[folder]={}
    acc={v:np.zeros(5) for v in ['quality','mobile']}
    for frame in json.loads((studio/'info.json').read_text())['test']:
        for j in range(3):
            name=f'{frame}_{j}.png'
            ref=load(web/folder/'reference'/name)
            root=studio/'test' if zoom==1 else web/folder
            alpha=channels(root/str(frame)/f'cam-{j:03d}'/'000000.exr')['Combined.A']
            mask=dilate(alpha>.01,5)
            entry=dict(zoom=zoom,pose=frame,camera=j)
            for profile,key in [('quality','v6'),('mobile','mobile')]:
                browser=load(web/folder/key/name)
                unity=load(out/profile/f'{zoom}_{name}')
                assert unity.shape==ref.shape==(576,576,3) and unity.max()>80
                err=(unity-ref)[mask]
                e=(unity-browser)[mask]
                acc[profile]+=[(err**2).sum(),np.abs(err).sum(),np.abs(e).sum(),err.size,((browser-ref)[mask]**2).sum()]
                entry[profile]=float(-10*np.log10((err**2).mean()/65025))
            data['views'].append(entry)
    for profile,(ss,ma,diff,n,ws) in acc.items():
        result[profile]=dict(blenderPSNR=10*np.log10(n*65025/ss),blenderMAE=ma/n,webMAE=diff/n,webPSNR=10*np.log10(n*65025/ws))
    print(folder,result,flush=True)
(out/'metrics.json').write_text(json.dumps(data,indent=2,allow_nan=False))
