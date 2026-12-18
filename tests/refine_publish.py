"""Show the refitted scans on the local progress page. Run refine_report.py first."""
import json,shutil,sys,time
from pathlib import Path
import cv2
root=Path(__file__).resolve().parents[1];sys.path.insert(0,str(root/'research'))
from progress import report
out=root/'outputs/Refine';page=out/'page';page.mkdir(exist_ok=True);shots=out/'unity'
results=json.loads((out/'results.json').read_text());views={}
def put(src,name):
    im=cv2.imread(str(src));assert im is not None,src;cv2.imwrite(str(page/name),im,[cv2.IMWRITE_JPEG_QUALITY,93])
for scan in ('Church','Haus','Lioness'):
    v=views[scan]=[]
    for j in range(3):
        for f in (0,24,48):
            key=f'{j}-{f}';v.append([key,f'Route {j+1}, {f/72:.2f} s'])
            put(root/f'outputs/QuestSilk/ref{scan}-{key}.png',f'{scan}-Full-{key}.jpg')
            for m in ('Before','After'):put(shots/f'{scan}-{m}-{key}.png',f'{scan}-{m}-{key}.jpg')
    for i in range(dict(Church=6,Haus=8,Lioness=0)[scan]):
        key=f'close{i}';v.append([key,f'Close view {i+1}'])
        put(root/f'outputs/DetailPC/ref{i}.png' if scan=='Church' else out/f'close-ref-{i}.png',f'{scan}-Full-{key}.jpg')
        for m in ('Before','After'):put(shots/f'close-{scan}-{m}-{i}.png',f'{scan}-{m}-{key}.jpg')
(page/'data.js').write_text('const DATA='+json.dumps(dict(results=results,views=views)))
shutil.copyfile(root/'tests/refine.html',page/'index.html')
state=json.loads((root/'progress-data.js').read_text('utf8')[14:-2]);key=f'Refine/page/index.html?v={int(time.time())}'
report('Refitted scans | PC','Church, Haus and Lioness keep about twice as much edge contrast with the same splat limit. Quest 2 is not tested yet.',
       done=['Reduced levels of all three scans fitted to the full scans, checked in Unity on PC.'],
       views=[['PC · Refitted scans',key]]+[x for x in state['views'] if x[1].split('?')[0]!=key.split('?')[0]],active=key,
       summary='PC · Refitted scans · 750 px · 50–62.5k')
