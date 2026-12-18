"""Independent tower shot using every in-frustum original PLY row."""
from pathlib import Path
import numpy as np,sys,cv2
from scipy.spatial.transform import Rotation
sys.path.insert(0,'tools/gs_import')
from haus_reference import draw
out=Path('outputs/Overdraw')
a=np.load(out/'church.npy',mmap_mode='r')
axes=Rotation.from_euler('YX',[15,-15.5],degrees=True).as_matrix().T
axes=axes*[[1],[-1],[1]]*[1,-1,1]
eye=np.array([-8.1,-2.2,-9.5])
depth=np.zeros(len(a),'f')
for j in range(0,len(a),250000):
    pts=a[j:j+250000,:3]
    u,v,d=(pts-eye).dot(axes.T).T
    depth[j:j+len(pts)]=np.where((d>.01)&(abs(u)<1.35*d)&(abs(v)<1.35*d),d,0)
ids=np.flatnonzero(depth)
order=ids[np.argsort(-depth[ids])]
im=draw(a,order,eye,axes,824,1196,70)
cv2.imwrite(str(out/'tower-ref.png'),im[:,:,::-1])
print('Church exterior',len(ids),im.mean())
