"""Pipeline the original per-frame reconstruction behind a running robot capture."""
import json
from pathlib import Path
import time
import argparse
import numpy as np
from PIL import Image
from reconstruct import project, read_view, fuse, save_ply, encode


def wait_for(path):
    deadline=time.monotonic()+240
    while not path.is_file():
        if time.monotonic()>deadline:
            raise TimeoutError(f'No capture progress at {path}')
        time.sleep(1)


def run(folder,out,pitch):
    info=json.loads((folder/'rig.json').read_text('utf8'))
    ply=out/'ply'
    ply.mkdir(parents=True,exist_ok=True)
    (out/'multivideo').mkdir(exist_ok=True)
    (out/'multivideo'/'rig.json').write_text(json.dumps(info,indent=2))
    counts=[]
    for i in range(info['count']):
        wait_for(folder/'cam-000'/f'{i+1:06d}.exr' if i+1<info['count'] else folder/'complete')
        path=ply/f'{i:06d}.ply'
        if path.exists():
            with path.open('rb') as f:
                count=int(f.read(160).split(b'element vertex ')[1].splitlines()[0])
        else:
            samples=[]
            for camera in info['cameras']:
                frame=read_view(folder,info,camera,i)
                samples.append(project(info,camera,*frame))
                if camera['name']=='cam-006':
                    image=Image.fromarray(np.uint8(np.clip(frame[0]*frame[1][...,None],0,1)*255))
                    tmp=out/'latest.tmp'
                    image.save(tmp,format='PNG')
                    tmp.replace(out/'latest.png')
            rows=fuse(np.concatenate(samples),pitch)
            count=len(rows)
            tmp=path.with_suffix('.tmp')
            save_ply(tmp,rows)
            tmp.replace(path)
        counts.append(count)
        print(i+1,count,flush=True)
    meta=dict(name='Whirlwind • Independent',frames=len(counts),fps=info['fps'],center=info['target'],
              radius=info['bounds_radius'],counts=counts,views=len(info['cameras']),pitch=pitch)
    (out/'clip.json').write_text(json.dumps(meta,indent=2))
    encode(out,info)


if __name__=='__main__':
    p=argparse.ArgumentParser()
    p.add_argument('capture',type=Path)
    p.add_argument('out',type=Path)
    p.add_argument('--voxel',type=float,default=.045)
    a=p.parse_args()
    run(a.capture,a.out,a.voxel)
