"""Make a 2 fps recorded-video input fixture from six sampled training poses."""
from pathlib import Path
import cv2
import numpy as np
import json

root=Path('outputs/CameraPilot')
root.mkdir(exist_ok=True,parents=True)
train=Path('outputs/SurfaceStudy/train')
times=[0,12,25,37,54,70]
rig=json.loads((train/'0/rig.json').read_text())
assert all(json.loads((train/str(t)/'rig.json').read_text())['cameras']==rig['cameras'] for t in times)
spec=dict(name='Camera pilot · synthetic video',fps=2,frames=len(times),cameras=[],center=rig['target'],
          size=[13,12,13],grid=256,splats=20000)
for j in [0,1,2,3,4,5,6,7,8,9,10,12,14,16,18,20,22,24]:
    c=rig['cameras'][j]
    name=c['name']
    video=name+'.mp4'
    mask=name+'-mask.mp4'
    enc=[cv2.VideoWriter(str(root/path),cv2.VideoWriter_fourcc(*'mp4v'),2,(896,896)) for path in [video,mask]]
    assert all(v.isOpened() for v in enc)
    for t in times:
        a=np.load(Path('outputs/Detail/train')/f'{t}-{name}.npy').astype('f4')
        bgr=np.rint(a[:,:,2::-1]/a[:,:,3:4].clip(.01)*255).clip(0,255).astype('u1')
        enc[0].write(bgr)
        enc[1].write(cv2.cvtColor((a[:,:,3]*255).astype('u1'),cv2.COLOR_GRAY2BGR))
    for v in enc:v.release()
    # OpenCV camera-to-world, x right, y down, z forward.
    mat=np.array(c['c2w'])@np.diag([1,-1,-1,1])
    spec['cameras'].append(dict(video=video,mask=mask,start=0,width=896,height=896,
        K=[[c['fx'],0,c['cx']-.5],[0,c['fy'],c['cy']-.5],[0,0,1]],c2w=mat.tolist()))
(root/'take.json').write_text(json.dumps(spec,indent=2),encoding='utf8')
print('Recorded fixture',len(spec['cameras']),'cameras',times)
