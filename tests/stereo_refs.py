"""Only the evaluation stage opens the Blender views absent from the recordings."""
from pathlib import Path
import cv2,json
import numpy as np
root=Path('outputs/Stereo')
folder=Path('outputs/SurfaceStudy/train')
take=json.loads(Path('outputs/CameraPilot/take.json').read_text('utf8'))
used={Path(cam['video']).stem for cam in take['cameras']}
times=[0,12,25,37,54,70]
rig=json.loads((folder/'0/rig.json').read_text())
cams=[c for c in rig['cameras'] if c['name'] not in used]
assert len(cams)==14 and len(used)==18
for c in cams:
    assert all(not np.allclose(np.array(c['c2w'])[:3,3],np.array(v['c2w'])[:3,3]) for v in take['cameras'])
data=dict(width=896,height=896,cameras=cams,times=times)
(root/'evaluation.json').write_text(json.dumps(data,indent=2))
(root/'reference').mkdir(exist_ok=True)
for t,i in enumerate(times):
    assert json.loads((folder/str(i)/'rig.json').read_text())['cameras']==rig['cameras']
    for j,c in enumerate(cams):
        a=np.load(Path('outputs/Detail/train')/f"{i}-{c['name']}.npy")
        rgb=np.rint(a[:,:,:3].astype('f4')*255).clip(0,255).astype('u1')
        assert cv2.imwrite(str(root/'reference'/f'{t}_{j}.png'),rgb[:,:,::-1])
print('Blender evaluation views:',[c['name'] for c in cams])
