"""PC-only matched camera and alpha checks for the Church Near preset."""
from pathlib import Path
import cv2,numpy as np,json
out=Path('outputs/Overdraw')
src=Path('outputs/Residency')
poses=[11,431,1007,1583]
def check(name):
    d=src/('Church-'+name)
    rows=np.genfromtxt(d/'frames.csv',names=True,delimiter=',')
    assert len(rows)==150 and max(rows['selected'])<=62500 and 50000<=min(rows['target'])<=max(rows['target'])<=62500
    assert np.all((rows['drawn']>0)&(rows['drawn']<=rows['selected']))
    if name=='Unscaled':
        ref=np.genfromtxt(src/'Church-Near/frames.csv',names=True,delimiter=',')
        assert all(np.array_equal(rows[k],ref[k]) for k in rows.dtype.names if k!='ms'), 'Ablation must use the same cuts'
    last=rows[-1]
    result={k:int(last[k]) for k in ('offscreen','hits','entries','ready','loads','evictions','bytes','buffers','changes')}
    result.update(missing=rows['missing'].mean(),peak=int(rows['selected'].max()),pending=rows['missing'].tolist(),
        offFraction=100*np.ptp(rows['offscreen'])/np.ptp(rows['loads']),readyFraction=100*last['ready']/last['entries'])
    err=[];alpha=[];small=0
    for i in poses:
        pic=cv2.imread(str(d/f'view{i}-0.png')).astype('f')
        target=cv2.imread(str(src/f'Church-ref{i}.png')).astype('f')
        a=cv2.imread(str(d/f'alpha{i}.png'),-1)[:,:,3]
        err.append(float(np.mean((pic-target)**2)))
        assert np.any(a<255) and a.max()==255
        alpha.append(a)
        _,_,stats,_=cv2.connectedComponentsWithStats((a<128).astype('u1'))
        x,y,w,h,area=stats.T
        small+=int(area[(x>0)&(y>0)&(x+w<750)&(y+h<824)&(area<=64)].sum())
    a=np.stack(alpha)
    result.update(psnr=10*np.log10(65025/np.mean(err)),shots=(10*np.log10(65025/np.array(err))).tolist(),
        alpha=100*a.mean()/255,low=int((a<128).sum()),gaps=small)
    print(name,{k:round(v,3) for k,v in result.items() if not isinstance(v,list)})
    return result
report={n:check(n) for n in ('Indexed','Near','Unscaled')}
assert (Path('outputs/MMA/frame0.png').read_bytes()==Path('outputs/MMA/frame1619.png').read_bytes())
assert len({Path(f'outputs/MMA/frame{i}.png').read_bytes() for i in range(0,1601,400)})==5
(out/'near.json').write_text(json.dumps(report,indent=2))
(out/'near.js').write_text('window.near='+json.dumps(report)+';')
