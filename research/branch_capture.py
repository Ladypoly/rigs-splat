"""Sample the original moving perch separately so its full extent keeps its detail."""
import bpy
import sys
import json
import numpy as np
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent))
import rig_capture
from tree_capture import FIRST,COUNT,PARTS,vertices,studio
from progress import report


def main(out):
    if not bpy.app.background:
        raise RuntimeError('Background Blender only')
    out.mkdir(exist_ok=False,parents=True)
    s=bpy.context.scene
    branch=s.objects['branch_01_GEO']
    for o in s.objects:
        if o.type not in ('ARMATURE','EMPTY') and o!=branch and not o.name.startswith(('moss_01','grass_01','tinyBranch')):
            o.hide_render=True
    studio(s)
    poses=[]
    for i in range(COUNT):
        s.frame_set(FIRST+i)
        poses.append(vertices(branch))
    p=np.asarray(poses)
    center=p.mean(1)
    a=p-center[:,None]
    u,_,vh=np.linalg.svd(a[0].T@a)
    rot=vh.transpose(0,2,1)@u.transpose(0,2,1)
    if np.any(np.linalg.det(rot)<0):
        raise ValueError('Non-rigid reflection')
    matrices=np.tile(np.eye(4),(COUNT,1,1))
    matrices[:,:3,:3]=rot
    matrices[:,:3,3]=center-rot@center[0]
    matrices[0]=np.eye(4)
    error=np.linalg.norm(a[0]@rot.transpose(0,2,1)-a,axis=2).max()
    track=dict(names=[branch.name],matrices=matrices.tolist(),max_fit_error=float(error),
               max_displacement=float(np.linalg.norm(p-p[0],axis=2).max()))
    (out/'branch.json').write_text(json.dumps(track))
    print('BRANCH FIT',error,track['max_displacement'],flush=True)
    s.frame_set(FIRST)
    cfg=json.loads(Path('research/rig.json').read_text())
    target=json.loads(Path('outputs/TreeDetail/train/rig.json').read_text())['target']
    for name,origin,radius in [('near',target,8.5),('wide',((p[0].min(0)+p[0].max(0))*.5).tolist(),20.0)]:
        report('Branch capture · '+name,'Rendering bark and foliage from 14 directions in the original coordinate system.')
        cfg.update(name='Branch '+name,target=origin,radius=radius*2.7,bounds_radius=radius,
                   width=704,height=704,horizontal_fov=49)
        root=rig_capture.build(s,cfg)
        rig_capture.capture(s,root,out/name,FIRST,1,32)
    for name in PARTS:
        s.objects[name].hide_render=False
    cfg.update(name='Creature and branch',target=target,radius=15.55,bounds_radius=6.0,
               width=512,height=512,rings=[dict(count=1,elevation=el,offset=az) for az,el in [(19,8),(-69,38),(137,-9)]])
    hold=rig_capture.build(s,cfg)
    for i in [0,COUNT//2,COUNT-1]:
        rig_capture.capture(s,hold,out/('reference'+str(i)),FIRST+i,1,48)


if __name__=='__main__':
    main(Path(sys.argv[sys.argv.index('--')+1]).resolve())
