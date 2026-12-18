"""Run in factory background Blender. Evaluate centers against original evaluated triangles."""
import sys,json
import numpy as np
from pathlib import Path
from mathutils.bvhtree import BVHTree
sys.path.insert(0,str(Path(__file__).resolve().parent))
from surface_codec import decode_positions
from surface_model import ROOT,read,Model,interp
from rigs import Reader
from progress import report


def stats(d):
    return dict(n=len(d),median_mm=float(np.median(d)*1000),p95_mm=float(np.percentile(d,95)*1000),
                max_mm=float(d.max()*1000),over_1cm=int((d>.01).sum()),over_5cm=int((d>.05).sum()))


def main():
    m=Model()
    fit=np.load(ROOT/'budget.npz')
    faces=m.f[fit['face']]
    bary=fit['uv'].astype('f4')/255
    frames=read(ROOT/'info.json')['test']
    old=Reader('outputs/Progressive/Perch.rigs')
    errors=[]
    bounds=[]
    per=[]
    for i,xyz in zip(frames,decode_positions(ROOT/'Perch-200k.rigs',frames)):
        report('Checking floaters',f'Measuring splat centers against the animated mesh at frame {253+i}.')
        # Distance to the assigned point is a conservative upper bound on nearest surface distance.
        surface=interp(m.p[i],faces,bary)
        bound=np.linalg.norm(surface-xyz,axis=1)
        tree=BVHTree.FromPolygons(m.p[i].tolist(),m.f.tolist(),all_triangles=True)
        pos=old.frame(i)[:,:3]
        err=np.array([tree.find_nearest(v)[3] for v in pos.tolist()])
        errors.append(err)
        bounds.append(bound)
        per.append(dict(frame=253+i,v2=stats(err),hq_bound=stats(bound)))
    result=dict(v2=stats(np.concatenate(errors)),hq_bound=stats(np.concatenate(bounds)),poses=per)
    (ROOT/'distances.json').write_text(json.dumps(result,indent=2))
    print(result['v2'],result['hq_bound'])


if __name__=='__main__':
    main()
