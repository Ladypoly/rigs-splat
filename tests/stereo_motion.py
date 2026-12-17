"""Evaluation only. Measure decoded displacements against nearby moving Blender samples."""
import numpy as np
from pathlib import Path
import json
from scipy.spatial import cKDTree

folder=Path('outputs/Stereo')
meta=json.loads((folder/'checked.json').read_text())
times=json.loads((folder/'evaluation.json').read_text())['times']
geom=np.load('outputs/SurfaceStudy/geometry.npz')
support=np.load('outputs/SurfaceStudy/support.npz')
tri=geom['faces'][support['ids']]
bary=support['uv'].astype('f4')/255
points=np.stack([(p[tri]*bary[:,:,None]).sum(1) for p in geom['p'][times]])
samples={}
for k in meta:
    label=k.replace('/','-')
    samples[k]=(np.fromfile(folder/(label+'.xyz'),'<f4').reshape(6,-1,3),
                np.fromfile(folder/(label+'.ids'),'<u4').reshape(6,-1),[],[],[])
for i in range(5):
    tree=cKDTree(points[i])
    for key,(p,ids,errors,static,all_slots) in samples.items():
        dist,j=tree.query(p[i],workers=6)
        truth=points[i+1,j]-points[i,j]
        valid=dist<.075
        error=np.linalg.norm(p[i+1]-p[i]-truth,axis=1)
        all_slots.append(error[valid])
        # Pilot slots have no association guarantee. Measure raw slot motion only.
        same=valid&(ids[i+1]==ids[i])
        errors.append(error[same])
        static.append(np.linalg.norm(truth[same],axis=1))
result={}
for key,(p,ids,errors,static,all_slots) in samples.items():
    err=np.concatenate(errors)
    ref=np.concatenate(static)
    pool=np.concatenate(all_slots)
    result[key]=dict(nearby=len(pool),linked_nearby=len(err),median_m=float(np.median(err)),
                     p90_m=float(np.percentile(err,90)),static_median_m=float(np.median(ref)),
                     raw_slot_median_m=float(np.median(pool)),moving_over_10cm=int((ref>.1).sum()),
                     moving_median_m=float(np.median(err[ref>.1])),moving_static_median_m=float(np.median(ref[ref>.1])))
    print(key,result[key])
(folder/'motion.json').write_text(json.dumps(result,indent=2))

# Same-patch geometry check before vs after the color-based depth search.
# This includes patches on moss even though Blender's support mesh lacks particle geometry.
geometry={}
for group in ['','fine','wide','branch']:
    tracks=np.load(folder/group/'tracks.npz')
    hull=tracks['hull']
    refined=tracks['p']
    before=[];after=[]
    for i,mesh in enumerate(points):
        kd=cKDTree(mesh)
        before.extend(kd.query(hull[i],workers=6)[0])
        after.extend(kd.query(refined[i],workers=6)[0])
    geometry[group or 'original']=dict(hull_median_m=float(np.median(before)),
        refined_median_m=float(np.median(after)),hull_p90_m=float(np.percentile(before,90)),
        refined_p90_m=float(np.percentile(after,90)))
print('Approximate surface distances',geometry)
(folder/'geometry-check.json').write_text(json.dumps(geometry,indent=2))
