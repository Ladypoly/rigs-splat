"""Flicker during quick head turns, from Checks.FarTurns. Usage: far_turns.py Church-Base [Church-Other ...]
Each image is turned back to the pose one frame earlier. The eye stays in place, so a steady picture would match."""
import csv,sys
from pathlib import Path
import numpy as np,cv2
d=Path(__file__).resolve().parents[1]/'outputs/Refine/unity'
W,H=375,412;f=H/2
K=np.array([[f,0,.5-W/2],[0,f,.5-H/2],[0,0,-1.]]) # camera looks along -z
bands=['<12','12-30','30-80','>80']
def load(tag,stop):
    rows=list(csv.DictReader((d/f'turn-{tag}-{stop}.csv').open()))
    raw=np.fromfile(d/f'turn-{tag}-{stop}.bin',np.uint8).reshape(len(rows),2,H,W)
    R=np.array([[[float(r[f'm{i}{j}']) for j in range(3)] for i in range(3)] for r in rows])
    return rows,raw,R/np.linalg.norm(R,axis=2,keepdims=True)
def errors(raw,R,flip,first=1,step=1):
    S=np.diag([1,flip,1.])
    for n in range(first,len(raw),step):
        # Pixel of frame n-1 for each pixel of frame n.
        M=K@S@R[n-1]@R[n].T@S@np.linalg.inv(K)
        turn=np.degrees(np.arccos(np.clip((np.trace(R[n]@R[n-1].T)-1)/2,-1,1)))
        # Blurred, so resampling of fine texture does not count.
        a,b=[cv2.GaussianBlur(raw[k,0].astype(np.float32),(0,0),3) for k in (n-1,n)]
        flags=cv2.INTER_LINEAR|cv2.WARP_INVERSE_MAP
        a=cv2.warpPerspective(a,M,(W,H),flags=flags,borderValue=-999)
        ok=cv2.warpPerspective(np.ones((H,W),np.float32),M,(W,H),flags=flags)>.999
        yield n,turn,np.abs(a-b),ok
def main(tags):
    for tag in tags:
        total=np.zeros((4,5));worst=[[] for _ in bands];near=[];ms=[];cut=0
        for stop in range(3):
            rows,raw,R=load(tag,stop)
            flip=min((1,-1),key=lambda s:np.mean([e[ok].mean() for _,t,e,ok in errors(raw,R,s,40,4) if t>1]))
            near+=[int(r['near']) for r in rows];ms+=[float(r['ms']) for r in rows];cut+=int(rows[-1]['interrupted'])-int(rows[0]['interrupted'])
            for n,turn,e,ok in errors(raw,R,flip):
                if turn<.3:continue
                band=np.digitize(raw[n,1],[15,90,202]) # mean of the mask colors: red, red and green, white
                for b in range(4):
                    m=ok&(band==b)
                    if m.sum()<200:continue
                    v=e[m];total[b]+=[m.sum(),v.sum(),(v>2).sum(),(v>5).sum(),1];worst[b].append(1e4*(v>5).mean())
        print(f'\n{tag}: while turning, change per frame. near splats {np.mean(near):.0f}, plan {np.mean(ms):.2f} ms, p99 {np.percentile(ms,99):.2f}, fades cut {cut}')
        for b,name in enumerate(bands):
            p,s,x,y,n=total[b]
            if p:print(f'  {name:6} pixels {p/n:7.0f}  mean {s/p:.3f}  >2 {1e4*x/p:7.1f}  >5 {1e4*y/p:6.1f} per 10,000  p95 of >5 {np.percentile(worst[b],95):7.1f}')
if __name__=='__main__':main(sys.argv[1:])
