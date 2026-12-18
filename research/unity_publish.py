"""Publish PC-only native Unity evidence and portable artifacts."""
from pathlib import Path
import json,zipfile,sys
import cv2,numpy as np
from progress import report
out=Path('outputs/UnityV6')
project=Path('RigsUnity')
win=project/'Builds/Windows'
def package(dest,paths,base):
    target=out.parent/dest
    with zipfile.ZipFile(target,'w',zipfile.ZIP_DEFLATED,compresslevel=4) as z:
        for folder in paths:
            for file in ([folder] if folder.is_file() else sorted(folder.rglob('*'))):
                if file.is_file():
                    rel=file.relative_to(base).as_posix()
                    if file.suffix=='.meta' and file.with_suffix('').is_dir() and not any(file.with_suffix('').iterdir()):continue
                    z.write(file,rel)
        z.write('docs/guides/UNITY6.md','README.md')
    with zipfile.ZipFile(target) as z:
        assert z.testzip() is None
        print(target,target.stat().st_size,len(z.namelist()))
def verify():
    data=json.loads((out/'metrics.json').read_text())
    dx=(out/'sweep.csv').read_text().splitlines()
    vk=(out/'vulkan.csv').read_text().splitlines()
    assert len(dx)==289 and dx==vk
    data['stereo']={}
    for api in ('Vulkan','Direct3D11'):
        read=lambda mode,id:cv2.imread(str(out/f'{api}-{mode}-{id}.png')).astype('int16')
        a,b=[read('pair',i) for i in [0,1]]
        disparity=np.abs(a-b).mean()
        worst=max(int(np.abs(read('pair',i)-read('single',i)).max()) for i in (0,1))
        assert worst<=1 and disparity>5 and min(a.max(),b.max())>128
        data['stereo'][api]=dict(maxError=worst,meanViewDifference=disparity)
        print(api,data['stereo'][api])
    for n in (50000,200000):
        src=win/f'capture-{n}.png'
        img=cv2.imread(str(src))
        assert img.shape==(720,960,3) and np.count_nonzero(img[:,:,2]>95)>15000
        (out/src.name).write_bytes(src.read_bytes())
    assert len(data['views'])==108
    text=json.dumps(data,indent=2,allow_nan=False)
    (out/'results.json').write_text(text,'utf8')
    (out/'native.html').write_text(Path('web/unity_compare.html').read_text('utf8').replace('__RESULTS__',text),'utf8')
    return data
if __name__=='__main__':
    data=verify()
    if '--package' in sys.argv:
        package('RIGS-Unity-Windows.zip',[win/k for k in ('Perch_Data','MonoBleedingEdge','D3D12','Perch.exe','UnityCrashHandler64.exe','UnityPlayer.dll')],win)
        package('RIGS-Unity-Project.zip',[project/k for k in ('Assets','Packages','ProjectSettings')],project)
    if '--publish' in sys.argv:
        old=json.loads(Path('progress-data.js').read_text('utf8')[14:-2])['views']
        views=[['Unity v6','UnityV6/native.html']]+[v for v in old if not v[1].startswith('UnityV6/')]
        report('Unity v6 | PC tests complete',
          'The native Windows demo and Unity project are ready. Compare the PC stereo slices, Blender references and packaged player here. Quest 2 is the target. Headset performance remains untested.',
          done=['All 72 native pose hashes verified','576 GPU selections checked at 25k, 50k, 100k and 200k across two PC graphics APIs',
          'Verified both single-pass slices against independent eye draws on PC D3D11 and Vulkan',
          'Windows URP playback and 216 matched Unity renders checked'],
          summary='Native Unity · 384,500 source · 50k mobile cap · 200k desktop cap · PC only',
          views=views,active='UnityV6/native.html')
