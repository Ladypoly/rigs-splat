from pathlib import Path
import sys,json
root=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(root/'research'))
from progress import report
views=json.loads((root/'progress-data.js').read_text('utf8')[14:-2])['views']
key='Adaptive/index.html?pointer'
report(sys.argv[1],sys.argv[2],done=sys.argv[3:],views=[['Quest Adaptive',key]]+[x for x in views if x[1].split('?')[0]!=key.split('?')[0]],active=key,summary='Quest 2 · 3M source · 50k test budget · 200k ceiling · Local and USB')
