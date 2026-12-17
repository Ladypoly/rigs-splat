"""Matched-view stereo update audit. Render the previous and current cut at one pose."""
import cv2,numpy as np,json
from pathlib import Path
from skimage.metrics import structural_similarity
d=Path('outputs/Smooth')
frames=np.r_[np.arange(-355,-60),np.arange(40,160),np.arange(550,640),np.arange(1125,1220)]
def measure(name):
    trace=np.genfromtxt(d/(name+'.csv'),names=True,delimiter=',')
    assert len(trace)==2412 and np.all(trace['selected']<=62500) and np.all(trace['drawn']<=trace['selected'])
    assert trace['missing'][-1]==0 and trace['target'][-1]==62500
    t=trace[360:2160]
    last=t[-1]
    result=dict(peak=int(trace['selected'].max()),mean=t['drawn'].mean(),pending=t['missing'].mean(),
      ready=100*last['ready']/last['entries'],loads=int(last['loads']),traffic=last['bytes']/1e6,
      outside=100*np.ptp(t['offscreen'])/np.ptp(t['loads']),switch=int(np.ptp(t['changes'])),jumps=int(np.ptp(t['changes']-t['blends'])),cut=int(np.ptp(t['interrupted'])))
    ref=cv2.imread('outputs/Overdraw/tower-ref.png')
    pic=cv2.imread(str(d/f'tower-{name}.png'))
    result.update(psnr=cv2.PSNR(ref,pic),ssim=structural_similarity(ref,pic,channel_axis=2,data_range=255))
    coverage=np.stack([cv2.imread(str(d/f'{name}{i}-alpha.png'),-1)[:,:,3] for i in [11,431,1007,1583]])
    result['low']=int((coverage<128).sum())
    a,b=[cv2.imread(str(d/f'{name}{i}.png')) for i in ['-1','Right']]
    assert a.shape==(824,750,3) and cv2.absdiff(a,b).mean()>.2
    raw=np.memmap(d/f'{name}.raw',dtype='u1',mode='r',shape=(len(frames),2,824,750))
    stats=[]
    for f,(prev,curr) in zip(frames,raw):
        # Ignore the outer 5 percent where geometry enters and leaves view.
        delta=cv2.absdiff(prev,curr)[41:-41,38:-38]
        stats.append([delta.mean(),(delta>20).sum(),cv2.boxFilter(delta,cv2.CV_32F,(32,32)).max()])
    stats=np.array(stats)
    for k,sel in [('cold',frames<0),('moving',(frames>0)&~np.isin(frames,[576,577,1152,1153]))]:
        x=stats[sel]
        result[k]=dict(mean=x[:,0].mean(),changed=x[:,1].mean(),peak=x[:,1].max(),patch95=np.percentile(x[:,2],95),patchMax=x[:,2].max(),worst=int(frames[sel][np.argmax(x[:,2])]))
    result['snap']=stats[np.isin(frames,[576,577,1152,1153]),1].tolist()
    print(name,{k:round(v,4) if not isinstance(v,(dict,list)) else v for k,v in result.items()})
    result['curve']=np.round(stats[:,2],2).tolist()
    return result
report={n:measure(n) for n in ('Near','Radial','Smooth')}
(d/'stats.json').write_text(json.dumps(report,indent=2))
(d/'stats.js').write_text('window.stats='+json.dumps(report)+';')
