"""Write the player package file to outputs/Player.

python packages/RigsPlayer/Build~/pack.py"""
import json,tarfile
from pathlib import Path
package=Path(__file__).resolve().parents[1];repo=package.parents[1]
# Code, shaders and text only. Scans, builds and fonts must never get in.
ALLOWED={'.cs','.asmdef','.asset','.shader','.compute','.md','.json','.meta'}
files=sorted(p for p in package.rglob('*') if p.is_file() and 'Build~' not in p.parts)
for p in files:
    assert p.suffix in ALLOWED and p.stat().st_size<200_000,f'Unexpected file {p}'
    if p.suffix!='.meta':assert p.with_name(p.name+'.meta').exists(),f'{p} has no .meta file. Open RigsUnity once.'
version=json.loads((package/'package.json').read_text(encoding='utf8'))['version']
assert f'## {version}' in (package/'CHANGELOG.md').read_text(encoding='utf8'),'Add this version to CHANGELOG.md'
out=repo/f'outputs/Player/com.sidequest.creator-sdk.rigs-player-{version}.tgz';out.parent.mkdir(parents=True,exist_ok=True)
def own(i):i.uid=i.gid=0;i.uname=i.gname='';return i
with tarfile.open(out,'w:gz') as t:
    for p in files:t.add(p,'package/'+p.relative_to(package).as_posix(),filter=own)
print(out,len(files),'files',round(out.stat().st_size/1e3),'kB')
