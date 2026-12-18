"""Score Balanced, Range and FOV against the full scans, split by distance and by position in the view."""
import csv,json,struct,sys,zlib
from collections import defaultdict
from pathlib import Path
import cv2,numpy as np
root=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(root/'tests'));sys.path.insert(0,str(root/'tools/gs_import'))
from steady_quality import gradient
out=root/'outputs/Priority'
scans={'Church':('DetailPC/Church-Refit.rigs',.24),'Haus':('Spatial/Haus-Spatial.rigs',1.),'Lioness':('Motion/scans/Lioness-Spatial.rigs',None)}
modes=('Balanced','Range','Fov')
views=[(j,f) for j in range(3) for f in (0,24,48)]

def points(path):
    """Positions and opacity of the middle level. Enough samples for a coarse depth map."""
    with path.open('rb') as f:
        n=struct.unpack('<4sII',f.read(12))[1];h=json.loads(f.read(n))
        base=12+n
        stride=4*(9+(h['rest']+1)//2);sizes=h['sizes'];cells=h['cells']
        starts=base+np.r_[0,np.cumsum(sizes)]
        assert starts[-1]==path.stat().st_size,(starts[-1],path.stat().st_size)
        rows=[]
        for i in range(cells):
            count=h['counts'][2*cells+i];block=1+cells+i
            if not count:continue
            f.seek(int(starts[block]))
            raw=np.frombuffer(zlib.decompress(f.read(sizes[block])),'u1').reshape(stride,count).T
            xyz=raw[:,:12].copy().view('<f4');alpha=raw[:,26:28].copy().view('<u2')
            # halfAt(d,13) in the shader is the opacity
            alpha=raw[:,26:28].copy().view('<f2')
            rows.append(np.c_[xyz,alpha.astype('f')])
    return np.concatenate(rows)

def depths():
    from quest_silk_reference import pose
    done={}
    for scene,(file,_) in scans.items():
        path=out/f'depth{scene}.npy'
        if not path.exists():
            p=points(root/'outputs'/file);p=p[p[:,3]>.3]
            maps=[]
            for j,f in views:
                eye,view=pose(scene,(0,5.4,13.6)[j]+f/72)
                u,v,d=(p[:,:3]-eye).dot(view.T).T
                ok=(d>.02)&(abs(u)<d)&(abs(v)<d)
                u,v,d=u[ok],v[ok],d[ok]
                x=((749*.5+412*u/d)//8).astype(int);y=((823*.5+412*v/d)//8).astype(int)
                ok=(x>=0)&(x<94)&(y>=0)&(y<103)
                key=(y*94+x)[ok];d=d[ok]
                order=np.lexsort((d,key));key,d=key[order],d[order]
                ids,first,count=np.unique(key,return_index=True,return_counts=True)
                tile=np.full(103*94,np.nan,'f');tile[ids]=d[first+(count*.2).astype(int)]
                tile=tile.reshape(103,94)
                for _ in range(30):
                    if not np.isnan(tile).any():break
                    hole=np.isnan(tile);tile[hole]=cv2.dilate(np.nan_to_num(tile,nan=0),np.ones((3,3)))[hole]
                    tile[tile==0]=np.nan
                tile=np.nan_to_num(tile,nan=1e3)
                maps.append(np.repeat(np.repeat(tile,8,0),8,1)[:824,:750])
            np.save(path,np.array(maps))
        done[scene]=np.load(path)
    return done

def kept(g,h,mask):
    return float(100*np.minimum(g[mask],h[mask]).sum()/g[mask].sum())

def images(folder=out,names=modes):
    depth=depths();result={}
    yy,xx=np.mgrid[:824,:750];radius=np.hypot((xx-374.5)/375,(yy-411.5)/412)
    for scene in scans:
        refs=[cv2.imread(str(root/f'outputs/QuestSilk/ref{scene}-{j}-{f}.png')) for j,f in views]
        grads=[gradient(r) for r in refs]
        masks=[g>12 for g in grads]
        cuts=np.percentile(np.concatenate([d[m] for d,m in zip(depth[scene],masks)]),[33.3,66.7])
        result[scene]={'depthCuts':cuts.tolist()}
        for mode in names:
            rows=[]
            for n,(j,f) in enumerate(views):
                shot=cv2.imread(str(folder/f'{scene}-{mode}-{j}-{f}.png'))
                assert shot.shape==refs[n].shape and shot.std()>5
                g,m,h,d=grads[n],masks[n],gradient(shot),depth[scene][n]
                part=lambda q:kept(g,h,m&q) if (m&q).sum()>400 else np.nan
                rows.append([kept(g,h,m),part(d<cuts[0]),part((d>=cuts[0])&(d<cuts[1])),part(d>=cuts[1]),part(radius<.4),part((radius>=.4)&(radius<.8)),part(radius>=.8),cv2.PSNR(refs[n],shot)])
            result[scene][mode]=dict(zip(['edge','near','middle','far','centre','ring','rim','psnr'],np.nanmean(rows,0).tolist()))
    return result

def close():
    from close_quality import score
    result={}
    for mode in modes:
        rows=np.array([score(cv2.imread(str(root/f'outputs/DetailPC/ref{i}.png')),cv2.imread(str(out/f'Close-{mode}-{i}.png'))) for i in range(6)])
        result[mode]=dict(edge=float(rows[:,2].mean()),ssim=float(rows[:,1].mean()),views=rows[:,2].tolist())
    return result

def tables():
    groups=defaultdict(list)
    for r in csv.DictReader((out/'views.csv').open()):groups[r['scene'],r['mode']].append(r)
    result={}
    for (scene,mode),rows in groups.items():
        result.setdefault(scene,{})[mode]={k:float(np.mean([float(r[k]) for r in rows])) for k in ('selected','drawn','refined','mid','close','original','metres','angle','layers')}
    if (out/'routes.csv').exists():
        groups=defaultdict(list)
        for r in csv.DictReader((out/'routes.csv').open()):groups[r['scene'],r['mode']].append(r)
        for (scene,mode),rows in groups.items():
            moving=[r for r in rows if int(r['frame'])>=0];paired=[r for r in rows if int(r['over5'])>=0]
            assert len(moving)==1800 and len(paired)==144
            assert all(50000<=int(r['target'])<=62500 and 0<int(r['selected'])<=62500 for r in rows)
            cpu=np.array([float(r['cpu']) for r in moving])
            result[scene][mode]['route']=dict(peak=max(int(r['selected']) for r in rows),mean=float(np.mean([int(r['selected']) for r in moving])),missing=float(np.mean([int(r['missing']) for r in moving])),
                interrupted=int(rows[-1]['interrupted'])-int(moving[0]['interrupted']),switches=int(rows[-1]['switches'])-int(moving[0]['switches']),megabytes=int(rows[-1]['bytes'])/1e6,
                cpuMean=float(cpu.mean()),cpu95=float(np.percentile(cpu,95)),over5=float(np.mean([int(r['over5']) for r in paired])),over20=float(np.mean([int(r['over20']) for r in paired])),mae=float(np.mean([float(r['mae']) for r in paired])))
    return result

if __name__=='__main__':
    scores,stats=images(),tables()
    for scene in scans:
        for mode in modes:scores[scene][mode].update(stats[scene][mode])
    scores['close']=close()
    (out/'results.json').write_text(json.dumps(scores,indent=2,allow_nan=False))
    (out/'results.js').write_text('window.priority='+json.dumps(scores,allow_nan=False)+';')
    print('close',scores['close'])
    for scene in scans:
        print(scene,'depth thirds',np.round(scores[scene]['depthCuts'],2))
        for mode in modes:print(f'  {mode:9}',{k:round(v,2) for k,v in scores[scene][mode].items() if not isinstance(v,dict)},scores[scene][mode].get('route',''))
