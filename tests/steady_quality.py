"""Fidelity on matched 750x824 left-eye images. No sharpening or temporal filtering."""
import cv2,numpy as np,json,sys
from pathlib import Path
from skimage.metrics import structural_similarity
out=Path('outputs/Steady')
d=Path('outputs/Smooth')
views=[-1,11,431,1007,1583]
def gradient(im):
    x=cv2.cvtColor(im,cv2.COLOR_BGR2GRAY).astype(np.float32)
    return cv2.magnitude(cv2.Sobel(x,-1,1,0,scale=.125),cv2.Sobel(x,-1,0,1,scale=.125))
def quality(name,folder=d):
    scores=[]
    for frame in views:
        a=cv2.imread(str(out/f'ref{frame}.png'))
        b=cv2.imread(str(folder/f'{name}{frame}.png'))
        assert a.shape==b.shape==(824,750,3)
        g,h=gradient(a),gradient(b)
        mask=g>12
        # Contrast measured only at reference edges. Do not count extra
        # gradient energy in flat areas as recovered detail.
        edge=100*np.minimum(g[mask],h[mask]).sum()/g[mask].sum()
        scores.append((cv2.PSNR(a,b),structural_similarity(a,b,channel_axis=2,data_range=255),edge))
    return dict(mean=np.mean(scores,axis=0).tolist(),views=np.array(scores).tolist())
if __name__=='__main__':
    for name in sys.argv[1:]:
        r=quality(name)
        print(name,np.round(r['mean'],5),np.round(np.array(r['views'])[:,1],4))
