"""Independent left-eye references for MotionTrial.ScenePose at 750 x 824."""
from pathlib import Path
import cv2, sys
import numpy as np
from scipy.spatial.transform import Rotation
sys.path.insert(0,'tools/gs_import')
from haus_reference import draw
out=Path('outputs/Steady')
out.mkdir(exist_ok=True,parents=True)
a=np.load('outputs/Overdraw/church.npy',mmap_mode='r')
for frame in (-1,11,431,1007,1583):
    t=max(frame,0)/72.
    progress=.5-.5*np.cos(t*2*np.pi/25)
    pos=np.array([-8.1,2.2,-9.5])+[12*progress,.12*np.sin(1.35*t),3.7*progress+1.6*np.sin(.84*t)]
    yaw=15+27*np.sin(t*1.22)-38*progress+60*(8<=t<12)-90*(16<=t<20)
    axes=Rotation.from_euler('YX',[yaw,-15.5+7*np.sin(t*1.75)],degrees=True).as_matrix().T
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
