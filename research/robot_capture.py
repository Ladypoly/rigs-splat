"""Reap the Whirlwind test. Run in a factory-startup background Blender process."""
import argparse
import sys
import json
from pathlib import Path
import numpy as np
import bpy

sys.path.insert(0,str(Path(__file__).resolve().parent))
import rig_capture
from progress import report


def setup(folder):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    s=bpy.context.scene
    bpy.ops.import_scene.fbx(filepath=str(next((folder/'source').glob('*.fbx'))),use_image_search=False)
    obj,=[o for o in s.objects if o.type=='MESH']
    action=obj.parent.animation_data.action
    s.frame_start,s.frame_end=map(int,action.frame_range)
    s.frame_set(s.frame_start)
    s.world=bpy.data.worlds.new('Studio sky')
    s.world.use_nodes=True
    sky=s.world.node_tree.nodes.get('Background')
    sky.inputs[0].default_value=(.78,.87,1,1)
    sky.inputs[1].default_value=.85
    s.cycles.max_bounces=1
    s.cycles.use_adaptive_sampling=False
    for angle,power in [((.65,.45,-.5),2.7),((-1,-.35,.2),2.4)]:
        bpy.ops.object.light_add(type='SUN',rotation=angle)
        bpy.context.object.data.energy=power
        bpy.context.object.data.angle=.3
    for mat in obj.data.materials:
        mat.use_nodes=True
        nodes=mat.node_tree.nodes
        links=mat.node_tree.links
        nodes.clear()
        out=nodes.new('ShaderNodeOutputMaterial')
        shader=nodes.new('ShaderNodeBsdfPrincipled')
        shader.location=(-300,0)
        links.new(shader.outputs[0],out.inputs[0])
        def link(suffix,slot,row,data=False):
            path=folder/'textures'/(mat.name+'_'+suffix+'.png')
            if not path.exists():
                return None
            tex=nodes.new('ShaderNodeTexImage')
            tex.location=(-670,row*-320)
            tex.image=bpy.data.images.load(str(path),check_existing=False)
            if data:
                tex.image.colorspace_settings.name='Non-Color'
            links.new(tex.outputs['Color'],shader.inputs[slot])
            return tex
        if mat.name=='Hologram':
            tex=link('AlbedoTransparency','Base Color',0)
            links.new(tex.outputs['Alpha'],shader.inputs['Alpha'])
            links.new(tex.outputs[0],shader.inputs['Emission Color'])
            shader.inputs['Emission Strength'].default_value=1.5
        else:
            assert link('Base_Color','Base Color',0)
            link('Roughness','Roughness',1,True)
            link('Metallic','Metallic',2,True)
            if link('Emissive','Emission Color',3):
                shader.inputs['Emission Strength'].default_value=1.7
    for img in list(bpy.data.images):
        if not img.users and img.source=='FILE':
            bpy.data.images.remove(img)
    obj.parent.hide_set(True)
    return s,obj


def segment(obj):
    mesh=obj.data
    weights=np.zeros((len(mesh.vertices),len(obj.vertex_groups)),np.float32)
    for v in mesh.vertices:
        for g in v.groups:
            weights[v.index,g.group]=g.weight
    total=weights.sum(1,keepdims=True)
    if np.any(total<=0):
        raise ValueError('Unweighted vertices')
    weights/=total
    # Assign each face by its mean skin weights. Divide blended seams into weight bands.
    corners=np.empty(len(mesh.loops),dtype=np.int32)
    mesh.loops.foreach_get('vertex_index',corners)
    starts=np.empty(len(mesh.polygons),dtype=np.int32)
    mesh.polygons.foreach_get('loop_start',starts)
    sizes=np.diff(np.r_[starts,len(corners)])
    avg=np.add.reduceat(weights[corners],starts,axis=0)/sizes[:,None]
    top=np.argsort(avg,axis=1)[:,-2:]
    w=avg[np.arange(len(avg)),top[:,0]]
    keys=np.column_stack([top[:,1],np.where(w<.12,-1,top[:,0]),np.where(w<.12,0,np.rint(4*w))]).astype(int)
    # Group numerically tiny transition strips with their primary bone.
    unique,index,n=np.unique(keys,axis=0,return_inverse=True,return_counts=True)
    mask=n[index]<30
    keys[mask,1:]=[-1,0]
    unique,index=np.unique(keys,axis=0,return_inverse=True)
    groups=[]
    for i,(main,other,band) in enumerate(unique):
        vs=corners[np.repeat(index==i,sizes)]
        names=[obj.vertex_groups[main].name]
        if other>=0:
            names.append(obj.vertex_groups[other].name)
        groups.append(dict(id=i+1,names=names,vertices=np.unique(vs),matrices=[],max_error=0.,sse=0.))
    return groups,index


def fit(scene,obj,groups):
    for frame in range(scene.frame_start,scene.frame_end+1):
        scene.frame_set(frame)
        ev=obj.evaluated_get(bpy.context.evaluated_depsgraph_get())
        coords=np.empty(len(obj.data.vertices)*3,np.float32)
        ev.data.vertices.foreach_get('co',coords)
        m=np.array(ev.matrix_world)
        p=coords.reshape(-1,3)@m[:3,:3].T+m[:3,3]
        if frame==scene.frame_start:
            ref=p.copy()
        for g in groups:
            a,b=ref[g['vertices']],p[g['vertices']]
            center,target=a.mean(0),b.mean(0)
            u,_,vt=np.linalg.svd((a-center).T@(b-target))
            r=vt.T@u.T
            if np.linalg.det(r)<0:
                vt[-1]*=-1
                r=vt.T@u.T
            mat=np.eye(4)
            if frame!=scene.frame_start:
                mat[:3,:3]=r
                mat[:3,3]=target-r@center
            g['matrices'].append(mat.tolist())
            err=((a@r.T+mat[:3,3]-b)**2).sum(1)
            g['sse']+=float(err.sum())
            g['max_error']=max(g['max_error'],float(err.max()**.5))
        if frame%32==0:
            report('Fitting robot motion',f'Frame {frame} of {scene.frame_end}. Checking {len(groups)} surface regions.')
    for g in groups:
        g['vertex_count']=len(g.pop('vertices'))
    scene.frame_set(scene.frame_start)


def mark_faces(obj,index):
    # Use material-index pass for a single skinned mesh. Keep shading graphs intact.
    mesh=obj.data
    orig=list(mesh.materials)
    matids=np.empty(len(index),np.int32)
    mesh.polygons.foreach_get('material_index',matids)
    pairs,slots=np.unique(np.column_stack([index,matids]),axis=0,return_inverse=True)
    mesh.materials.clear()
    for group,mat in pairs:
        m=orig[mat].copy()
        m.pass_index=int(group)+1
        mesh.materials.append(m)
    mesh.polygons.foreach_set('material_index',slots.astype(np.int32))
    mesh.update()
    bpy.context.view_layer.use_pass_material_index=True


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('folder',type=Path)
    parser.add_argument('out',type=Path)
    parser.add_argument('--size',type=int,default=384)
    parser.add_argument('--samples',type=int,default=4)
    parser.add_argument('--count',type=int)
    parser.add_argument('--optix',action='store_true')
    args=parser.parse_args(sys.argv[sys.argv.index('--')+1:])
    if not bpy.app.background:
        raise RuntimeError('Use background Blender')
    dest=args.out.resolve()
    dest.mkdir(parents=True,exist_ok=False)
    s,o=setup(args.folder.resolve())
    if args.optix:
        prefs=bpy.context.preferences.addons['cycles'].preferences
        prefs.compute_device_type='OPTIX'
        prefs.refresh_devices()
        for dev in prefs.devices:
            dev.use=dev.type=='OPTIX'
        s.cycles.device='GPU'
    groups,index=segment(o)
    fit(s,o,groups)
    count=s.frame_end-s.frame_start+1
    print('GROUPS',len(groups),'RMS',np.sqrt(sum(g['sse'] for g in groups)/(count*sum(g['vertex_count'] for g in groups))),flush=True)
    (dest/'tracks.json').write_text(json.dumps(dict(count=count,groups=groups)),encoding='utf8')
    cfg=json.loads(Path('research/rig.json').read_text())
    cfg.update(name='Whirlwind',target=[0,-4,4],radius=20,bounds_radius=8.3,width=args.size,height=args.size,horizontal_fov=49)
    root=rig_capture.build(s,cfg)
    s.camera=sorted(root.children,key=lambda c:c['splat_index'])[6]
    s.render.resolution_x=s.render.resolution_y=args.size
    s.render.engine='CYCLES'
    s.cycles.samples=24
    for area in bpy.context.screen.areas:
        if area.type=='VIEW_3D':
            view=area.spaces.active
            view.region_3d.view_distance=14
            view.region_3d.view_location=(0,-3,3.8)
            view.shading.color_type='TEXTURE'
            view.overlay.show_extras=False
    bpy.ops.wm.save_as_mainfile(filepath=str(dest/'Whirlwind.blend'),copy=True)
    mark_faces(o,index)
    n=args.count or count
    def status(stage,detail):
        report('Robot • '+stage,detail)
    rig_capture.capture(s,root,dest/'train',s.frame_start,n,args.samples,status)
    cfg.update(name='Validation',rings=[dict(count=1,elevation=el,offset=az) for az,el in [(19,8),(-69,38),(137,-9)]])
    hold=rig_capture.build(s,cfg)
    def ref(stage,detail):
        report('Robot validation • '+stage,'Three withheld cameras for measuring quality.')
    rig_capture.capture(s,hold,dest/'heldout',s.frame_start,n,args.samples*2,ref)


if __name__=='__main__':
    main()
