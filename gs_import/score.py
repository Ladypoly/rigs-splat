"""Validate Unity captures and summarize the static format suite without touching inputs."""
from pathlib import Path
import csv,json,struct,zlib
from PIL import Image
import numpy as np
root=Path(__file__).resolve().parents[1]
out=root/'outputs/Formats'
names=(out/'cases.txt').read_text().split()
fixtures=json.loads((out/'fixtures.json').read_text())
assert len(names)==len(set(names))==20 and len(fixtures['rejected'])==6
def image(path):
    with Image.open(path) as im:return np.asarray(im.convert('RGB'),dtype=np.float32)
def load(api,tag,tier,view):
    p=out/api/f'{tag}-{tier}-{view}.png'
    img=image(p)
    assert img.shape==(576,576,3) and np.count_nonzero(img>10)>1000,p
    return img
def header(tag):
    f=out/(tag+'.rigs')
    with f.open('rb') as fp:
        magic,size,crc=struct.unpack('<4sII',fp.read(12))
        raw=fp.read(size)
        assert magic==b'RGS6' and zlib.crc32(raw)==crc
        h=json.loads(raw)
    assert 12+size+sum(h['sizes'])==f.stat().st_size
    return h
draws={}
for api in ['d3d','vk']:
    rows=list(csv.DictReader((out/(api+'.csv')).open()))
    assert len(rows)==len(names)*12
    assert {r['id'] for r in rows}==set(names)
    assert all(0<int(r['selected'])<=min(int(r['limit']),int(r['count']),200000) for r in rows)
    assert np.abs(image(out/api/'animated.png')-image(root/'outputs/UnityV6/mobile/1_32_2.png')).mean()<.01
    draws[api]=rows
report={}
for tag in names:
    h=header(tag)
    m=fixtures[tag] if tag in fixtures else json.loads((out/(tag+'.json')).read_text())
    assert m['sourceCount']==h['sourceCount']
    errs=[];gaps=[];refs=[];eyes=[]
    for tier in ['full','mobile']:
        for view in [0,1,2,'eye0','eye1']:
            img=load('d3d',tag,tier,view)
            other=load('vk',tag,tier,view)
            errs.append(float(np.abs(img-other).mean()))
            if view=='eye0':eye=img
            if view=='eye1':
                eyes.append(float(np.abs(img-eye).mean()))
                assert eyes[-1]>0,(tag,tier)
            if tier=='full' and isinstance(view,int):
                gaps.append(float(np.abs(img-load('d3d',tag,'mobile',view)).mean()))
                if tag in fixtures:refs.append(float(np.abs(img-load('d3d','ring-ref',tier,view)).mean()))
    if tag.startswith('ring-sh'):assert max(refs)>1,(tag,refs)
    elif refs:assert max(refs)<2,(tag,refs)
    assert max(errs)<.1,(tag,errs)
    full=m['bytes']-sum(h['sizes'])+h['sizes'][0]
    mobile=m['bytes']-sum(h['sizes'])+h['sizes'][-1]
    report[tag]=dict(n=h['sourceCount'],sh={0:0,9:1,24:2,45:3}[h['rest']],counts=h['counts'],source=m['sourceBytes'],
        bytes=m['bytes'],full=full,mobile=mobile,gap=np.mean(gaps),gpuMax=max(errs),reference=refs)
    print(tag,round(max(errs),5),round(np.mean(gaps),3),[round(x,3) for x in refs])
ranges=list(csv.reader((out/'ranges.csv').open()))[-6:]
for j,tier in enumerate(['full','mobile']):
    assert sum(int(x[3]) for x in ranges[j*3:j*3+3])==report['haus'][tier]
(out/'metrics.json').write_text(json.dumps(report,indent=2))
(out/'metrics.js').write_text('const results='+json.dumps(report)+';')
print('Passed',sum(map(len,draws.values())),'draws,',len(names)*20,'images')
