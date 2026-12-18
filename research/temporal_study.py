"""Verify browser output against the scored v3 images, then publish the clip study."""
import json
from pathlib import Path
import shutil
import zipfile
from PIL import Image, ImageChops
from temporal import BASE, CLIP, ROOT, read_blocks, references
from viewer import standalone


def read(path):
    return json.loads(path.read_text('utf8'))


def verify():
    parity = read(ROOT/'parity.json')
    m,blocks = read_blocks(CLIP,4)
    old,base_blocks = read_blocks(BASE,3)
    assert blocks[0]==base_blocks[0]
    assert len(parity['levels'])==4 and all(l['identicalFrames']==m['frames'] for l in parity['levels'])
    assert m['count']==old['count']==200000
    for v,path in [('v3',BASE),('v4',CLIP)]:
        assert path.stat().st_size==parity[v]['bytes']
    measured = read(BASE.parent/'metrics.json')
    views = []
    (ROOT/'reference').mkdir(exist_ok=True)
    for view in measured['views']:
        name = f"{view['frame']}_{view['view']}.png"
        with Image.open(BASE.parent/'v3'/name) as ref:
            rgb = ref.convert('RGB')
            assert rgb.size==(576,576)
            for v in ['v3','v4']:
                with Image.open(ROOT/v/name) as image:
                    assert image.size==rgb.size
                    if ImageChops.difference(rgb,image.convert('RGB')).getbbox():
                        raise ValueError(f'{v} {name} differs from scored v3')
        shutil.copyfile(BASE.parent/'reference'/name,ROOT/'reference'/name)
        views.append(dict(frame=view['frame'],view=view['view'],changed=0,psnr=view['v3']['psnr']))
    assert len(views)==36
    for v in ('v3','v4'):
        parity[v]['quality']=measured['v3']
    parity.update(views=views,spans=read(ROOT/'spans.json'),span=m['span'],count=m['count'],frames=m['frames'])
    refs=references(m['frames'],m['span'])
    def path(i):
        if not refs[i]:
            return {i}
        a,b=refs[i]
        return {i}|path(a)|path(b)
    parity['seeks']=[dict(blocks=sorted(path(i)),v3=old['sizes'][5+i],
                          v4=sum(m['sizes'][6+j] for j in path(i))) for i in range(len(refs))]
    result=json.dumps(parity,indent=2)
    (ROOT/'metrics.json').write_text(result,encoding='utf8')
    template=Path('web/temporal_compare.html').read_text('utf8')
    (ROOT/'index.html').write_text(template.replace('__RESULTS__',result),encoding='utf8')
    standalone(CLIP,ROOT/'Perch-v4.html')
    standalone(None,ROOT/'Player.html')
    print('36 exact RGB comparisons;',max(s['v4'] for s in parity['seeks']),'bytes worst cold seek')
    return views


def package(views):
    files=[Path(s) for s in ['docs/formats/RIGS4.md','research/temporal.py','research/rigs.py','research/viewer.py','web/index.html',
                             'web/rigs-bundle.js','web/rigs-player.js','web/rigs.mjs','web/surface.mjs',
                             'web/temporal.mjs','web/display.js']]
    files.extend(ROOT/p for p in ['Perch-v4.rigs','Perch-v4.html','Player.html','metrics.json','index.html'])
    files.extend(ROOT/folder/f"{v['frame']}_{v['view']}.png" for v in views for folder in ('v3','v4','reference'))
    dest=ROOT.parent/'RIGS-v4-200k.zip'
    with zipfile.ZipFile(dest,'w') as archive:
        for path in files:
            archive.write(path,path.as_posix(),compress_type=zipfile.ZIP_STORED if path.suffix in ('.rigs','.png') else zipfile.ZIP_DEFLATED)
    with zipfile.ZipFile(dest) as z:
        assert z.testzip() is None and len(z.namelist())==len(set(z.namelist()))==len(files)
        print(len(files),'files verified',dest.stat().st_size,'bytes')


if __name__=='__main__':
    import sys
    views=verify()
    if '--package' in sys.argv:
        package(views)
