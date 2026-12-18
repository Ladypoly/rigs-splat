"""Score the images and logs of Checks.RefineAll against full-scan references. Usage: refine_report.py Haus-Before Haus-After ..."""
import csv,json,sys
from pathlib import Path
import cv2,numpy as np
root=Path(__file__).resolve().parents[1];sys.path.insert(0,str(root/'tests'))
from steady_quality import gradient
out=root/'outputs/Refine';shots=out/'unity'
def score(ref,im):
    a,b=cv2.imread(str(ref)),cv2.imread(str(im));g,h=gradient(a),gradient(b);m=g>12
    return cv2.PSNR(a,b),100*np.minimum(g[m],h[m]).sum()/g[m].sum()
def mean(pairs):return [round(float(v),2) for v in np.mean([score(*p) for p in pairs],0)]
rows=list(csv.DictReader((shots/'routes.csv').open()));result={}
for tag in sys.argv[1:]:
    scan=tag.split('-')[0];ids=[(j,f) for j in range(3) for f in (0,24,48)];ref=lambda j,f:root/f'outputs/QuestSilk/ref{scan}-{j}-{f}.png'
    r=dict(still=mean([(ref(j,f),shots/f'{tag}-{j}-{f}.png') for j,f in ids]),moving=mean([(ref(j,f),shots/f'move-{tag}-{j}-{f}.png') for j,f in ids]))
    close=[(root/f'outputs/DetailPC/ref{i}.png' if scan=='Church' else out/f'close-ref-{i}.png',shots/f'close-{tag}-{i}.png') for i in range(6 if scan=='Church' else 8)]
    if scan!='Lioness':r['close']=mean(close)
    c=list(csv.DictReader((shots/f'{tag}.csv').open()));r['drawn']=round(np.mean([float(x['drawn']) for x in c]));r['layers']=round(np.mean([float(x['layers']) for x in c]),1)
    q=[x for x in rows if x['mode']==tag];m=[x for x in q if int(x['frame'])>=0];p=[x for x in q if int(x['over5'])>=0];v=lambda n,x=m:np.array([float(y[n]) for y in x])
    r.update(over5=round(v('over5',p).mean(),1),over20=round(v('over20',p).mean(),1),worst20=int(v('over20',p).max()),peak=int(v('selected',q).max()),cut=int(v('interrupted')[-1]-v('interrupted')[0]),
        switches=int(v('switches')[-1]-v('switches')[0]),mb=round(v('bytes')[-1]/1e6,1),cpu=round(v('cpu').mean(),3),cpu95=round(float(np.percentile(v('cpu'),95)),3))
    assert r['peak']<=62500,tag
    result[tag]=r;print(tag,r)
(out/'results.json').write_text(json.dumps(result,indent=1))
