from pathlib import Path
from zipfile import ZipFile, ZIP_STORED, ZIP_DEFLATED
import hashlib
out=Path('outputs')
def add(z,p):
    p=Path(p)
    if p.is_file():
        z.write(p,p.as_posix(),compress_type=ZIP_STORED if p.suffix in ('.rigs','.apk','.bytes','.png') else ZIP_DEFLATED)
def common(z):
    add(z,'docs/quest/QUEST-ADAPTIVE.md')
    add(z,'tools/spatial_server.py')
    for p in (out/'Adaptive').iterdir():
        if p.suffix in ('.html','.js','.json','.csv','.png') or p.name in ['menu.log','pace.log','pace-vr.log','pointer.log']: add(z,p)
    for p in (out/'Spatial/reference').glob('*.png'):add(z,p)
def build(name,source):
    target=out/name
    with ZipFile(target,'w',compresslevel=2) as z:
        common(z)
        if source:
            for d in ['Assets','Packages','ProjectSettings']:
                for p in (Path('RigsQuest')/d).rglob('*'):
                    if any(part.startswith(('XR 1','XR 2','XR 3')) for part in p.parts): continue
                    if p.suffix in ['.keystore','.jks']:continue
                    add(z,p)
            for p in Path('tools/gs_import').iterdir():
                if p.suffix in ['.json','.py','.md']:add(z,p)
            for p in ['tests/haus_adaptive.py','tests/spatial_archive.py']:add(z,p)
        else:
            for p in ['Quest-Haus.ps1','outputs/Spatial/Haus-Spatial.rigs','outputs/Formats/haus.rigs','outputs/V6/Perch-v6.rigs','outputs/Adaptive/Haus-Adaptive.apk']:add(z,p)
    with ZipFile(target) as z:
        assert z.testzip() is None
        assert 'outputs/Adaptive/metrics.js' in z.namelist()
        if not source:
            assert z.getinfo('outputs/Spatial/Haus-Spatial.rigs').file_size==454862645
            assert hashlib.sha256(z.read('outputs/Adaptive/Haus-Adaptive.apk')).digest()==hashlib.sha256(Path('RigsQuest/Builds/Haus.apk').read_bytes()).digest()
        print(name,len(z.namelist()),target.stat().st_size,flush=True)
build('RIGS-Quest-Adaptive.zip',False)
build('RIGS-Adaptive-Source.zip',True)
