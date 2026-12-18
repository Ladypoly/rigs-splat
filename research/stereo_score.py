"""Score exported PNGs against the 14 withheld Cycles views at all six pilot instants."""
import cv2,json,sys
import numpy as np
from pathlib import Path
out=Path('outputs/Stereo')
files={'pilot':Path('outputs/CameraPilot/pilot.rigs'),'control-36':out/'control-36.rigs',
       'tracked-0':out/'tracked-0.rigs','tracked-36':out/'tracked-36.rigs','fine':out/'fine/tracked-36.rigs',
       'wide':out/'wide/tracked-36.rigs','branch':out/'branch/tracked-36.rigs'}

def score(keys):
    spec=json.loads((out/'evaluation.json').read_text())
    result=dict(views=[],cameras=[c['name'] for c in spec['cameras']],frames=spec['times'])
    sums={k:np.zeros(12) for k in keys}
    luma=np.array([.2126,.7152,.0722],dtype='f4')
    for t,i in enumerate(spec['times']):
        for j,c in enumerate(spec['cameras']):
            name=f'{t}_{j}.png'
            ref=cv2.imread(str(out/'reference'/name))[:,:,::-1].astype('f4')
            a=np.load(Path('outputs/Detail/train')/f"{i}-{c['name']}.npy")[:,:,3].astype('f4')
            dilate=lambda x,r:cv2.dilate(x.astype('u1'),np.ones((2*r+1,)*2,'u1'))>0
            roi=dilate(a>.01,5)
            outside=~dilate(a>.01,3)
            solid=cv2.erode((a>.99).astype('u1'),np.ones((7,7),'u1'))>0
            gt=(ref@luma>220)&(a>.99)
            def detail(x):
                y=x@luma
                return (y-cv2.GaussianBlur(y,(7,7),1.25))[solid].astype('f8')
            x=detail(ref)
            view=dict(frame=t,source=253+i,cam=j)
            for k,acc in sums.items():
                rgb=cv2.imread(str(out/k/name))[:,:,::-1].astype('f4')
                assert rgb.shape==ref.shape and rgb.max()>30
                err=(ref-rgb)[roi].astype('f8')
                mask=rgb.max(2)>25
                bright=(rgb@luma)>220
                y=detail(rgb)
                extra=(mask&outside).sum()
                acc+=[(err**2).sum(),np.abs(err).sum(),err.size,(mask&(a>.5)).sum(),(mask|(a>.5)).sum(),
                      extra,(gt&dilate(bright,2)).sum(),gt.sum(),(x*x).sum(),(x*y).sum(),(y*y).sum(),(a>.5).sum()]
                view[k]=dict(psnr=float(10*np.log10(255**2/(err**2).mean())),mae=float(np.abs(err).mean()),spill=int(extra))
            result['views'].append(view)
    for k,v in sums.items():
        stats=dict(bytes=files[k].stat().st_size,psnr=10*np.log10(255**2*v[2]/v[0]),mae=v[1]/v[2],iou=v[3]/v[4],
                   spill=int(v[5]),recall=v[6]/v[7],detail=v[9]/np.sqrt(v[8]*v[10]),spill_ratio=v[5]/v[11],
                   wins=sum(r[k]['psnr']>r['pilot']['psnr'] for r in result['views']))
        print(k,stats,flush=True)
        result[k]=stats
    (out/'metrics.json').write_text(json.dumps(result,indent=2))
    return result

if __name__=='__main__':score(sys.argv[1:] or list(files))
