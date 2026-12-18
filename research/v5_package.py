"""Portable playback, benchmark and recorded-camera sample with its input videos."""
from pathlib import Path
import json
import zipfile

root=Path('outputs/V5')
cam=Path('outputs/CameraPilot')
detail=Path('outputs/Detail')
study=json.loads((root/'study.json').read_text('utf8'))
files=[Path(p) for p in [
    'docs/formats/RIGS5.md','docs/history/RECORDED-CAPTURE.md','docs/formats/RIGS4.md','docs/history/DETAIL.md','research/viewer.py','research/recorded_capture.py',
    'research/v5_codec.py','research/temporal.py','research/rigs.py','research/rigs2.py','research/surface_codec.py','research/surface_model.py','research/progress.py',
    'web/rigs-bundle.js','web/index.html','tests/v5.mjs','web/rigs.mjs','web/temporal.mjs','web/surface.mjs',
    'tests/recorded_checks.py','tests/camera_playback.cjs']]
files += [root/name for name in ['Player.html','index.html','study.json','checks.json']]
files += [detail/name for name in ['protected-32.html','protected-32.rigs']]
files += [cam/name for name in ['take.json','pilot.rigs','pilot.html','pilot.capture.json']]
for c in json.loads((cam/'take.json').read_text('utf8'))['cameras']:
    files.extend([cam/c['mask'],cam/c['video']])
for key in study['labels']:
    if key!='v4':
        files.extend([root/(key+ext) for ext in ('.html','.rigs')])
for view in study['views']:
    files.extend([root/k/f"{view['frame']}_{view['view']}.png" for k in [*study['labels'],'reference']])
dest=root.parent/'RIGS-v5-200k.zip'
with zipfile.ZipFile(dest,'w') as archive:
    archive.writestr('START.txt','Open outputs/V5/index.html for the comparison or outputs/V5/fit-36.html to orbit.\nOpen outputs/CameraPilot/pilot.html for the separate synthetic video reconstruction.\nSee RECORDED-CAPTURE.md for your own recordings.\nThe kit includes playback and video reconstruction. Training requires the full workspace.\n')
    for p in files:
        archive.write(p,p.as_posix(),compress_type=zipfile.ZIP_STORED if p.suffix in ('.png','.mp4','.rigs') else zipfile.ZIP_DEFLATED)
with zipfile.ZipFile(dest) as z:
    assert z.testzip() is None and len(z.namelist())==len(set(z.namelist()))==len(files)+1
    print(len(z.namelist()),'files verified',dest.stat().st_size,'bytes')
