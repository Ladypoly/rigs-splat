"""Validate Quest 2 timings, renderer-only changes and full-scan edge retention."""
import json,re,sys
from pathlib import Path
import cv2,numpy as np
from steady_quality import gradient
root=Path(__file__).resolve().parents[1]
out=root/'outputs/QuestSilk'
def sec(l):
    h,m,s=map(float,l.split()[1].split(':'))
    return h*3600+m*60+s
def timing(tag):
    name='ab'+tag.rstrip('2')
    lines=(out/(tag+'.log')).read_text(errors='replace').splitlines()
    start,end=[next(l for l in lines if f'Haus route {event} {name}' in l) for event in ('begin','complete')]
    pid=start.split()[2]
    joined='\n'.join(lines)
    assert 'single=True multi=True' in joined and 'api=Vulkan' in joined and 'local=True' in joined
    assert 'VK_ERROR' not in joined and 'Quest comparison complete '+name in joined
    instances=[int(x) for x in re.findall('RIGS instances=(\\d+)',joined)]
    assert instances and min(instances)>0 and max(instances)<=62500
    vr=[l for l in lines if 'FPS=' in l and 'VrApi' in l and l.split()[2]==pid and sec(start)+1<=sec(l)<sec(end)]
    assert len(vr)>15 and all('/72,' in l for l in vr)
    gpu=np.array([float(re.search(r'App=([\d.]+)ms',l)[1]) for l in vr])
    assert min(gpu)>0,(tag,min(gpu))
    stale=sum(int(re.search(r'Stale=(\d+)',l)[1]) for l in vr)
    rows=np.genfromtxt(out/(tag+'.csv'),names=True,delimiter=',')
    assert np.array_equal(rows['frame'],np.arange(1800)) and np.ptp(rows['width'])==0
    assert min(rows['target'])>=50000 and max(rows['target'])<=62500 and 0<min(rows['selected'])<=max(rows['selected'])<=62500
    if tag.startswith(('Flow','Silk')):assert rows['width'][0]==750
    ms=rows['ms']
    assert min(ms)>0 and abs(ms.sum()/1000-(sec(end)-sec(start)))<.5
    return dict(width=int(rows['width'][0]),fps=1000/ms.mean(),p95=np.percentile(ms,95),late=int((ms>1000/48).sum()),gpu=gpu.mean(),gpu95=np.percentile(gpu,95),stale=stale,seconds=len(vr),peak=int(max(rows['selected'])),mean=rows['selected'].mean(),trend=(1000/ms.reshape(-1,72).mean(1)).tolist())
def compare(scene):
    results={}
    q=[]
    for mode in ('Flow','Silk'):
        tag=mode+scene
        stats=timing(tag)
        a=np.genfromtxt(out/(tag+'-quality.csv'),names=True,delimiter=',')
        assert len(a)==144 and np.all(a['frame']==np.tile(np.arange(48),3))
        assert np.all((a['drawn']>0)&(a['drawn']<=62500)) and max(a['selected'])<=62500
        q.append(a)
        stats.update(flashes=a['over5'].mean(),large=a['over20'].mean(),peakChange=int(a['peak'].max()),mae=a['mae'].mean(),changes=a['over5'].tolist())
        edges=[]
        for j in range(3):
            for f in (0,24,48):
                path=out/f'ref{scene}-{j}-{f}.png'
                if not path.exists():continue
                ref=cv2.imread(str(path))
                shot=cv2.imread(str(out/f'{tag}-{j}-{f}.png'))
                assert shot.shape==ref.shape==(824,750,3) and shot.std()>5
                corr=np.corrcoef(shot.ravel()[::6],ref.ravel()[::6])[0,1]
                if corr<.55:print('Check view',path,tag,corr)
                g,h=gradient(ref),gradient(shot)
                mask=g>12
                edges.append(float(100*np.minimum(g[mask],h[mask]).sum()/g[mask].sum()))
        stats['edges']=edges
        stats['edge']=float(np.mean(edges)) if len(edges)==9 else None
        print(tag,{k:round(v,5) for k,v in stats.items() if isinstance(v,(float,int))})
        results[mode]=stats
    for key in ('selected','target','switches','missing','drawn'):
        assert np.array_equal(q[0][key],q[1][key]),(scene,key)
    return results
if __name__=='__main__':
    data={s:compare(s) for s in ('Church','Haus','Lioness')}
    data['extras']={name:timing(name) for name in ['HighChurch','UltraChurch'] if (out/(name+'.csv')).is_file()}
    print('Extra',[(k,v['fps'],v['width']) for k,v in data['extras'].items()])
    (out/'results.json').write_text(json.dumps(data,indent=2,allow_nan=False))
    (out/'results.js').write_text('window.results='+json.dumps(data,allow_nan=False)+';')
