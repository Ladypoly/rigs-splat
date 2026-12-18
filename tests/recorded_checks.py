"""Calibrated recordings, foreground extraction, invalid input and landmark solves."""
import json
from pathlib import Path
import tempfile
import sys
import cv2
import numpy as np
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'research'))
from recorded_capture import Camera,extrinsic,run

folder=Path('outputs/CameraPilot')
take=json.loads((folder/'take.json').read_text('utf8'))
for src in take['cameras']:
    m=np.asarray(src['c2w'])
    k=np.asarray(src['K'])
    points=np.array(take['center'])+np.random.default_rng(591).normal(size=(14,3))
    local=(points-m[:3,3])@m[:3,:3]
    px=local@k.T
    calib=dict(src,landmarks=np.column_stack([points,px[:,:2]/px[:,2:]]).tolist())
    del calib['c2w']
    np.testing.assert_allclose(extrinsic(calib,k),m,atol=1e-5)
    calib['landmarks'][0][3]+=40
    try:extrinsic(calib,k)
    except ValueError:pass
    else:raise AssertionError('bad pose accepted')
with tempfile.TemporaryDirectory() as work:
    src=dict(take['cameras'][0],start=1,distortion=[0]*5,background=str(Path(work)/'background.png'))
    del src['mask']
    cv2.imwrite(src['background'],np.zeros((896,896,3),'u1'))
    c=Camera(src,folder,take['fps'],5)
    c.advance()
    assert .01<c.mask.mean()<.9
    for v in c.streams:v.release()
    for fps,length in [(24,5),(2,6)]:
        try:Camera(src,folder,fps,length)
        except ValueError:pass
        else:raise AssertionError('rate or length mismatch accepted')
    for bad in [dict(splats=200001),dict(grid=12),dict(frames=0),dict(cameras=[])]:
        manifest=Path(work)/'invalid.json'
        manifest.write_text(json.dumps({**take,**bad}))
        try:run(manifest,Path(work)/'invalid.rigs')
        except ValueError:pass
        else:raise AssertionError('invalid manifest accepted')
print('Camera input checks passed.')
