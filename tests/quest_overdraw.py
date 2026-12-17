"""Overdraw counts use an isolated additive pass, after stereo timing is complete."""
import json,re,sys
from pathlib import Path
import numpy as np
from quest_surface import run,poses,load,structural_similarity
out=Path('outputs/Overdraw')
def sec(line):
    h,m,s=map(float,line[6:18].split(':'))
    return 3600*h+60*m+s
def measure(folder,s,mode):
    name=mode+s
    r=run(folder,s,mode)
    log=(folder/(name+'.log')).read_text('utf-8-sig').splitlines()
    start,end=[next(sec(line) for line in log if f'Haus route {t} {name}' in line) for t in ('begin','complete')]
    vr=(folder/(name+'-vr.log')).read_text('utf-8-sig').splitlines()
    samples=[l for l in vr if 'FPS=' in l and start+1<=sec(l)<end]
    assert len(samples)>=15,len(samples)
    rates=[int(re.search(r'FPS=(\d+)/72',l)[1]) for l in samples]
    gpu=[float(re.search(r'App=([\d.]+)ms',l)[1]) for l in samples]
    assert min(gpu)>0,gpu
    raw=np.genfromtxt(folder/(name+'.csv'),names=True,delimiter=',')
    layers=[];clipped=[];peaks=[]
    for frame in poses:
        m=next(re.search(r'fragments=(\d+) peak=(\d+) clipped=(\d+)',l) for l in log if f'RIGS layers {name} {frame} ' in l)
        layers.append(int(m[1])/(750*824));peaks.append(int(m[2]));clipped.append(int(m[3]))
    assert min(layers)>.1 and min(peaks)>1,(layers,peaks)
    r.update(layers=layers,overdraw=np.mean(layers),peakLayers=max(peaks),clipped=sum(clipped),vr=rates,
             gpu=np.mean(gpu),gpu95=np.percentile(gpu,95),p95=np.percentile(raw['ms'],95),locked=sum(v>=72 for v in rates),
             seconds=len(rates),worstSecond=min(rates),stale=sum(int(re.search(r'Stale=(\d+)',l)[1]) for l in samples))
    print(name, 'layers',np.round(layers,2),'clipped',sum(clipped),'gpu',round(r['gpu'],3),'locked',r['locked'],len(rates),'stale',r['stale'])
    return r
if __name__=='__main__':
    data={s:{m:measure(out,s,m) for m in ['fine','lean']} for s in ['Haus','Church']}
    for scene,ab in data.items():
        scores=[]
        for i in poses:
            a,b=[load(out/f'{mode}{scene}{i}.png') for mode in ('fine','lean')]
            scores.append(structural_similarity(a,b,channel_axis=2,data_range=255))
        ab['lean']['pairSSIM']=np.mean(scores)
    (out/'results.json').write_text(json.dumps(data,indent=2))
    (out/'results.js').write_text('window.data='+json.dumps(data)+';')
