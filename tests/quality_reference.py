"""Full Church scan at twice the Quest 2 size, the first view of each window. Compare with RIGS_WIDTH=1500."""
import sys
from pathlib import Path
import cv2,numpy as np
sys.path[:0]=['tools/gs_import','tests']
from quest_silk_reference import pose,draw
out=Path('outputs/Quality');a=np.load('outputs/Overdraw/church.npy',mmap_mode='r')
for j,start in enumerate((0,5.4,13.6)):
    target=out/f'ref1500-{j}.png'
    if target.is_file():continue
    eye,view=pose('Church',start);depth=np.zeros(len(a),'f')
    for k in range(0,len(a),250000):
        u,v,d=(a[k:k+250000,:3]-eye).dot(view.T).T
        depth[k:k+len(d)]=np.where((d>.01)&(abs(u)<1.35*d)&(abs(v)<1.35*d),d,0)
    ids=np.flatnonzero(depth);pic=draw(a,ids[np.argsort(-depth[ids])],eye,view,1648,1500,90)
    assert pic.std()>5 and cv2.imwrite(str(target),pic[:,:,::-1]);print(target,flush=True)
