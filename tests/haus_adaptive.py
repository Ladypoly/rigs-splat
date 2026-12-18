"""Compare captures from the Quest. Timings use actual stereo passes only."""
from pathlib import Path
import numpy as np, json, csv, re, sys, statistics
from PIL import Image
from skimage.metrics import structural_similarity
root=Path(__file__).resolve().parents[1]/'outputs'
a=root/'Adaptive'
def rgb(f):
    m=np.asarray(Image.open(f).convert('RGB')).astype('f8')
    assert m.shape==(576,576,3) and m.std()>10
    return m

def scores(mode):
    rows=[{k:int(v) for k,v in x.items()} for x in csv.DictReader((a/f'{mode}.csv').open())]
    assert len(rows)==4 and all(0<r['selected']<=r['budget']==50000 and r['bytes']==0 for r in rows)
    # Radius of 0.35 in normalized image coordinates is about 12 degrees on the 62 degree camera.
    y,x=np.mgrid[0:576,0:576]
    center=((x-287.5)**2+(y-287.5)**2)<=(.35*288)**2
    for i,r in enumerate(rows):
        ref=rgb(root/'Spatial/reference'/f'{i%3}.png')
        im=rgb(a/f'{mode}{i}.png')
        mse=((im-ref)**2).mean(axis=-1)
        _,sim=structural_similarity(ref,im,channel_axis=-1,data_range=255,full=True)
        for label,region in [('center',center),('outer',~center),('full',np.ones_like(center))]:
            r[label]=float(mse[region].mean())
            r[label+'SSIM']=float(sim[region].mean())
            r[label+'PSNR']=float(10*np.log10(65025/r[label]))
    report=dict(rows=rows,process=max(r['process'] for r in rows),gpu=rows[0]['gpu'])
    for k in ['center','outer','full']:
        report[k]=float(10*np.log10(65025/np.mean([r[k] for r in rows[:3]])))
        report[k+'SSIM']=float(np.mean([r[k+'SSIM'] for r in rows[:3]]))
    return report
def pace(name):
    samples={}
    p=a/(name+'.log')
    if not p.exists():return {}
    for line in p.read_text('utf-8-sig').splitlines():
        if 'RIGS pace ' not in line:continue
        row=line.split('RIGS pace ')[1].split()
        d={k:float(v.replace(',','.')) for k,v in (f.split('=') for f in row[1:]) if v not in ('True','False')}
        if 6<d['t']<=36:
            samples.setdefault(row[0],[]).append(d)
    out={}
    for mode,s in samples.items():
        avg=lambda key:statistics.mean(x[key] for x in s)
        assert all(0<x['count']<=x['budget']<=200000 for x in s)
        out[mode]=dict(samples=s,fps=len(s)/sum(1/x['fps'] for x in s),width=avg('width'),
            minfps=min(x['fps'] for x in s),slow=sum(x['slow'] for x in s),frames=36*len(s),
            target=sum(x['fps']>=71.5 for x in s),maxCount=max(x['count'] for x in s))
    return out
if __name__=='__main__':
    data={m:scores(m) for m in ['fast','focus']}
    data['live']=pace(sys.argv[1] if len(sys.argv)>1 else 'pace')
    checks=[]
    for line in (a/'menu.log').read_text('utf-8-sig').splitlines():
        if 'Haus CHECK test=' not in line:continue
        x=dict(f.split('=') for f in line.split('Haus CHECK ')[1].split())
        assert 0<int(x['count'])<=50000 and (x['usb']=='True')==(int(x['bytes'])>0)
        assert (int(x['sim'])>0)==(int(x['delay'])>0)
        checks.append(x)
    assert len(checks)==11
    data['links']=[int(x['ms']) for x in checks if x['test']=='0']
    assert len(data['links'])==5 and data['links'][1:]==sorted(data['links'][1:])
    data['matched']=sum((a/f'fast{i}.png').read_bytes()==(root/'Spatial/quest'/f'fast{i}.png').read_bytes() for i in range(4))
    assert data['matched']==4
    for k,v in {**data,**data['live']}.items():
        if isinstance(v,dict) and k!='live':print(k,{field:round(value,3) for field,value in v.items() if not isinstance(value,list)})
    (a/'metrics.json').write_text(json.dumps(data,indent=2))
    (a/'metrics.js').write_text('window.data='+json.dumps(data)+';')
