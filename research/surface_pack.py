"""Package the final capped study. Dense training intermediates stay in the workspace."""
import json,zipfile
from pathlib import Path
from viewer import standalone
from rigs import HEADER

root=Path('outputs/SurfaceStudy')
clip=root/'Perch-200k.rigs'
with clip.open('rb') as f:
    magic,length,crc=HEADER.unpack(f.read(12))
    meta=json.loads(f.read(length))
assert magic==b'RGS3' and meta['count']==sum(meta['layers'])==200000
assert 12+length+sum(meta['sizes'])==clip.stat().st_size
standalone(clip,root/'Perch-200k.html')
standalone(None,root/'Player.html')
metrics=(root/'metrics.json').read_text('utf8')
(root/'index.html').write_text(Path('web/surface_compare.html').read_text('utf8').replace('__METRICS__',metrics),encoding='utf8')
files=[Path(p) for p in ['docs/formats/RIGS3.md','research/viewer.py','web/index.html','web/rigs-bundle.js','web/rigs-player.js','web/display.js','web/rigs.mjs','web/surface.mjs']]
files.extend(root/p for p in ['Perch-200k.html','Perch-200k.rigs','index.html','Player.html','metrics.json','distances.json','info.json'])
for v in json.loads(metrics)['views']:
    files.extend(root/d/f"{v['frame']}_{v['view']}.png" for d in ['reference','fixed','v2','v3'])
archive=Path('outputs/RIGS-v3-200k.zip')
with zipfile.ZipFile(archive,'w') as z:
    for path in files:
        z.write(path,path.as_posix(),compress_type=zipfile.ZIP_STORED if path.suffix in ('.rigs','.png') else zipfile.ZIP_DEFLATED)
with zipfile.ZipFile(archive) as z:
    assert z.testzip() is None and len(z.namelist())==len(set(z.namelist()))==len(files)
print(len(files),'files verified',archive.stat().st_size,'bytes')
