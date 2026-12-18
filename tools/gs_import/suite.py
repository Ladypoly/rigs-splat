"""Prepare the 20 cases for Unity. Run from the workspace or extracted source kit."""
import argparse
import json
from pathlib import Path
from convert import bake
from fixtures import main as generate,out
from real_suite import cases

parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument('folder',type=Path,help='Folder with the ten real source files named in real_suite.py')
parser.add_argument('haus',type=Path,help='Haus Gaussian PLY')
args=parser.parse_args()
out.mkdir(parents=True,exist_ok=True)
generate()
paths={tag:args.folder/name for tag,name in cases.items()}
paths['haus']=args.haus
for tag,path in paths.items():
    dest=out/(tag+'.rigs')
    meta=out/(tag+'.json')
    if dest.exists() and meta.exists():
        print('Reusing',dest)
        continue
    meta.write_text(json.dumps(bake(path,dest),indent=2))
controls=[tag for tag in json.loads((out/'fixtures.json').read_text()) if tag.startswith('ring-')]
(out/'cases.txt').write_text('\n'.join([*paths,*controls])+'\n')
