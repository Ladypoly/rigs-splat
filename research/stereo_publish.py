"""Build the local comparison for the tree-and-branch pilot."""
import json
from pathlib import Path
from stereo_score import files,out
from progress import report

def load(path):
    return json.loads(path.read_text('utf8'))

def build(selected):
    data=load(out/'metrics.json')
    stats=load(out/'checked.json')
    motion=load(out/'motion.json')
    data.update(paths={},tracking={},motion={},transfer={},selected=selected,geometry=load(out/'geometry-check.json'))
    for k,path in files.items():
        if k not in data:continue
        rel=path.relative_to(out).with_suffix('').as_posix() if k!='pilot' else '../CameraPilot/pilot'
        key=rel if k!='pilot' else 'pilot'
        data['paths'][k]=rel
        data['transfer'][k]=stats[key]
        data['motion'][k]=motion[key]
        assert stats[key]['bytes']==data[k]['bytes'] and path.with_suffix('.html').exists()
        if k!='pilot':data['tracking'][k]=load(path.parent/'tracking.json')
    assert len(data['views'])==84
    text=json.dumps(data,indent=2)
    (out/'study.json').write_text(text,encoding='utf8')
    template=Path('web/stereo_compare.html').read_text('utf8')
    css=Path('web/detail_compare.html').read_text('utf8').split('<style>')[1].split('</style>')[0]
    (out/'index.html').write_text(template.replace('__STYLE__',css).replace('__RESULTS__',text),encoding='utf8')
    old=json.loads(Path('progress-data.js').read_text('utf8')[14:-2])['views']
    links=[['Stereo comparison','Stereo/index.html'],['Orbit selected fit','Stereo/'+data['paths'][selected]+'.html'],
           ['Stereo 20k','Stereo/control-36.html'],['Camera pilot','CameraPilot/pilot.html']]
    result=data[selected]
    report('Recorded v5 | Comparison ready','Select the left and middle fits to compare them with Blender. The 18 input videos were synthesized from separate cameras.',
        views=links+[v for v in old if v[0] not in dict(links) and v[1] not in dict(links).values()],active=links[0][1],
        summary=f"84 withheld views · 20k pilot {data['pilot']['psnr']:.2f} dB · Selected 200k stereo {result['psnr']:.2f} dB · {result['bytes']/1e6:.2f} MB",
        done=['Verified track IDs across shuffled seeks and four levels','Compared decoded movement with nearby Blender surface points'])

if __name__=='__main__':
    import sys
    build(sys.argv[1] if len(sys.argv)>1 else 'branch')
