"""Validate Quest 2 stereo movement logs separately from settled on-device images."""
import json,re,sys
from pathlib import Path
import cv2,numpy as np
from skimage.metrics import structural_similarity
out=Path('outputs/Surface')
ref=Path('outputs/Residency')
poses=[11,431,1007,1583]
y,x=np.ogrid[0:824,0:750]
center=(x-374.5)**2+(y-411.5)**2<=(412*np.tan(np.deg2rad(12)))**2
def load(file):
    image=cv2.imread(str(file))
    assert image is not None and image.shape==(824,750,3) and image.std()>5,file
    return image
def grad(a):
    g=cv2.cvtColor(a.astype('f'),cv2.COLOR_BGR2GRAY)
    return cv2.magnitude(cv2.Sobel(g,-1,1,0),cv2.Sobel(g,-1,0,1))
def run(folder,scene,prefix):
    name=prefix+scene
    a=np.genfromtxt(folder/(name+'.csv'),names=True,delimiter=',')
    assert len(a)==1800 and np.all(a['frame']==np.arange(1800))
    assert np.all(a['width']==750) and np.all((a['selected']>0)&(a['selected']<=62500))
    assert np.all((a['target']>=50000)&(a['target']<=62500))
    log=(folder/(name+'.log')).read_text('utf-8-sig')
    assert 'single=True' in log and 'multi=True' in log and 'api=Vulkan' in log
    assert 'Haus route complete '+name in log and 'RIGS views complete '+name in log
    instances=[int(x) for x in re.findall(r'RIGS instances=(\d+)',log)]
    assert instances and min(instances)>0 and max(instances)<=62500,(name,instances)
    ms=a['ms'];assert ms.min()>0
    scores=[]
    for frame in poses:
        assert re.search(fr'RIGS view {name} {frame} selected=\d+ drawn=[1-9]\d* pending=0',log)
        src=load(ref/f'{scene}-ref{frame}.png')
        pic=load(folder/f'{name}{frame}.png')
        diff=(src.astype('f')-pic)**2
        score=structural_similarity(src,pic,channel_axis=2,data_range=255)
        scores.append([diff.mean(),diff[center].mean(),diff[~center].mean(),score,abs(grad(src)-grad(pic)).mean()])
    full,cen,outer,ss,edge=np.mean(scores,axis=0)
    psnr=lambda mse:10*np.log10(65025/mse)
    r=dict(fps=1000/ms.mean(),late=int((ms>1000/48).sum()),p99=np.percentile(ms,99),worst=ms.max(),
           selected=int(a['selected'].max()),mean=a['selected'].mean(),psnr=psnr(full),center=psnr(cen),
           outer=psnr(outer),ssim=ss,edge=edge,loads=int(np.ptp(a['loads'])),evictions=int(np.ptp(a['evictions'])),
           changes=int(np.ptp(a['switches'])),missing=a['missing'].mean(),maxTarget=int(a['target'].max()),
           trend=(1000/ms.reshape(-1,72).mean(axis=1)).tolist(),shots=[psnr(x[0]) for x in scores])
    print(name,' '.join(f'{k}={v:.3f}' for k,v in r.items() if not isinstance(v,list)))
    return r
if __name__=='__main__':
    data={s:{m:run(out,s,m) for m in (sys.argv[1:] or ['base','fine'])} for s in ['Haus','Church']}
    (out/'results.json').write_text(json.dumps(data,indent=2))
    (out/'results.js').write_text('window.data='+json.dumps(data)+';')
