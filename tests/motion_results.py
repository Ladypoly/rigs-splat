from pathlib import Path
import cv2,numpy as np,json,re
from skimage.metrics import structural_similarity
out=Path('outputs'); base=out/'Motion'
def rows(name):
    return np.genfromtxt(base/(name+'.csv'),names=True,delimiter=',',encoding='utf-8-sig')
def im(p):
    a=cv2.imread(str(p))
    assert a.shape==(576,576,3) and a.std()>10
    return a
def sweep(name):
    r=rows(name)
    assert len(r)==49 and 0<r['drawn'].min()<=r['drawn'].max()<=200000
    f=288/np.tan(np.deg2rad(31))
    y,x=(np.mgrid[36:540,108:468].astype('f')-287.5)/f
    angle=np.deg2rad(.375)
    c,s=np.cos(angle),np.sin(angle)
    mx,my=[(287.5+f*t/(c-x*s)).astype('f') for t in (x*c+s,y)]
    err=[];jumps=[];diff=[]
    for i in range(len(r)):
        a=im(base/name/f'{name}{i}.png')
        if i:
            delta=np.abs(cv2.remap(last.astype('f'),mx,my,cv2.INTER_LINEAR)-a[36:540,108:468]).mean(axis=2)
            err.append(float(delta.mean()));jumps.append(float((delta>20).mean()*100))
            if i==1:assert err[-1]<np.abs(last.astype('f')-a).mean()
        if name=='sweepHold':diff.append(int((a!=im(base/'sweepLock'/f'sweepLock{i}.png')).any(axis=-1).sum()))
        last=a
    d={k:int(r[k][-1]-r[k][0]) for k in ('loads','evictions','entered','exited','switches','blends')}
    d.update(mae=np.mean(err),worst=max(err),jump=np.mean(jumps),peak=max(jumps),peakFrame=int(np.argmax(jumps))+1,
             maxVisible=int(r['drawn'].max()),err=err,jumps=jumps,changes=np.diff(r['switches']).tolist(),pixelDiff=sum(diff))
    return d
def score(name):
    y,x=np.mgrid[:576,:576];cen=((x-287.5)**2+(y-287.5)**2)<=(.35*288)**2
    scores=[]
    for i in range(3):
        a=im(out/'Spatial/reference'/f'{i}.png').astype(float)
        b=im(out/f'Adaptive/focus{i}.png' if name=='Adaptive' else base/f'still/still{i}.png').astype(float)
        mse=(a-b)**2
        _,ss=structural_similarity(a,b,channel_axis=-1,data_range=255,full=True)
        scores.append([mse.mean(),ss.mean(),mse[cen].mean(),ss[cen].mean()])
    full,ss,center,css=np.mean(scores,axis=0)
    return dict(full=10*np.log10(65025/full),ss=ss,center=10*np.log10(65025/center),css=css)
def route(name,require_counters=True):
    r=rows(name);ms=r['ms']
    assert len(r)==1800 and r['selected'].max()<=200000 and r['selected'].min()>0 and ms.min()>0
    log=(base/f'{name}.log').read_text('utf-8-sig')
    a,b=[next(x[6:18] for x in log.splitlines() if 'Haus route '+word in x) for word in ('begin','complete')]
    assert 'single=True' in log
    counts=[int(c) for c in re.findall(r'instances=(\d+)',log) if int(c)]
    if require_counters:assert counts and max(counts)<=200000
    def seconds(stamp):
        h,m,s=map(float,stamp.split(':'))
        return h*3600+m*60+s
    data=[x for x in (base/f'{name}-vr.log').read_text('utf-8-sig').splitlines() if seconds(a)+1<=seconds(x[6:18])<seconds(b)]
    fps=[int(re.search('FPS=(\\d+)/',x)[1]) for x in data]
    gpu=[float(re.search(r'App=([\d.]+)ms',x)[1]) for x in data]
    assert len(fps)>15
    if require_counters:assert min(gpu)>0
    return dict(fps=1000/ms.mean(),late=int((ms>1000/48).sum()),p99=np.percentile(ms,99),width=r['width'].mean(),
                visible=int(r['selected'].max()),switches=int(np.ptp(r['switches'])),evictions=int(np.ptp(r['evictions'])),
                runtime=fps,app=np.mean(gpu) if require_counters else None,seconds=len(fps),locked=sum(v>=72 for v in fps),worst=max(ms))
res={m:sweep(m) for m in ['sweepA','sweepCells','sweepHold','sweepLock','sweepB']}
for m in ('Adaptive','Motion'):res[m]=score(m)
for m in ('routeA','routeB'):
    if (base/(m+'.csv')).exists():res[m]=route(m)
for k,v in res.items():print(k,{a:round(float(b),4) for a,b in v.items() if not isinstance(b,list)})
res['other']=[route('initial/routeA',False),route('repeat/routeB',False)]
res['scans']=[]
for name,title in [('lioness','Lioness · Spenser DIckerson · CC BY 4.0'),('church','Church ruin · cows · CC BY-NC-SA 4.0')]:
    path=base/'scans'/f'{name}.json'
    if path.exists():
        data=json.loads(path.read_text())
        res['scans'].append(f'<strong>{title}</strong><br>{data["inputGaussians"]:,} input splats → 200k and 50k tiers · {data["bytes"]/1e6:.1f} MB · <a href="scans/{name}-license.txt">Attribution</a> · <a href="scans/{name}.rigs" download>Local RIGS test</a>')
if (base/'mma.json').exists():
    v=json.loads((base/'mma.json').read_text())
    res['scans'].append(f'<strong>MMA · MINT video · {v["seconds"]:.2f} seconds</strong><br>Gracia SDK on PC returned {len(v["frames"])} valid frames and {len(v["bad"])} empty or invalid samples. Large seeks repeated the same frame. No RIGS transcode.')
(base/'metrics.json').write_text(json.dumps(res,indent=2))
(base/'metrics.js').write_text('window.results='+json.dumps(res)+';')
