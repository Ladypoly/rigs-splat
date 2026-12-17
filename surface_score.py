"""Score exported WebGL renders at 36 held-out cameras against studio Cycles references."""
import json
from pathlib import Path
import numpy as np
from PIL import Image,ImageFilter
from surface_model import ROOT,read
from surface_observe import channels
from reconstruct import srgb


def dilate(mask,r):
    return np.asarray(Image.fromarray(mask.astype('uint8')).filter(ImageFilter.MaxFilter(2*r+1)))>0


def main(output=ROOT,versions=('v2','fixed','v3'),detail=False,metrics_file='metrics.json',save_reference=True,references=None):
    info=read(ROOT/'info.json')
    dest=output/'reference'
    dest.mkdir(exist_ok=True)
    views=[]
    totals={k:np.zeros(12) for k in versions}
    regions={k:np.zeros((4,3)) for k in versions}
    for frame in info['test']:
        folder=(references or ROOT/'test')/str(frame)
        rig=read(folder/'rig.json')
        for j,c in enumerate(rig['cameras']):
            d=channels(folder/c['name']/'000000.exr')
            alpha=d['Combined.A'].clip(0,1)
            raw=np.stack([d['Combined.'+a] for a in 'RGB'],2)
            target=np.rint(srgb(raw/np.maximum(alpha[:,:,None],1e-6))*alpha[:,:,None]*255).astype('uint8')
            key=f'{frame}_{j}.png'
            if save_reference:
                Image.fromarray(target).save(dest/key)
            else:
                with Image.open(dest/key) as prior:
                    assert np.array_equal(target, np.asarray(prior)), key
            roi=dilate(alpha>.01,5)
            outside=~dilate(alpha>.01,3)
            luma=np.array([.2126,.7152,.0722])
            bright=(target@luma>220)&(alpha>.99)
            near=dilate(bright,2)
            entry=dict(frame=frame,view=j,highlights=int(bright.sum()))
            if detail:
                obj=d['Object Index.X']
                solid=alpha>.98
                parts=[solid&(obj>=1)&(obj<=8),solid&(obj==9),solid&(obj==0),solid&(obj==6)]
            for k,acc in totals.items():
                with Image.open(output/k/key) as im:
                    img=np.asarray(im.convert('RGB'),float)
                assert img.shape==target.shape and img.max()>25
                mask=img.max(2)>25
                extra=mask&outside
                shine=(img@luma>220)
                q=(img-target)[roi]
                data=[(q*q).sum(),np.abs(q).sum(),q.size,extra.sum(),mask.sum(),bright.sum(),shine.sum(),
                      (shine&near).sum(),(bright&dilate(shine,2)).sum(),((img-target)**2).sum(),img.size,
                      ((alpha>.99)&(~mask)).sum()]
                acc+=data
                if detail:
                    for ix,part in enumerate(parts):
                        e=(img-target)[part]
                        regions[k][ix]+=[(e*e).sum(),np.abs(e).sum(),e.size]
                entry[k]=dict(psnr=float(10*np.log10(255**2/(q*q).mean())),outside=int(extra.sum()),bright=int(shine.sum()))
            views.append(entry)
    result={'views':views}
    for k,v in totals.items():
        result[k]=dict(roi_psnr_db=10*np.log10(255**2*v[2]/v[0]),roi_mae_255=v[1]/v[2],outside_pixels=int(v[3]),
                       foreground_pixels=int(v[4]),outside_percent=100*v[3]/v[4],reference_bright=int(v[5]),
                       bright=int(v[6]),near_bright=int(v[7]),recovered_bright=int(v[8]),
                       full_psnr_db=10*np.log10(255**2*v[10]/v[9]),dark_inside=int(v[11]))
        if detail:
            result[k]['parts']={name:dict(psnr=10*np.log10(255**2*n/ss),mae=sa/n,pixels=int(n/3))
                                 for name,(ss,sa,n) in zip(['creature','bark','growth','eyes'],regions[k]) if n}
        print(k,result[k])
    (output/metrics_file).write_text(json.dumps(result,indent=2))


if __name__=='__main__':
    import sys
    if '--materials' in sys.argv:
        from material_study import VARIANTS
        main(Path('outputs/Detail'),['Adaptive','protected-32',*VARIANTS],True,'material-metrics.json',False)
    elif '--detail' in sys.argv:
        main(Path('outputs/Detail'),sys.argv[2:] or ['v4','initial','Adaptive'],True)
    else:
        main()
