from pathlib import Path
from zipfile import ZipFile, ZIP_STORED, ZIP_DEFLATED
import shutil
out=Path('outputs')
def add(z,p):
    p=Path(p)
    if p.is_file():
        z.write(p,p.as_posix(),compress_type=ZIP_STORED if p.suffix in ('.rigs','.apk','.bytes','.png') else ZIP_DEFLATED)
def common(z):
    add(z,'docs/history/HAUS-SPATIAL.md')
    add(z,'tools/spatial_server.py')
    for p in (out/'Spatial').iterdir():
        if p.suffix in ('.html','.js','.json') or p.name in ['audit.log','live.log','live-quality.log','vrapi.log','dashboard.png']: add(z,p)
    for folder in ['pc','quest','quest50','reference']:
        for p in (out/'Spatial'/folder).iterdir():
            if p.suffix in ('.csv','.png'): add(z,p)
def build(name,source):
    target=out/name
    with ZipFile(target,'w',compresslevel=2) as z:
        common(z)
        if source:
            for proj in ['RigsUnity','RigsQuest']:
                for d in ['Assets','Packages','ProjectSettings']:
                    for p in (Path(proj)/d).rglob('*'):
                        if any(part.startswith(('XR 1','XR 2','XR 3')) for part in p.parts): continue
                        if p.suffix in ['.keystore','.jks']:continue
                        add(z,p)
            for p in Path('tools/gs_import').iterdir():
                if p.suffix in ['.json','.py','.md']:add(z,p)
            for p in ['tests/spatial_metrics.py','tests/spatial_archive.py']:add(z,p)
        else:
            for p in Path('RigsUnity/Builds/HausWindows').rglob('*'):
                if 'DoNotShip' not in str(p):add(z,p)
            for p in ['outputs/Spatial/Haus-Spatial.rigs','outputs/Formats/haus.rigs','outputs/Haus.apk']:add(z,p)
    with ZipFile(target) as z:
        assert z.testzip() is None
        print(name,len(z.namelist()),target.stat().st_size,flush=True)
build('RIGS-Haus-Spatial.zip',False)
build('RIGS-Spatial-Source.zip',True)
