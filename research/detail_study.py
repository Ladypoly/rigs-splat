"""Publish the adaptive study and verify the portable kit."""
import json,sys,zipfile
from pathlib import Path
import cv2
import numpy as np
from detail_model import OUT,ROOT,read
from temporal import CLIP,read_blocks,references
from viewer import standalone

KEY='protected-32'
CLIPS={'v4':CLIP,'initial':OUT/'initial.rigs','Adaptive':OUT/'Adaptive.rigs',KEY:OUT/f'{KEY}.rigs'}

def build():
    data=read(OUT/'metrics.json')
    parity=read(OUT/'parity.json')
    m,_=read_blocks(CLIPS[KEY],4)
    assert m['count']==200000 and m['frames']==72 and len(data['views'])==36
    assert parity['v4']['bytes']==CLIPS[KEY].stat().st_size
    assert len(parity['levels'])==4 and all(l['identicalFrames']==72 for l in parity['levels'])
    d=np.load(OUT/f'{KEY}.npz')
    counts=d['by_part']
    data['allocation']=counts.tolist()
    data['oldAllocation']=np.load(ROOT/'budget.npz')['by_part'].tolist()
    data['preview']=parity['v4']['first']
    assert counts.sum()==m['count']
    refs=references(m['frames'],m['span'])
    def path(i):
        if not refs[i]:return {i}
        a,b=refs[i]
        return {i}|path(a)|path(b)
    data['seeks']=[dict(blocks=sorted(path(i)),v4=sum(m['sizes'][6+j] for j in path(i))) for i in range(len(refs))]
    detail_scores(data,CLIPS)
    data['wins']=sum(v[KEY]['psnr']>v['v4']['psnr'] for v in data['views'])
    result=json.dumps(data,indent=2)
    (OUT/'study.json').write_text(result,encoding='utf8')
    template=Path('web/detail_compare.html').read_text('utf8')
    (OUT/'index.html').write_text(template.replace('__RESULTS__',result),encoding='utf8')
    standalone(None,OUT/'Player.html')
    print(data['wins'],'wins,',data[KEY]['bytes'],'bytes,',data['preview'],'preview')
    return data


def detail_scores(data,clips,folder=OUT):
    # Cosine similarity of display luminance after removing a 1.25 pixel Gaussian blur.
    stats={k:np.zeros(4) for k in [*clips,'reference']}
    for v in data['views']:
        name=f"{v['frame']}_{v['view']}.png"
        def load(k):
            im=cv2.imread(str(folder/k/name),cv2.IMREAD_GRAYSCALE).astype('f4')
            assert im.shape==(576,576)
            return im
        def detail(im):
            return (im-cv2.GaussianBlur(im,(7,7),1.25))[mask].astype('f8')
        ref=load('reference')
        mask=cv2.erode((ref>12).astype('uint8'),np.ones((7,7),'uint8'))>0
        x=detail(ref)
        for k,acc in stats.items():
            y=detail(load(k))
            acc+=[np.sum(x*x),np.sum(x*y),np.sum(y*y),len(x)]
    data['reference']={}
    for k,(a,b,c,n) in stats.items():
        data[k].update(detail_cosine=b/np.sqrt(a*c),contrast=np.sqrt(c/n),detail_rmse=np.sqrt(max(0,(a+c-2*b)/n)))
        if k in clips:data[k]['bytes']=clips[k].stat().st_size


def package(data):
    files=[Path('docs/history/DETAIL.md'),Path('research/viewer.py'),OUT/'Player.html',OUT/'index.html',OUT/'study.json',
           CLIPS[KEY],OUT/f'{KEY}.html',CLIPS['Adaptive'],Path('web/index.html'),Path('web/rigs-bundle.js')]
    files.extend(OUT/k/f"{v['frame']}_{v['view']}.png" for v in data['views'] for k in [*CLIPS,'reference'])
    dest=OUT.parent/'RIGS-Adaptive-200k.zip'
    with zipfile.ZipFile(dest,'w') as archive:
        for path in files:
            archive.write(path,path.as_posix(),compress_type=zipfile.ZIP_STORED if path.suffix in ('.rigs','.png') else zipfile.ZIP_DEFLATED)
    with zipfile.ZipFile(dest) as z:
        assert z.testzip() is None and len(z.namelist())==len(set(z.namelist()))==len(files)
        print(len(files),'files verified',dest.stat().st_size,'bytes')


if __name__=='__main__':
    data=build()
    if '--package' in sys.argv:
        package(data)
