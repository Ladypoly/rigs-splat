"""Background Blender adapter for rigid animation. Captures one reference plus object tracks."""
import argparse
import json
from pathlib import Path
import sys
import bpy
import numpy as np
from mathutils import Matrix

sys.path.insert(0,str(Path(__file__).resolve().parent))
import rig_capture
from progress import report


def sample_tracks(scene,objects,first,count,unit):
    # Compare evaluated local vertices as well as transforms. Reject skin/morph motion.
    ref, local, parts = {}, {}, {}
    for i in range(count):
        scene.frame_set(first+i)
        graph=bpy.context.evaluated_depsgraph_get()
        for obj in objects:
            evaluated=obj.evaluated_get(graph)
            vertices=np.empty(3*len(evaluated.data.vertices),dtype=np.float32)
            evaluated.data.vertices.foreach_get('co',vertices)
            mat=evaluated.matrix_world.copy()
            mat.translation*=unit
            if i==0:
                local[obj]=vertices
                ref[obj]=mat.inverted()
                parts[obj]=[]
            if not np.array_equal(vertices,local[obj]) or evaluated.hide_render:
                raise ValueError(f'{obj.name} deforms or changes visibility at {first+i}')
            delta=mat@ref[obj] if i else Matrix.Identity(4)
            r=np.array(delta.to_3x3())
            if not np.allclose(r.T@r,np.eye(3),atol=2e-5) or np.linalg.det(r)<0:
                raise ValueError(f'{obj.name} has time-dependent scale, shear or reflection')
            parts[obj].append(np.array(delta))
    groups=[]
    for obj,poses in parts.items():
        # Merge pieces with the same motion (including children with different bind scales).
        match=next((k for k,g in enumerate(groups) if np.allclose(poses,g['matrices'],rtol=0,atol=2e-5)),None)
        if match is None:
            match=len(groups)
            groups.append(dict(id=match+1,names=[],matrices=np.asarray(poses).tolist()))
        groups[match]['names'].append(obj.name)
        obj.pass_index=match+1
    return groups


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('out',type=Path)
    parser.add_argument('--first',type=int)
    parser.add_argument('--count',type=int)
    parser.add_argument('--samples',type=int,default=24)
    parser.add_argument('--holdouts',action='store_true')
    parser.add_argument('--dashboard',action='store_true')
    args=parser.parse_args(sys.argv[sys.argv.index('--')+1:])
    if not bpy.app.background:
        raise RuntimeError('Run in a separate background process')
    scene=bpy.context.scene
    root,=[o for o in scene.objects if 'splat_config' in o]
    first=args.first if args.first is not None else scene.frame_start
    count=args.count if args.count is not None else scene.frame_end-first+1
    dest=args.out.resolve()
    dest.mkdir(parents=True,exist_ok=False)
    if count<1:
        raise ValueError('Expected at least one frame')
    objects=sorted([o for o in bpy.context.view_layer.objects if o.type=='MESH' and not o.hide_render],key=lambda o:o.name)
    if not objects:
        raise ValueError('No visible meshes')
    update=report if args.dashboard else lambda *args:None
    update('Sampling rigid motion',f'Checking {len(objects)} meshes at {count} times.')
    unit=scene.unit_settings.scale_length if scene.unit_settings.system!='NONE' else 1.
    groups=sample_tracks(scene,objects,first,count,unit)
    scene.frame_set(first)
    layer=bpy.context.view_layer
    layer.use_pass_object_index=True
    update('Capturing persistent geometry',f'{len(groups)} motion groups. Rendering the first frame with object IDs.')
    rig_capture.capture(scene,root,dest/'bind',first,1,args.samples)
    (dest/'tracks.json').write_text(json.dumps(dict(count=count,groups=groups)),encoding='utf8')
    update('Motion captured',f'{len(groups)} distinct rigid transforms sampled at {count} frames.')
    if args.holdouts:
        cfg=json.loads(root['splat_config'])
        cfg.update(name='Evaluation',rings=[dict(count=1,elevation=el,offset=az)
            for az,el in [(19,8),(-69,38),(137,-9)]])
        hold=rig_capture.build(scene,cfg)
        hold.matrix_world=root.matrix_world.copy()
        bpy.context.view_layer.update()
        def notify(stage,detail):
            update('Rendering validation views',stage+' from three new cameras excluded from fusion.')
        rig_capture.capture(scene,hold,dest/'heldout',first,count,max(args.samples,64),notify)
        update('Reference views ready','96 held-out Blender renders are ready for quality measurement.')


if __name__=='__main__':
    main()
