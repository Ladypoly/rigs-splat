"""PC workload comparison. Sensitivity analysis only, no hardware throughput claim."""
import numpy as np, cv2, json
from pathlib import Path
out=Path('outputs/Motion/simulation')
data=np.genfromtxt(out/'frames.csv',names=True,delimiter=',')
anchor=json.loads((out.parent/'metrics.json').read_text())['routeB']
groups=[]
for w,b,n in dict.fromkeys(zip(data['width'],data['budget'],data['near'])):
    a=data[(data['width']==w)&(data['budget']==b)&(data['near']==n)]
    assert len(a)==150 and np.array_equal(a['frame'],np.arange(11,1800,12))
    assert a['selected'].max()<=200000 and a['drawn'].max()<=200000 and a['drawn'].min()>0
    assert np.all(a['buffers']==56855276)
    name=f'{int(w)}-{int(b)}-{int(n)}'
    left,right=[cv2.imread(str(out/f'{name}-{eye}.png')) for eye in (0,1)]
    assert left.shape==right.shape==(int(a['height'][0]),int(w),3) and left.std()>10 and right.std()>10
    disparity=float(np.mean(cv2.absdiff(left,right)))
    assert disparity>.1
    groups.append(dict(width=int(w),height=int(a['height'][0]),budget=int(b),near=bool(n),
        pc=float(np.median(a['pcMs'])),pc95=float(np.percentile(a['pcMs'],95)),
        mean=float(np.mean(a['drawn'])),max=int(a['drawn'].max()),changes=int(np.ptp(a['changes'])),
        evictions=int(np.ptp(a['evictions'])),loads=int(np.ptp(a['loads'])),eyeDifference=disparity))
assert len(groups)==15
base=groups[0]
for g in groups:
    # Vary shares independently of desktop GPU throughput. Keep fixed overhead at 15%.
    pixels=g['width']*g['height']/(base['width']*base['height'])
    splats=g['mean']/base['mean']
    estimates=[anchor['app']*(.15+f*pixels+(.85-f)*splats) for f in (.25,.65)]
    g.update(low=min(estimates),high=max(estimates),target=1000/72)
    print(g['width'],g['budget'],int(g['near']),round(g['pc'],2),round(g['pc95'],2),round(g['low'],2),round(g['high'],2),g['changes'],g['evictions'])
(out/'work.json').write_text(json.dumps(groups,indent=2))
(out/'work.js').write_text('window.work='+json.dumps(groups)+';')
