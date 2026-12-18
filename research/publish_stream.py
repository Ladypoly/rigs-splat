"""Bundle the tested players and reproducible Unity source without generated caches."""
from pathlib import Path
from zipfile import ZipFile,ZIP_DEFLATED
import shutil,json
from progress import report
out=Path('outputs')
folder=out/'UnityStream'
project=Path('RigsUnity')
player=project/'Builds/StreamWindows'
apk=out/'PerchStream.apk'
shutil.copyfile('RigsQuest/Builds/PerchStream.apk',apk)
for name in ['Kit','Project']:
    dest=out/f'RIGS-Stream-{name}.zip'
    with ZipFile(dest,'w',ZIP_DEFLATED,compresslevel=5) as z:
        z.write('docs/history/UNITY-STREAM.md','UNITY-STREAM.md')
        z.write('tools/serve_rigs.py','serve_rigs.py')
        z.write(out/'V6/Perch-v6.rigs','Perch-v6.rigs')
        if name=='Kit':
            z.write(apk,apk.name)
            for p in player.rglob('*'):
                if p.is_file() and 'DoNotShip' not in str(p) and not p.name.startswith('capture-'):
                    z.write(p,p.relative_to(player))
        else:
            for d in ['ProjectSettings','Assets','Packages']:
                for p in (project/d).rglob('*'):
                    if p.is_file() and p.name not in ['XR 1.meta','XR 2.meta','XR 3.meta']:
                        z.write(p)
            # The project refers to both packages beside it.
            for d in ['packages/RigsPlayer','packages/RigsConverter']:
                for p in Path(d).rglob('*'):
                    if p.is_file():z.write(p)
    with ZipFile(dest) as z:
        assert z.testzip() is None
        assert ('PerchStream.exe' if name=='Kit' else 'packages/RigsPlayer/Runtime/RigsStream.cs') in z.namelist()
        print(dest,dest.stat().st_size)
for p in ['memory.csv','score.json','cuts.csv','vk.csv','quest.json']:
    assert (folder/p).exists()
scores=json.loads((folder/'score.json').read_text())
assert sum(item['identical'] for key in ['mobile','quality'] for item in scores[key].values())==216
dash=folder/'index.html'
html=dash.read_text(encoding="utf-8-sig")
html=html.replace('Checking the headset render pass.', '''<b>71.9 fps · 50k budget · both eyes confirmed</b>
<p>Median app memory dropped from 476.4 to 426.8 MiB, saving 49.6 MiB (10.4%). The same development APK ran full-load and streamed playback before the controller update. Three PSS samples per mode. Frame rate covers a 20-second worn interval at 72 Hz. USB loopback only.</p>
<h2>Touch controls</h2><p>Move with the left stick. Push the right stick sideways to turn 30° or vertically to change height. Press A to reset. All four controls were confirmed on Quest 2.</p>
<nav><a href="quest.json">Quest measurements</a><a href="../RIGS-Stream-Kit.zip" download>Windows + Quest kit</a><a href="../PerchStream.apk" download>Quest APK</a><a href="../RIGS-Stream-Project.zip" download>Unity source</a></nav>''')
dash.write_text(html,encoding='utf8')
page=Path('Progress.html')
html=page.read_text('utf8')
if 'RIGS-Stream-Kit.zip' not in html:
    page.write_text(html.replace('<nav><a href="outputs/UnityV6/native.html"', '''<nav><a href="outputs/UnityStream/index.html" target="_blank">Streaming results</a><a href="outputs/RIGS-Stream-Kit.zip" download>Streaming kit</a><a href="outputs/PerchStream.apk" download>Quest APK</a><a href="outputs/RIGS-Stream-Project.zip" download>Streaming project</a><a href="docs/history/UNITY-STREAM.md" target="_blank">Controls &amp; setup</a></nav>
<nav><a href="outputs/UnityV6/native.html"'''),'utf8')
page=Path('README.md')
html=page.read_text('utf8')
if 'docs/history/UNITY-STREAM.md' not in html:
    page.write_text(html.replace('# RIGS v4 Adaptive','# RIGS v4 Adaptive\n\n**[RIGS v6 streaming on Quest 2 and PC](UNITY-STREAM.md)** · [Memory and quality](outputs/UnityStream/index.html) · [Player kit](outputs/RIGS-Stream-Kit.zip) · [Unity source](outputs/RIGS-Stream-Project.zip)').replace('Tests so far cover PC playback and simulated stereo.','The native streaming player has also been tested in single-pass stereo on Quest 2.'),'utf8')
views=json.loads(Path('progress-data.js').read_text('utf8')[14:-2])['views']
key='UnityStream/index.html?touch=1'
report('Quest 2 + PC | Streaming and controls verified',
       'Quest 2 averaged 71.9 fps over 20 seconds and used 49.6 MiB less app memory. Left stick moves, right turns or adjusts height, A resets. The kit includes both players and the local server.',
       done=['216 settled captures matched the previous Unity renderer','Streaming kit and project ZIPs validated'],
       views=[['Streaming + Touch',key]]+[x for x in views if not x[1].startswith('UnityStream/')],
       active=key,summary='Quest 2 · 50k visible · single-pass Vulkan · PC up to 200k · USB test')
