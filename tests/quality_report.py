"""Score Checks.QualityAll at several splat limits against the full scans.
Usage: quality_report.py 62500=q62500 100000=r100000 ... (limit=tag of the images), then w62500 ... images at 1500 px for Church."""
import csv,json,sys
from pathlib import Path
import cv2,numpy as np
root=Path(__file__).resolve().parents[1];sys.path.insert(0,str(root/'tests'))
from steady_quality import gradient
out=root/'outputs/Refine';shots=out/'unity';quality=root/'outputs/Quality'
def score(ref,im):
    g,h=gradient(cv2.imread(str(ref))),gradient(cv2.imread(str(im)));m=g>12
    return float(100*np.minimum(g[m],h[m]).sum()/g[m].sum())
def table(path):return list(csv.DictReader(path.open()))
def median(rows,scan,key):return round(float(np.median([float(x[key]) for x in rows if x['scene']==scan])),2)
result={}
for arg in sys.argv[1:]:
    limit,mark=arg.split('=')
    small,large=(table(quality/f'speed-{w}-{limit}.csv') for w in (750,1500))
    for scan in ('Church','Haus','Lioness'):
        tag=f'{scan}-{mark}';rows=table(shots/f'{tag}.csv')
        r=dict(still=round(np.mean([score(root/f'outputs/QuestSilk/ref{scan}-{j}-{f}.png',shots/f'{tag}-{j}-{f}.png') for j in range(3) for f in (0,24,48)]),1))
        if scan!='Lioness':r['close']=round(np.mean([score(root/f'outputs/DetailPC/ref{i}.png' if scan=='Church' else out/f'close-ref-{i}.png',shots/f'close-{tag}-{i}.png') for i in range(6 if scan=='Church' else 8)]),1)
        if scan=='Church':r['wide']=round(np.mean([score(quality/f'ref1500-{j}.png',shots/f'Church-w{limit}-{j}-0.png') for j in range(3)]),1)
        r.update(selected=round(np.mean([float(x['selected']) for x in rows])),layers=round(float(np.mean([float(x['layers']) for x in rows])),1),
            ms=median(small,scan,'moving'),ms1500=median(large,scan,'moving'),plan=median(small,scan,'plan'))
        result[f'{scan} {limit}']=r;print(scan,limit,r)
(quality/'results.json').write_text(json.dumps(result,indent=1))
