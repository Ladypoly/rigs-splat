from pathlib import Path
import cv2,numpy as np,json
out=Path('outputs/Overdraw')
src=Path('outputs/Residency')
ref=cv2.imread(str(out/'tower-ref.png')).astype('f')
data={}
for mode in ('Indexed','Near','Unscaled'):
    d=src/('Exterior-'+mode)
    a=np.genfromtxt(d/'frames.csv',names=True,delimiter=',')
    hold=np.genfromtxt(d/'hold.csv',names=True,delimiter=',')
    assert len(a)==150 and np.all(a['selected']<=62500) and np.all(a['drawn']<=a['selected'])
    assert len(hold)==432 and list(hold['target'][[215,217,-1]])==[62500,50000,62500]
    last=a[-1]
    result={k:int(last[k]) for k in ('offscreen','hits','entries','ready','loads','evictions','bytes','buffers','changes')}
    result.update(missing=a['missing'].mean(),peak=int(a['selected'].max()),pending=a['missing'].tolist(),
        offFraction=100*np.ptp(a['offscreen'])/np.ptp(a['loads']),readyFraction=100*last['ready']/last['entries'])
    p=cv2.imread(str(out/f'tower-{mode}.png')).astype('f')
    assert p.shape==ref.shape and p.std()>10
    result.update(psnr=float(10*np.log10(65025/np.mean((p-ref)**2))))
    alpha=np.stack([cv2.imread(str(d/f'alpha{i}.png'),-1)[:,:,3] for i in [11,431,1007,1583]])
    result.update(alpha=100*alpha.mean()/255,low=int((alpha<128).sum()))
    data[mode]=result
    print(mode,{k:round(v,3) for k,v in result.items() if not isinstance(v,list)})
assert data['Near']['pending']==data['Unscaled']['pending']
(out/'exterior.json').write_text(json.dumps(data,indent=2))
(out/'exterior.js').write_text('window.exterior='+json.dumps(data)+';')
