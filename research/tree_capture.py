"""Background Blender benchmark for the supplied tree creature. Never saves the scene."""
from pathlib import Path
import sys
import json
import numpy as np
import bpy
sys.path.insert(0,str(Path(__file__).resolve().parent))
import rig_capture
from progress import report

FIRST, COUNT = 253, 72
POSES = [0, 27, 55]
PARTS = {'Body.001':96,'Claws.001':20,'FaceDetails.001':8,'Gums.001':4,
         'InnerEye.001':2,'OuterEye.000':2,'eyelid':4,'headDetails.000':20}


def vertices(o):
    e=o.evaluated_get(bpy.context.evaluated_depsgraph_get())
    a=np.empty(3*len(e.data.vertices),'f4')
    e.data.vertices.foreach_get('co',a)
    m=np.asarray(e.matrix_world,dtype=float)
    return a.reshape(-1,3)@m[:3,:3].T+m[:3,3]


def segment(o,samples,groups):
    mesh=o.data
    corners=np.empty(len(mesh.loops),'i4')
    mesh.loops.foreach_get('vertex_index',corners)
    starts=np.empty(len(mesh.polygons),'i4')
    mesh.polygons.foreach_get('loop_start',starts)
    sizes=np.diff(np.r_[starts,len(corners)])
    # Partition by rest position and by displacement over the action.
    feats=np.hstack([samples[0]]+[(p-samples[0])*1.5 for p in samples[::12][1:]])
    centers=np.add.reduceat(feats[corners],starts,axis=0)/sizes[:,None]
    labels=np.empty(len(starts),'i4')
    original=mesh.materials[0]
    assert len(mesh.materials)==1
    mesh.materials.clear()
    def split(faces,k):
        if k>1:
            axis=np.argmax(np.ptp(centers[faces],axis=0))
            ordered=faces[np.argsort(centers[faces,axis])]
            cut=len(faces)*(k//2)//k
            split(ordered[:cut],k//2)
            split(ordered[cut:],k-k//2)
            return
        oid=len(groups)+1
        mask=np.zeros(len(labels),bool)
        mask[faces]=True
        indices=np.unique(corners[np.repeat(mask,sizes)])
        a=samples[0,indices]
        b=samples[:,indices]
        ca=a.mean(0)
        cb=b.mean(1)
        u,_,vh=np.linalg.svd((a-ca).T@(b-cb[:,None]))
        rot=vh.transpose(0,2,1)@u.transpose(0,2,1)
        vh[np.linalg.det(rot)<0,-1]*=-1
        rot=vh.transpose(0,2,1)@u.transpose(0,2,1)
        mats=np.tile(np.eye(4),(COUNT,1,1))
        mats[:,:3,:3]=rot
        mats[:,:3,3]=cb-rot@ca
        mats[0]=np.eye(4)
        err=(a-ca)@rot.transpose(0,2,1)+cb[:,None]-b
        groups.append(dict(id=oid,names=[o.name],matrices=mats.tolist(),rms=float(np.mean((err**2).sum(2))**.5)))
        labels[faces]=len(mesh.materials)
        mat=original.copy()
        mat.pass_index=oid
        mesh.materials.append(mat)
    split(np.arange(len(labels)),PARTS[o.name])
    mesh.polygons.foreach_set('material_index',labels)
    mesh.update()


def studio(s):
    s.timeline_markers.clear()
    s.render.engine='CYCLES'
    prefs=bpy.context.preferences.addons['cycles'].preferences
    prefs.compute_device_type='OPTIX'
    prefs.refresh_devices()
    for dev in prefs.devices:
        dev.use=dev.type=='OPTIX'
    if any(d.use for d in prefs.devices):
        s.cycles.device='GPU'
    s.cycles.max_bounces=2
    s.cycles.use_adaptive_sampling=False
    s.world=bpy.data.worlds.new('Rig lighting')
    s.world.use_nodes=True
    sky=s.world.node_tree.nodes.get('Background')
    sky.inputs[0].default_value=(.82,.9,1,1)
    sky.inputs[1].default_value=.8
    for angle,power in [((.65,.45,-.5),2.7),((-1,-.35,.2),2.4)]:
        light=bpy.data.lights.new('Rig sun','SUN')
        light.energy=power
        light.angle=.3
        sun=bpy.data.objects.new('Rig sun',light)
        s.collection.objects.link(sun)
        sun.rotation_euler=angle


def main(out):
    if not bpy.app.background:
        raise RuntimeError('Background Blender only')
    out.mkdir(parents=True,exist_ok=False)
    s=bpy.context.scene
    objs=[s.objects[n] for n in PARTS]
    for o in s.objects:
        if o.type not in ('ARMATURE','EMPTY') and o.name not in PARTS:
            o.hide_render=True
    for o in objs:
        for mod in o.modifiers:
            if mod.type=='SUBSURF':
                mod.show_viewport=mod.show_render=False
    studio(s)
    poses={o:[] for o in objs}
    for i in range(COUNT):
        if i%12==0:
            report('Fitting tree creature motion',f'Sampling eight deforming meshes, pose {i+1} of {COUNT}.')
        s.frame_set(FIRST+i)
        for o in objs:
            p=vertices(o)
            assert len(p)==len(o.data.vertices) and np.isfinite(p).all()
            poses[o].append(p)
    low=np.min([np.min(a,axis=(0,1)) for a in poses.values()],axis=0)
    high=np.max([np.max(a,axis=(0,1)) for a in poses.values()],axis=0)
    center=(low+high)*.5
    radius=max(np.linalg.norm(np.asarray(a)-center,axis=2).max() for a in poses.values())
    print('BOUNDS',center,radius,flush=True)
    groups=[]
    for o in objs:
        segment(o,np.array(poses[o]),groups)
    (out/'tracks.json').write_text(json.dumps(dict(count=COUNT,groups=groups)))
    cfg=json.loads(Path('research/rig.json').read_text())
    cfg.update(name='Tree creature',target=center.tolist(),radius=float(radius*2.7),bounds_radius=float(radius*1.02),width=576,height=576,horizontal_fov=49)
    root=rig_capture.build(s,cfg)
    bpy.context.view_layer.use_pass_object_index=False
    bpy.context.view_layer.use_pass_material_index=True
    for i in POSES:
        report('Capturing tree creature',f'14 training cameras at source frame {FIRST+i}.')
        tmp=out/f'pose{i}'
        rig_capture.capture(s,root,tmp,FIRST+i,1,96)
        train=out/'train'
        info=json.loads((tmp/'rig.json').read_text())
        for c in info['cameras']:
            target=train/c['name']
            target.mkdir(parents=True,exist_ok=True)
            (tmp/c['name']/'000000.exr').rename(target/f'{i:06d}.exr')
        info.update(count=COUNT,first=FIRST,pose_frames=POSES)
        (train/'rig.json').write_text(json.dumps(info))
    cfg.update(width=384,height=384,rings=[dict(count=1,elevation=el,offset=az) for az,el in [(19,8),(-69,38),(137,-9)]])
    hold=rig_capture.build(s,cfg)
    def notify(stage,detail):
        report('Tree creature · held-out cameras',stage+' · Three Cycles reference views per pose.')
    rig_capture.capture(s,hold,out/'heldout',FIRST,COUNT,48,notify)
    print('TREE COMPLETE',flush=True)


if __name__=='__main__':
    main(Path(sys.argv[sys.argv.index('--')+1]).resolve())
