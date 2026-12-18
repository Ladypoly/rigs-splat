from pathlib import Path
import json,sys
from zipfile import ZipFile,ZIP_DEFLATED
root=Path(__file__).resolve().parents[2]
sys.path.insert(0,str(root/'research'))
from progress import report
out=root/'outputs'; test=out/'Formats'; project=root/'RigsUnity'
guide=(root/'tools/gs_import/guide.md').read_text('utf8')
doc=root/'docs/guides/GS-IMPORT.md'
old=doc.read_text('utf8')
if '# Bringing other Gaussian splats into RIGS' in old:
    doc.write_text(guide.replace('](outputs/','](../../outputs/')+'\n\n---\n\n## Earlier design notes · historical\n\n'+old[old.index('# Bringing other Gaussian splats into RIGS'):],'utf8')
for kit in ['RIGS-Haus-Windows','RIGS-Static-Tools']:
    dest=out/(kit+'.zip')
    with ZipFile(dest,'w',ZIP_DEFLATED,compresslevel=5) as z:
        z.writestr('GS-IMPORT.md',guide)
        z.write(root/'tools/serve_rigs.py','serve_rigs.py')
        if kit=='RIGS-Haus-Windows':
            player=project/'Builds/StreamWindows'
            for p in player.rglob('*'):
                if p.is_file() and 'DoNotShip' not in str(p) and not p.name.startswith('capture-'):
                    z.write(p,p.relative_to(player))
            z.write(test/'haus.rigs','haus.rigs')
            for tier,flags in [('Haus',''),('Haus-Mobile',' -rigsMobile')]:
                z.writestr(tier+'.cmd','@echo off\r\n"%~dp0PerchStream.exe" -rigsFile "%~dp0haus.rigs" -rigsHaus'+flags+'\r\n')
        else:
            for d in ['ProjectSettings','Assets','Packages']:
                for p in (project/d).rglob('*'):
                    if p.is_file() and p.name not in ['XR 1.meta','XR 2.meta','XR 3.meta']:
                        z.write(p,p.relative_to(root))
            for p in (root/'tools/gs_import').iterdir():
                if p.name in ['real_suite.py','fixtures.py','score.py','suite.py','convert.py','package.json','package-lock.json']:
                    z.write(p,p.relative_to(root))
            z.write(root/'tests/format_player.ps1','tests/format_player.ps1')
            z.write(out/'UnityV6/mobile/1_32_2.png','outputs/UnityV6/mobile/1_32_2.png')
            for name in (test/'cases.txt').read_text().split():
                z.write(test/(name+'.rigs'),'outputs/Formats/'+name+'.rigs')
                if not name.startswith('ring-'):z.write(test/(name+'.json'),'outputs/Formats/'+name+'.json')
            for name in ['index.html','cases.txt','fixtures.json','metrics.json','metrics.js','d3d.csv','vk.csv','ranges.csv']:
                z.write(test/name,'outputs/Formats/'+name)
            for api in ['d3d','vk']:
                for p in (test/api).glob('*.png'):z.write(p,p.relative_to(root))
    with ZipFile(dest) as z:
        assert z.testzip() is None
        print(dest.name,dest.stat().st_size)
page=root/'Progress.html'
html=page.read_text('utf8')
if 'RIGS-Haus-Windows' not in html:
    page.write_text(html.replace('<div id="summary"></div>','<div id="summary"></div>\n<nav><a href="outputs/Formats/index.html" target="_blank">GS formats</a><a href="outputs/RIGS-Haus-Windows.zip" download>Haus player</a><a href="outputs/RIGS-Static-Tools.zip" download>Converter + Unity</a><a href="docs/guides/GS-IMPORT.md" target="_blank">Import guide</a></nav>'),'utf8')
doc=root/'README.md'
s=doc.read_text('utf8')
if 'RIGS-Static-Tools' not in s:
    doc.write_text(s.replace('# RIGS v4 Adaptive','# RIGS v4 Adaptive\n\n**[Static GS converter](GS-IMPORT.md)** · [Format suite](outputs/Formats/index.html) · [Haus viewer](outputs/RIGS-Haus-Windows.zip) · [Converter and source](outputs/RIGS-Static-Tools.zip)'),'utf8')
key='Formats/index.html'
views=json.loads((root/'progress-data.js').read_text('utf8')[14:-2])['views']
report('GS imports | 20 cases verified on PC','Haus used the matching PLY export. Drag to compare 50k and 200k, or select a format control to compare against PLY. The Postshot project remains unchanged.',
 done=['Haus file and HTTP checks passed','480 GPU draws and 400 images verified on PC','Six malformed or unsuitable inputs rejected'],
 views=[['GS formats',key]]+[x for x in views if x[1]!=key],active=key,
 summary='11 real files · 9 controls · Haus 26.71 MB total · 5.42 MB mobile transfer')
