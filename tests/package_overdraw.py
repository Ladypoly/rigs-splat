"""Reproducible Unity sources and headset comparison. Scene archives stay separate."""
from zipfile import ZipFile,ZIP_DEFLATED,ZIP_STORED
from pathlib import Path
out=Path('outputs')
target=out/'RIGS-Overdraw-Source.zip'
with ZipFile(target,'w',compression=ZIP_DEFLATED,compresslevel=2) as z:
    def add(p):
        p=Path(p)
        if p.is_file():z.write(p,p.as_posix(),compress_type=ZIP_STORED if p.suffix in ['.png','.bytes'] else ZIP_DEFLATED)
    for d in ['Assets','Packages','ProjectSettings']:
        for project in ['RigsQuest','RigsUnity']:
         for p in (Path(project)/d).rglob('*'):
            if any(part.startswith(('XR 1','XR 2','XR 3')) for part in p.parts): continue
            if p.suffix in ['.keystore','.jks']:continue
            add(p)
    for p in ['docs/quest/QUEST-OVERDRAW.md','Quest-Near.ps1','tools/convert_mma.py','tests/package_overdraw.py','tests/quest_overdraw.py','tests/near_metrics.py','tests/exterior_metrics.py','tests/church_map.py','tests/tower_reference.py','tests/quest_surface.py','tests/verify_surface.py','tools/spatial_server.py','outputs/Residency/church-license.txt']:
        add(p)
    for name in ['convert','haus_reference','church_spatial','residency_reference','surface','surface_far','surface_bake']:
        add(Path('tools/gs_import')/(name+'.py'))
    for p in (out/'Residency').glob('*-ref*.png'):add(p)
    for mode in ['Near','Indexed','Unscaled']:
        for p in (out/'Residency'/('Exterior-'+mode)).iterdir():add(p)
    for p in (out/'Overdraw').iterdir():
        if p.suffix in ['.js','.html','.json','.png','.csv','.log']:add(p)
with ZipFile(target) as z:
    assert z.testzip() is None
    assert 'RigsUnity/Assets/Sample/QuestSimulator.unity' in z.namelist()
    assert 'RigsQuest/Assets/RigsV6/Sample/SurfaceViews.cs' in z.namelist()
    assert len([p for p in z.namelist() if p.endswith('.png') and p.startswith('outputs/')])>=24
    print(target,len(z.namelist()),target.stat().st_size)
