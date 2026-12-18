"""Reproducible Unity sources and headset comparison. Scene archives stay separate."""
from zipfile import ZipFile,ZIP_DEFLATED,ZIP_STORED
from pathlib import Path
out=Path('outputs')
target=out/'RIGS-Surface-Source.zip'
with ZipFile(target,'w',compression=ZIP_DEFLATED,compresslevel=2) as z:
    def add(p):
        p=Path(p)
        if p.is_file():z.write(p,p.as_posix(),compress_type=ZIP_STORED if p.suffix in ['.png','.bytes'] else ZIP_DEFLATED)
    for d in ['Assets','Packages','ProjectSettings']:
        for p in (Path('RigsQuest')/d).rglob('*'):
            if any(part.startswith(('XR 1','XR 2','XR 3')) for part in p.parts): continue
            if p.suffix in ['.keystore','.jks']:continue
            add(p)
    for p in ['docs/quest/QUEST-SURFACE.md','Quest-Surface.ps1','tests/package_surface.py','tests/quest_surface.py','tests/verify_surface.py','tools/spatial_server.py','outputs/Residency/church-license.txt']:
        add(p)
    for name in ['convert','haus_reference','church_spatial','residency_reference','surface','surface_far','surface_bake']:
        add(Path('tools/gs_import')/(name+'.py'))
    for p in (out/'Residency').glob('*-ref*.png'):add(p)
    for p in (out/'Surface').iterdir():
        if p.suffix in ['.js','.html','.json','.png','.csv','.log']:add(p)
with ZipFile(target) as z:
    assert z.testzip() is None
    assert 'RigsQuest/Assets/RigsV6/Sample/SurfaceViews.cs' in z.namelist()
    assert len([p for p in z.namelist() if p.endswith('.png') and p.startswith('outputs/')])>=24
    print(target,len(z.namelist()),target.stat().st_size)
