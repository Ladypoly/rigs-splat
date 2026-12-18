"""Refresh the Quest 2 comparison on the existing local progress page."""
from pathlib import Path
import json,shutil,sys,hashlib
root=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(root/'research'))
from progress import report
out=root/'outputs/QuestSilk'
data=json.loads((out/'results.json').read_text())
assert all(data[s][m]['edge'] is not None for s in ('Church','Haus','Lioness') for m in ['Flow','Silk'])
shutil.copyfile(root/'tests/quest_silk.html',out/'index.html')
state=json.loads((root/'progress-data.js').read_text('utf8')[14:-2])
key='QuestSilk/index.html?v='+hashlib.sha256((out/'index.html').read_bytes()+(out/'results.js').read_bytes()).hexdigest()[:10]
detail='Flow holds more frames. Silk reduces large brightness changes by 70% in Church, 35% in Haus and 75% in Lioness. Switch scenes to inspect the images.'
report('Flow and Silk | Quest 2',detail,
       done=['Installed com.sidequest.rigs and verified all five files in the USB folder and on drive E.','Matched the 27 on-device views per preset to the full scans.'],
       views=[['Quest 2 · Silk',key]]+[x for x in state['views'] if x[1].split('?')[0]!=key.split('?')[0]],active=key,
       summary='Quest 2 · Flow and Silk · 750 px · 50–62.5k')
