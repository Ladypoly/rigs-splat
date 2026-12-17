"""Motion, fixed high, and adaptive spatial replay. All performance outside the model is from PC."""
import numpy as np, cv2, json
from pathlib import Path
out=Path('outputs/Residency')
motion=Path('outputs/Motion')
base=json.loads((motion/'simulation/work.json').read_text())[0]
anchor=json.loads((motion/'metrics.json').read_text())['routeB']['app']
f=412.
y,x=np.mgrid[0:824,0:750]
center=(x-374.5)**2+(y-411.5)**2<=(f*np.tan(np.deg2rad(12)))**2
crop=np.s_[90:734,150:600]
u=(x[crop]-374.5)/f;v=(y[crop]-411.5)/f
s,c=np.sin(np.deg2rad(.375)),np.cos(np.deg2rad(.375))
mx=(374.5+f*(u*c+s)/(c-u*s)).astype('f')
my=(411.5+f*v/(c-u*s)).astype('f')
def im(p):
    a=cv2.imread(str(p))
    stock=p.parent.name.endswith('-Stock')
    assert a is not None and a.shape==((730,664,3) if stock else (824,750,3)) and a.std()>4,p
    if stock:
        # Project onto the common grid at identical focal length. Exclude the outermost edge from the pan.
        a=cv2.remap(a,((x-374.5)*365/412+331.5).astype('f'),((y-411.5)*365/412+364.5).astype('f'),cv2.INTER_LINEAR,borderMode=cv2.BORDER_REPLICATE)
    return a
def metrics(scene,mode):
    d=out/(scene+'-'+mode)
    a=np.genfromtxt(d/'frames.csv',names=True,delimiter=',')
    assert len(a)==150 and np.all(a['frame']==np.arange(11,1800,12))
    assert np.all((a['drawn']>0)&(a['drawn']<=a['selected'])&(a['selected']<=200000))
    if mode=='Adaptive':
        assert max(a['selected'])<=62500 and 50000<=min(a['target'])<=max(a['target'])<=62500
    r={k:int(a[k][-1]) for k in ['loads','reloads','evictions','changes','blends','bytes','buffers','queue']}
    r.update(mean=a['drawn'].mean(),peak=int(max(a['drawn'])),pc=np.median(a['ms']),p95=np.percentile(a['ms'],95),miss=a['missing'].mean(),
             target=a['target'].tolist(),drawn=a['drawn'].tolist(),debt=a['missing'].tolist(),original=a['original'].mean())
    if mode=='Adaptive':
        hold=np.genfromtxt(d/'hold.csv',names=True,delimiter=',')
        assert len(hold)==432 and hold['selected'].max()<=62500
        assert list(hold['target'][[215,217,-1]])==[62500,50000,62500]
        r['recovery']=int(np.flatnonzero(hold['target'][217:]==62500)[0])
    pixels=(664*730 if mode=='Stock' else 750*824)/(base['width']*base['height'])
    estimates=np.array([anchor*(.15+f*pixels+(.85-f)*a['drawn']/base['mean']) for f in (.25,.65)])
    r.update(low=estimates.mean(1).min(),high=estimates.mean(1).max(),worst=estimates.max())
    jumps=[];err=[]
    for i in range(73):
        curr=im(d/f'pan{i}.png')
        if i:
            delta=np.abs(cv2.remap(last.astype('f'),mx,my,cv2.INTER_LINEAR)-curr[crop]).mean(axis=2)
            jumps.append(float((delta>20).mean()*100));err.append(float(delta.mean()))
        last=curr
    r.update(jumps=jumps,jump=np.mean(jumps),peakJump=max(jumps),mae=np.mean(err))
    views=[]
    poses=np.loadtxt(d/'poses.csv',delimiter=',')
    assert np.array_equal(poses,np.loadtxt(out/(scene+'-Motion')/'poses.csv',delimiter=','))
    for i in [11,431,1007,1583]:
        left,right=[im(d/f'view{i}-{j}.png') for j in (0,1)]
        assert cv2.absdiff(left,right).mean()>.1
        ref=out/f'{scene}-ref{i}.png'
        assert ref.is_file(),ref
        ref=im(ref).astype('f')
        diff=(left-ref)**2
        # Absolute gradient error measures edge agreement rather than rewarding noise.
        def grad(a):
            y=cv2.cvtColor(a.astype('f'),cv2.COLOR_BGR2GRAY)
            return cv2.magnitude(cv2.Sobel(y,-1,1,0),cv2.Sobel(y,-1,0,1))
        views.append([diff.mean(),diff[center].mean(),np.abs(grad(left)-grad(ref))[center].mean()])
    if views:
        full,mid,edge=np.mean(np.array(views,dtype=float),axis=0)
        r.update(views=len(views),psnr=10*np.log10(65025/full),center=10*np.log10(65025/mid),edge=edge)
    print(scene,mode,' '.join(f'{k}={v:.3f}' for k,v in r.items() if not isinstance(v,list) and k not in ['queue','buffers','drawn','debt','jumps','target']),flush=True)
    return r
res={name:{m:metrics(name,m) for m in ['Stock','Motion','Adaptive','Fixed']} for name in ['Haus','Church']}
(out/'metrics.json').write_text(json.dumps(res,indent=2))
(out/'metrics.js').write_text('window.metrics='+json.dumps(res)+';')
