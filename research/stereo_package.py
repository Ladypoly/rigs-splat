"""Package the playable comparison, video fixture, and recorded-v5 training code."""
from pathlib import Path
import tempfile,subprocess,sys,zipfile,json

root=Path('outputs/Stereo')
camera=Path('outputs/CameraPilot')
study=json.loads((root/'study.json').read_text('utf8'))
files={Path(k) for k in [
 'docs/history/STEREO.md','docs/history/GS-CLUSTER-LOD.md','docs/history/RECORDED-CAPTURE.md','docs/formats/RIGS5.md','research/viewer.py','research/progress.py',
 'research/video_stereo.py','research/video_fit.py','research/video_encode.py','research/video_tracks.py','research/recorded_capture.py',
 'research/v5_allocate.py','research/v5_train.py','research/v5_codec.py','research/detail_train.py','research/detail_model.py','research/surface_model.py',
 'research/surface_budget.py','research/surface_codec.py','research/temporal.py','research/rigs.py','research/rigs2.py','web/index.html',
 'web/rigs-bundle.js','web/rigs-player.js','web/rigs.mjs','web/display.js','web/temporal.mjs','web/surface.mjs',
 'tests/cluster_probe.mjs','tests/stereo_decode.mjs','tests/stereo_motion.py','tests/stereo_render.cjs',
 'tests/stereo_dashboard.cjs','tests/stereo_refs.py','research/stereo_publish.py','research/stereo_score.py','web/stereo_compare.html',
 'web/detail_compare.html','package.json','package-lock.json']}
files.update(camera.glob('*.mp4'))
files.update(camera/n for n in ('take.json','extended.json','branch.json','pilot.capture.json'))
files.update(root/n for n in ['index.html','study.json','motion.json','checked.json','geometry-check.json','Player.html'])
for key,stem in study['paths'].items():
    path=Path('outputs/CameraPilot/pilot') if key=='pilot' else root/stem
    files.update(path.with_suffix(suffix) for suffix in ['.html','.rigs'])
    if key!='pilot':files.update([path.parent/'tracking.json',path.with_suffix('.json')])
for key in [*study['paths'],'reference']:
    files.update(root/key/f"{v['frame']}_{v['cam']}.png" for v in study['views'])
dest=root.parent/'Recorded-v5-kit.zip'
with zipfile.ZipFile(dest,'w') as archive:
    archive.writestr('START.txt','Open outputs/Stereo/index.html to compare. Orbit the selected clip in outputs/Stereo/branch/tracked-36.html.\nSee STEREO.md to train from the included simulated video or a new calibrated take.\nThe full Blender evaluation and cluster probe require the original workspace assets.')
    for f in sorted(files):
        archive.write(f,f.as_posix(),compress_type=zipfile.ZIP_STORED if f.suffix in ('.png','.mp4','.rigs') else zipfile.ZIP_DEFLATED)
with zipfile.ZipFile(dest) as z:
    assert z.testzip() is None and len(z.namelist())==len(files)+1
    print(len(z.namelist()),'files verified',dest.stat().st_size,'bytes')
    with tempfile.TemporaryDirectory() as test:
        z.extractall(test)
        for script in ('research/video_stereo.py','research/video_fit.py','research/video_encode.py'):
            subprocess.run([sys.executable,script,'--help'],cwd=test,check=True,stdout=subprocess.DEVNULL)
        subprocess.run([sys.executable,'-c','import video_tracks'],cwd=test,check=True)
        print('Extracted video tools import OK')
