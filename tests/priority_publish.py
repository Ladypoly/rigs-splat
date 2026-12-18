"""Show the Balanced, Range and FOV comparison on the local progress page."""
from pathlib import Path
import hashlib,json,shutil,sys
root=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(root/'research'))
from progress import report
out=root/'outputs/Priority'
data=json.loads((out/'results.json').read_text())
assert all('route' in data[s][m] for s in ('Church','Haus','Lioness') for m in ('Balanced','Range','Fov'))
shutil.copyfile(root/'tests/priority.html',out/'index.html')
state=json.loads((root/'progress-data.js').read_text('utf8')[14:-2])
key='Priority/index.html?v='+hashlib.sha256((out/'index.html').read_bytes()+(out/'results.js').read_bytes()).hexdigest()[:10]
report('Range and FOV | PC','The menu can now favour distant detail or the edges of the view with the same splat budget. Range helps most on Haus. Quest 2 is not tested yet.',
       done=['Detail priority added to the Quest menu and the simulator, checked on PC.','27 views per detail setting matched to the full scans.'],
       views=[['PC · Range and FOV',key]]+[x for x in state['views'] if x[1].split('?')[0]!=key.split('?')[0]],active=key,
       summary='PC · Balanced, Range and FOV · 750 px · 50–62.5k')
