"""Independent left-eye references for MotionTrial.ScenePose at 750 x 824."""
from pathlib import Path
import cv2, sys
import numpy as np
from scipy.spatial.transform import Rotation
sys.path.insert(0,'tools/gs_import')
from haus_reference import draw
out=Path('outputs/DetailPC')
out.mkdir(exist_ok=True,parents=True)
a=np.load('outputs/Overdraw/church.npy',mmap_mode='r')
for frame,(x,y,z,yaw,pitch) in enumerate([(-7.3,2,-4.55,9,-7),(-3.6,2.1,-5.85,-10,-6),(3.1,2.15,-4.42,-14,-9),(6.1,1.9,-3.15,-18,-9),(-8.51,1.13,-4.17,33,48),(-5.25,1.05,-5.45,32,50)]):
    if (out/f"ref{frame}.png").exists():continue
    pos=np.array([x,y,z])
    axes=Rotation.from_euler('YX',[yaw,pitch],degrees=True).as_matrix().T
    eye=(pos-.032*axes[0])*[1,-1,1]
    axes=axes*[[1],[-1],[1]]*[1,-1,1]
    depth=np.zeros(len(a),'f')
    for j in range(0,len(a),250000):
        pts=a[j:j+250000,:3]
        u,v,d=(pts-eye).dot(axes.T).T
        depth[j:j+len(pts)]=np.where((d>.01)&(abs(u)<1.35*d)&(abs(v)<1.35*d),d,0)
    ids=np.flatnonzero(depth)
    order=ids[np.argsort(-depth[ids])]
    im=draw(a,order,eye,axes,824,750,90)
    assert cv2.imwrite(str(out/f'ref{frame}.png'),im[:,:,::-1])
    print(frame,len(ids),im.mean(),flush=True)
