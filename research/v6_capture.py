"""Blender background. Keep all test poses and cameras separate from fitting."""
import sys,math,json
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent))
from surface_capture import setup,TRAIN,TEST,FIRST,rig_capture,bpy,report
s,_=setup()
bpy.context.view_layer.use_pass_object_index=True
cfg=json.loads(Path('research/rig.json').read_text())
target=json.loads(Path('outputs/SurfaceStudy/test/1/rig.json').read_text())['target']
for key,indices,zoom,size,spp,rings in [
    ('train',TRAIN,3,832,256,[(6,6,4),(4,36,17),(4,-28,34)]),
    ('close',TEST,4,576,512,[(1,8,19),(1,38,-69),(1,-9,137)]),
    ('mid',TEST,2,576,512,[(1,8,19),(1,38,-69),(1,-9,137)])]:
    cfg.update(name=key,target=target,radius=15.55,bounds_radius=13.995,width=size,height=size,
        horizontal_fov=math.degrees(2*math.atan(math.tan(math.radians(24.5))/zoom)),
        rings=[dict(count=k,elevation=e,offset=a) for k,e,a in rings])
    rig=rig_capture.build(s,cfg)
    for k,i in enumerate(indices):
        dest=Path('outputs/V6').resolve()/key/str(i)
        if (dest/'complete').is_file():continue
        report('RIGS v6 | Cycles '+key,f'Pose {k+1}/{len(indices)} at {zoom}× focal length, {size}px and {spp} samples. Planning a shared stereo budget for Quest 2 and newer.')
        rig_capture.capture(s,rig,dest,FIRST+i,1,spp)
