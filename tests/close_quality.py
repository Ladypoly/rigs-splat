"""Direct comparisons to original-scan renders at six close Church views."""
from steady_quality import gradient
from pathlib import Path
import cv2,json,sys,numpy as np
from skimage.metrics import structural_similarity
out=Path('outputs/DetailPC')
def score(a,b):
    assert a.shape==b.shape==(824,750,3)
    g,h=gradient(a),gradient(b)
    mask=g>12
    retained=100*np.minimum(g[mask],h[mask]).sum()/g[mask].sum()
    def patches(m):
        return m[28:796,15:735].reshape(16,48,15,48).mean((1,3))
    # Compare local gradients only on textured parts of the reference.
    # Measure abrupt changes of relative sharpness between adjacent tiles.
    ref=patches(g)
    ratio=100*patches(h)/(ref+1e-5)
    valid=ref>5
    diffs=np.r_[np.abs(np.diff(ratio,axis=0))[valid[:-1]&valid[1:]],np.abs(np.diff(ratio,axis=1))[valid[:,:-1]&valid[:,1:]]]
    return np.array([cv2.PSNR(a,b),structural_similarity(a,b,channel_axis=2,data_range=255),retained,np.median(ratio[valid]),np.percentile(diffs,95),np.max(diffs)],float)
def measure(name):
    scores=[]
    for i in range(6):
        a,b=[cv2.imread(str(out/f'{n}{i}.png')) for n in ('ref',name)]
        r=cv2.imread(str(out/f'{name}{i}R.png'))
        assert r.shape==a.shape and cv2.absdiff(r,b).mean()>.1
        scores.append(score(a,b))
    avg=np.mean(scores,axis=0)
    print(name,np.round(avg,3),flush=True)
    print(np.round(scores,2),flush=True)
    data=dict(mean=avg.tolist(),views=np.array(scores).tolist())
    (out/(name+'-quality.json')).write_text(json.dumps(data,indent=2))
    return data
if __name__=='__main__':
    for name in sys.argv[1:]:measure(name)
