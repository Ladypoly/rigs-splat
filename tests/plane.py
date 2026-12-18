"""Background Blender regression fixture. Camera looks straight at a flat wall."""
import bpy
from pathlib import Path
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'research'))
import rig_capture as rig

scene=bpy.context.scene
cube=scene.objects['Cube']
cube.scale=(6,.1,6)
root=rig.build(scene,dict(name='Calibration',width=96,height=96,target=[0,0,0],
    radius=4.1,bounds_radius=4,horizontal_fov=65,rings=[dict(elevation=0,count=1)]))
old=(scene.frame_current,scene.camera,scene.render.engine,scene.render.image_settings.file_format)
rig.capture(scene,root,Path(sys.argv[-1]).resolve(),1,1,1)
assert old==(scene.frame_current,scene.camera,scene.render.engine,scene.render.image_settings.file_format)
rig.register()
rig.unregister()
