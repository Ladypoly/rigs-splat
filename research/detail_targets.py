"""Cache training data only, before adaptive fitting. Run in the OpenEXR environment."""
import numpy as np
from surface_observe import channels
from surface_model import ROOT,read
from progress import report
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor

OUT=Path('outputs/Detail')
def export(item):
    i,c=item
    path=OUT/'train'/f"{i}-{c['name']}.npy"
    if path.exists():return
    d=channels(ROOT/'train'/str(i)/c['name']/'000000.exr')
    rgba=np.stack([d['Combined.'+k] for k in 'RGBA'],axis=-1)
    a=rgba[:,:,3:]
    rgb=(rgba[:,:,:3]/np.maximum(a,1e-6)).clip(0,1)
    rgb=np.where(rgb<=.0031308,12.92*rgb,1.055*rgb**(1/2.4)-.055)*a
    out=np.concatenate([rgb,a,d['Depth.Z'][:,:,None].clip(0,100),d['Object Index.X'][:,:,None]],axis=-1)
    np.save(path,out.astype('f2'))

if __name__=='__main__':
    (OUT/'train').mkdir(exist_ok=True,parents=True)
    with ThreadPoolExecutor(max_workers=5) as pool:
        for i in read(ROOT/'info.json')['train']:
            cams=read(ROOT/'train'/str(i)/'rig.json')['cameras']
            report('Adaptive detail · Preparing training images',f'Reading color, depth and object masks from 32 views of frame {253+i}. The 36 Blender comparisons stay separate.')
            list(pool.map(export,[(i,c) for c in cams]))
            print(i,flush=True)
