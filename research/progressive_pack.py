"""Rebuild the offline report and a local-only RIGS test kit from scored captures."""
import json
from pathlib import Path
import zipfile
from viewer import standalone

out=Path('outputs/Progressive')
names=['Nautilus','Robot','Tree']
scores={name:json.loads((out/name/'scores.json').read_text()) for name in names}
(out/'index.html').write_text(Path('web/progressive.html').read_text('utf8').replace('__RESULTS__',json.dumps(scores)),encoding='utf8')
for name in names+['Perch']:
    standalone(out/(name+'.rigs'),out/(name+'.html'))
standalone(None,out/'Player.html')
files=[Path(p) for p in ['docs/formats/RIGS2.md','research/rigs.py','research/rigs2.py','research/viewer.py','tests/rigs_codec.py',
      'tests/progressive_codec.py','web/index.html','web/display.js','web/rigs-player.js','web/rigs.mjs',
      'web/rigs-bundle.js','web/surface.mjs','outputs/Robot.rigs','outputs/Nautilus.rigs','outputs/TreeCreature/scene.rigs',
      'outputs/Progressive/Perch/Perch-v1.rigs','outputs/Progressive/Perch/stats.json','outputs/Progressive/Tree/browser.png']]
files.extend(out.glob('*.rigs'))
files.extend(out.glob('*.html'))
files.extend((out/'Perch').glob('*.png'))
for name in names:
    files.append(out/name/'scores.json')
    for key in ['Blender',*scores[name]]:
        for i in range(scores[name]['v1']['frames']):
            for view in range(3):
                files.append(out/name/key/f'{view}_{i:04d}.png')
archive=Path('outputs/RIGS-v2.zip')
with zipfile.ZipFile(archive,'w') as z:
    for path in files:
        z.write(path,path.as_posix(),compress_type=zipfile.ZIP_DEFLATED if path.suffix!='.png' else zipfile.ZIP_STORED)
with zipfile.ZipFile(archive) as z:
    assert z.testzip() is None and len(z.namelist())==len(set(z.namelist()))==len(files)
print(len(files),'files verified',archive.stat().st_size,'bytes')
