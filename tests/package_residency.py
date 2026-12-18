"""Local source and captured comparisons. Keep the two large spatial archives separate."""
from pathlib import Path
from zipfile import ZipFile, ZIP_STORED, ZIP_DEFLATED
out=Path('outputs')
target=out/'RIGS-Residency-Source.zip'
with ZipFile(target,'w',compression=ZIP_DEFLATED,compresslevel=2) as z:
    def add(p):
        p=Path(p)
        if p.is_file():
            z.write(p,p.as_posix(),compress_type=ZIP_STORED if p.suffix in ['.png','.bytes'] else ZIP_DEFLATED)
    for d in ['Assets','Packages','ProjectSettings']:
        for p in (Path('RigsUnity')/d).rglob('*'):
            if any(part.startswith(('XR 1','XR 2','XR 3')) for part in p.parts): continue
            if p.suffix in ['.keystore','.jks']:continue
            add(p)
    for p in ['docs/quest/QUEST-RESIDENCY.md','Residency-PC.ps1','tests/package_residency.py','tests/residency.py',
              'outputs/Motion/metrics.json','outputs/Motion/simulation/work.json']:
        add(p)
    for name in ['convert','spatial','haus_reference','church_spatial','residency_reference']:
        add(Path('tools/gs_import')/(name+'.py'))
    for p in (out/'Residency').rglob('*'):
        if p.suffix in ['.png','.csv','.html','.js','.json','.txt'] and not p.name.endswith('-pass.json'):add(p)
with ZipFile(target) as z:
    assert z.testzip() is None
    assert len([p for p in z.namelist() if '/pan' in p and p.endswith('.png')])==8*73
    assert 'RigsUnity/Assets/RigsV6/Editor/ResidencyChecks.cs' in z.namelist()
    assert 'outputs/Residency/church-license.txt' in z.namelist()
    assert all(not p.endswith('.rigs') for p in z.namelist())
    print(target,len(z.namelist()),target.stat().st_size)
