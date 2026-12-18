from pathlib import Path
import sys,json
root=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(root/'research'))
from progress import report
views=json.loads((root/'progress-data.js').read_text('utf8')[14:-2])['views']
key='Spatial/index.html?walk'
report(sys.argv[1],sys.argv[2],done=sys.argv[3:],views=[['Haus streaming',key]]+[x for x in views if x[1].split('?')[0]!='Spatial/index.html'],active=key,summary='3M source · 200k visible cap · 5.57 MB startup · 52.98 MB on the 200k route')
