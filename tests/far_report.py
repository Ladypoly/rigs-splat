"""Summarize Checks.FarFlicker: image changes and level changes by distance band. Usage: far_report.py far-base [far-other ...]"""
import csv,sys
from collections import defaultdict
from pathlib import Path
import numpy as np
d=Path(__file__).resolve().parents[1]/'outputs/Refine/unity'
bands=[a+b for a in ('','edge ') for b in ('<12','12-30','30-80','>80')]
for name in sys.argv[1:]:
    sums=defaultdict(lambda:np.zeros(5));rest=defaultdict(lambda:np.zeros(3));peak=defaultdict(list)
    for r in csv.DictReader((d/f'{name}.csv').open()):
        k=r['case'],r['path'],int(r['band']);v=np.array([float(r[x]) for x in ('pixels','over3','over8','over20')])
        sums[k]+=[*v,1]
        if r.get('rests')=='1':rest[k]+=[v[0],float(r['slow8']),float(r['slow20'])]
        if v[0]>500:peak[k].append(1e4*v[2]/v[0])
    n=defaultdict(int);back=defaultdict(int);last={}
    for r in csv.DictReader((d/f'{name}-switches.csv').open()):
        if '-1' in (r['from'],r['to']):continue
        dist=float(r['distance']);b=int(np.digitize(dist,[12,30,80]));k=r['case'],r['path'],b;f=int(r['frame']);n[k]+=1
        c=r['case'],r['path'],r['cell'];o=last.get(c)
        if o and o[1]==r['to'] and o[2]==r['from'] and f-o[0]<360:back[k]+=1
        last[c]=f,r['from'],r['to']
    print(f"\n{name}: changed pixels per 10,000 and frame at >3/>8/>20 levels, p99 of >8, half-second change at rest >8/>20, level changes (undone within 5 s)")
    for k,v in sums.items():
        q=1e4*v[1:4]/max(1,v[0]);p=np.percentile(peak[k],99) if peak[k] else 0
        print(f'{k[0]:14}{k[1]:8}{bands[k[2]]:11} pixels {v[0]/v[4]:8.0f}  {q[0]:7.1f}{q[1]:7.1f}{q[2]:7.2f}  p99 {p:7.1f}  rest {1e4*rest[k][1]/max(1,rest[k][0]):6.1f}{1e4*rest[k][2]/max(1,rest[k][0]):6.1f}  changes {n[k]:6}({back[k]})')
