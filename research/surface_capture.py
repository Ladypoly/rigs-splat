"""Background-only capture of the combined creature and perch. Source stays untouched."""
import json,sys
from pathlib import Path
import bpy
import numpy as np
from mathutils import Vector
sys.path.insert(0,str(Path(__file__).resolve().parent))
import rig_capture
from tree_capture import FIRST,COUNT,PARTS,studio,vertices
from progress import report

NAMES=list(PARTS)+['branch_01_GEO']
TRAIN=[0,12,25,37,54,70]
TEST=[1,6,13,19,26,32,36,43,50,56,63,71]


def geometry(s,root,objects):
    faces=[]
    regions=[]
    fixed=[]
    centers=[]
    for i in range(COUNT):
        s.frame_set(FIRST+i)
        current=[]
        for oid,o in enumerate(objects,1):
            v=vertices(o)
            mesh=o.evaluated_get(bpy.context.evaluated_depsgraph_get()).data
            indices=np.empty(len(mesh.loops),'i4')
            mesh.loops.foreach_get('vertex_index',indices)
            if not i:
                a=np.empty(3*len(mesh.loop_triangles),'i4')
                mesh.loop_triangles.foreach_get('vertices',a)
                faces.append(a.reshape(-1,3)+sum(map(len,current)))
                regions.append(np.full(len(a)//3,oid,'u1'))
                fixed.append((len(v),indices))
            if len(v)!=fixed[oid-1][0] or not np.array_equal(indices,fixed[oid-1][1]):
                raise RuntimeError('Topology changed on '+o.name)
            current.append(v)
        centers.append(np.concatenate(current).astype('f4'))
    np.savez(root/'geometry.npz',p=np.array(centers),faces=np.concatenate(faces),regions=np.concatenate(regions))


def setup():
    assert bpy.app.background
    s=bpy.context.scene
    objs=[s.objects[name] for name in NAMES]
    for o in s.objects:
        if o.name not in NAMES and o.type not in ('ARMATURE','EMPTY') and not o.name.startswith(('moss_01','grass_01','tinyBranch')):
            o.hide_render=True
    for i,o in enumerate(objs,1):
        o.pass_index=i
        for mod in o.modifiers:
            if mod.type=='SUBSURF':
                mod.show_viewport=mod.show_render=False
            if mod.type=='MULTIRES':
                mod.render_levels=mod.levels
    studio(s)
    return s,objs


def main(root):
    root.mkdir(exist_ok=True,parents=True)
    s,objs=setup()
    lights=[dict(direction=list((o.rotation_euler.to_matrix()@Vector((0,0,1))).normalized()),
                 energy=o.data.energy,angle=o.data.angle) for o in s.objects if o.type=='LIGHT' and not o.hide_render]
    info=dict(lights=lights,objects=NAMES,train=TRAIN,test=TEST,first=FIRST,frames=COUNT,fps=24)
    (root/'info.json').write_text(json.dumps(info,indent=2))
    report('Checking surface correspondence','Checking vertex and face identity across 72 poses of the original meshes.')
    if not (root/'geometry.npz').exists():
        geometry(s,root,objs)
    layer=bpy.context.view_layer
    layer.use_pass_object_index=True
    layer.use_pass_glossy_direct=True
    layer.use_pass_glossy_indirect=True
    layer.use_pass_glossy_color=True
    cfg=json.loads(Path('research/rig.json').read_text())
    target=json.loads(Path('outputs/TreeDetail/train/rig.json').read_text())['target']
    def shoot(key,indices,samples,size,radius,focus,rings):
        cfg.update(name=key,target=focus,radius=radius,bounds_radius=radius*.9,width=size,height=size,horizontal_fov=49,rings=rings)
        rig=rig_capture.build(s,cfg)
        n=sum(r['count'] for r in rings)
        for k,i in enumerate(indices):
            dest=root/key/str(i)
            if (dest/'complete').is_file():
                continue
            report('Cycles · '+key,f'Pose {k+1} of {len(indices)} at frame {FIRST+i} · {n} views at {size} pixels and {samples} samples per pixel.')
            rig_capture.capture(s,rig,dest,FIRST+i,1,samples)
    shoot('train',TRAIN,256,896,15.55,target,[dict(count=k,elevation=e,offset=a) for k,e,a in
          [(10,4,0),(8,34,11),(8,-32,23),(3,68,31),(3,-68,12)]])
    wide=json.loads(Path('outputs/Perch/wide/rig.json').read_text())
    shoot('wide',[0],192,896,54,wide['target'],json.loads(Path('research/rig.json').read_text())['rings'])
    layer.use_pass_glossy_direct=layer.use_pass_glossy_indirect=layer.use_pass_glossy_color=False
    shoot('test',TEST,512,576,15.55,target,[dict(count=1,elevation=el,offset=az) for az,el in [(19,8),(-69,38),(137,-9)]])
    (root/'complete').write_text('ok')
    report('Appearance capture ready','206 training renders and 36 withheld images complete. Checking view-dependent color and surface support.')


if __name__=='__main__':
    main(Path(sys.argv[sys.argv.index('--')+1]).resolve())
