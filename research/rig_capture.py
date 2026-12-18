"""Install as a single Blender add-on, or use from a background Blender process."""
bl_info = {"name":"Splat Capture", "author":"Splat Capture", "version":(1,0,0),
           "blender":(5, 0, 0), "category":"Camera", "location":"3D View > Sidebar > Splats"}

import argparse
import json
import math
from pathlib import Path
import sys
import bpy
from mathutils import Vector, Matrix


def build(scene, config):
    center = Vector(config['target'])
    radius = config['radius']
    w, h = config['width'], config['height']
    fov = math.radians(config['horizontal_fov'])
    if not (radius > 0 and 4 <= w <= 16384 and 4 <= h <= 16384 and 0.02 < fov < 3):
        raise ValueError('Check radius, dimensions and horizontal FOV')
    if not config['rings'] or any(r['count'] < 1 or abs(r['elevation']) >= 90 for r in config['rings']):
        raise ValueError('Specify rings with positive counts and -90 < elevation < 90')
    if not 0 < config['bounds_radius'] < radius:
        raise ValueError('Keep the capture sphere inside the cameras')
    col = bpy.data.collections.new('Splat Capture • ' + config['name'])
    scene.collection.children.link(col)
    root = bpy.data.objects.new('Splat origin', None)
    root.empty_display_size = 0.2
    root.location = center
    root['splat_config'] = json.dumps(config)
    col.objects.link(root)
    lens = bpy.data.cameras.new('Splat pinhole')
    lens.sensor_fit = 'HORIZONTAL'
    lens.lens = lens.sensor_width / (2 * math.tan(fov / 2))
    lens.display_size = radius * 0.045
    lens.clip_start, lens.clip_end = radius * 0.001, radius * 10
    i = 0
    for ring in config['rings']:
        el = math.radians(ring['elevation'])
        for j in range(ring['count']):
            az = math.radians(ring.get('offset',0) + j * 360 / ring['count'])
            direction = Vector((math.sin(az)*math.cos(el), -math.cos(az)*math.cos(el), math.sin(el)))
            cam = bpy.data.objects.new(f'cam-{i:03d}', lens)
            cam['splat_index'] = i
            col.objects.link(cam)
            cam.parent = root
            cam.location = direction * radius
            cam.rotation_euler = (-direction).to_track_quat('-Z','Y').to_euler()
            i += 1
    bpy.context.view_layer.update()
    return root


def describe(scene, root, cams):
    cfg = json.loads(root['splat_config'])
    w,h = cfg['width'],cfg['height']
    unit = scene.unit_settings.scale_length if scene.unit_settings.system != 'NONE' else 1.0
    views = []
    for cam in cams:
        data = cam.data
        if data.type != 'PERSP' or data.sensor_fit != 'HORIZONTAL' or data.shift_x or data.shift_y or data.dof.use_dof:
            raise ValueError('Use centered perspective cameras, horizontal fit, no DOF')
        fx = w * data.lens / data.sensor_width
        mat = cam.matrix_world.copy()
        mat.translation *= unit
        mat = mat.normalized()
        if not mat.to_3x3().is_orthogonal or mat.to_3x3().determinant() < 0:
            raise ValueError('Use rigid camera transforms')
        cv = Matrix.Diagonal((1,-1,-1,1)) @ mat.inverted()
        views.append(dict(name="cam-%03d"%cam['splat_index'], fx=fx, fy=fx, cx=w/2, cy=h/2,
                          c2w=[list(row) for row in mat], qvec=list(cv.to_quaternion()), tvec=list(cv.translation)))
    return dict(schema='splat-rig/1', convention='RH Z-up metres, Blender c2w rows, COLMAP w2c wxyz',
                width=w, height=h, fps=scene.render.fps/scene.render.fps_base, meters_per_unit=unit,
                target=list(root.matrix_world.translation*unit), bounds_radius=cfg['bounds_radius']*unit,
                depth='axial Z in scene units', cameras=views)


def capture(scene, root, dest, first, count, samples, on_progress=None):
    if count < 1 or samples < 1:
        raise ValueError('Choose a positive frame count and sample count')
    if dest.exists() and any(dest.iterdir()):
        raise FileExistsError('Use an empty output folder per take')
    cams = sorted((c for c in root.children if 'splat_index' in c), key=lambda c:c['splat_index'])
    if not cams or len(set(c['splat_index'] for c in cams)) != len(cams):
        raise ValueError('Missing rig or duplicate camera IDs')
    dest.mkdir(exist_ok=True,parents=True)
    r = scene.render
    old_camera, old_frame, sub = scene.camera, scene.frame_current, scene.frame_subframe
    saved = []
    def set_props(obj, **vals):
        for key,value in vals.items():
            saved.append((obj,key,getattr(obj,key)))
            setattr(obj,key,value)
    try:
        scene.frame_set(first)
        info = describe(scene,root,cams)
        info.update(first=first, count=count)
        set_props(r, engine='CYCLES', resolution_x=info['width'],resolution_y=info['height'],
                  resolution_percentage=100, pixel_aspect_x=1, pixel_aspect_y=1,
                  use_border=False, use_motion_blur=False, use_multiview=False,
                  use_compositing=False, use_sequencer=False, film_transparent=True,
                  use_file_extension=True, filepath='', use_persistent_data=True)
        img = r.image_settings
        # Switching media type can reset format, bit depth and colour channels.
        for key in ('color_mode','color_depth','file_format'):
            saved.append((img,key,getattr(img,key)))
        if hasattr(img,'media_type'):
            set_props(img, media_type='MULTI_LAYER_IMAGE')
        img.file_format = 'OPEN_EXR_MULTILAYER'
        img.color_depth = '32'
        set_props(img, exr_codec='ZIP')
        layer = bpy.context.view_layer
        set_props(layer, use_pass_z=True, use_pass_normal=True)
        set_props(scene.cycles, samples=samples, use_denoising=False, use_animated_seed=False)
        info['layer'] = layer.name
        (dest/'rig.json').write_text(json.dumps(info,indent=2),encoding='utf8')
        for n in range(count):
            if on_progress:
                on_progress(f'Capturing frame {n+1} of {count}',f'{len(cams)} views per frame in {dest.name}')
            scene.frame_set(first+n)
            now = describe(scene,root,cams)
            if any(info[k] != now[k] for k in now):
                raise ValueError('Rig changed during the take. Use fixed cameras for this profile.')
            for cam,view in zip(cams,info['cameras']):
                scene.camera = cam
                file = dest/view['name']/f'{n:06d}.exr'
                file.parent.mkdir(exist_ok=True)
                r.filepath = str(file)
                bpy.ops.render.render(write_still=True, layer=layer.name)
                if scene.camera != cam or not file.is_file():
                    raise RuntimeError(f'Check camera bindings and file output for {file}')
        (dest/'complete').write_text(str(count))
        if on_progress:
            on_progress('Capture finished',f'{count*len(cams)} views written to {dest.name}. Ready for reconstruction.')
    finally:
        for obj,key,value in reversed(saved):
            setattr(obj,key,value)
        scene.frame_set(old_frame,subframe=sub)
        scene.camera = old_camera


class SPLAT_OT_add(bpy.types.Operator):
    bl_idname = 'splat.add_rig'
    bl_label = 'Import camera rig'
    bl_options = {'REGISTER','UNDO'}
    filepath: bpy.props.StringProperty(subtype='FILE_PATH')
    def invoke(self,context,event):
        context.window_manager.fileselect_add(self)
        return {'RUNNING_MODAL'}
    def execute(self,context):
        root = build(context.scene,json.loads(Path(self.filepath).read_text('utf8')))
        bpy.ops.object.select_all(action='DESELECT')
        root.select_set(True)
        context.view_layer.objects.active = root
        return {'FINISHED'}


class SPLAT_OT_shoot(bpy.types.Operator):
    bl_idname = 'splat.shoot'
    bl_label = 'Capture selected rig to folder'
    directory: bpy.props.StringProperty(subtype='DIR_PATH')
    samples: bpy.props.IntProperty(default=4,min=1)
    def invoke(self,context,event):
        context.window_manager.fileselect_add(self)
        return {'RUNNING_MODAL'}
    def execute(self,context):
        scene = context.scene
        capture(scene,context.active_object,Path(bpy.path.abspath(self.directory)),
                scene.frame_start,scene.frame_end-scene.frame_start+1,self.samples)
        return {'FINISHED'}


class SPLAT_PT_panel(bpy.types.Panel):
    bl_label = 'Splat Capture'
    bl_idname = 'SPLAT_PT_capture'
    bl_space_type = 'VIEW_3D'
    bl_region_type = 'UI'
    bl_category = 'Splats'
    def draw(self,context):
        self.layout.operator('splat.add_rig')
        obj = context.active_object
        if obj and 'splat_config' in obj:
            s = context.scene
            self.layout.label(text=f'{len(obj.children)} views × {s.frame_end-s.frame_start+1} frames')
            self.layout.operator('splat.shoot')
        else:
            self.layout.label(text='Select a Splat origin to capture')


classes = (SPLAT_OT_add,SPLAT_OT_shoot,SPLAT_PT_panel)
def register():
    for cls in classes:
        bpy.utils.register_class(cls)


def unregister():
    for cls in reversed(classes):
        bpy.utils.unregister_class(cls)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--rig',default='research/rig.json',type=Path)
    parser.add_argument('--out',required=True,type=Path)
    parser.add_argument('--start',type=int)
    parser.add_argument('--count',type=int,default=1)
    parser.add_argument('--samples',type=int,default=4)
    parser.add_argument('--demo',action='store_true')
    parser.add_argument('--save',type=Path)
    parser.add_argument('--layout-only',action='store_true',help='Write expanded rig.json without rendering')
    parser.add_argument('--dashboard',action='store_true')
    args = parser.parse_args(sys.argv[sys.argv.index('--')+1:])
    scene = bpy.context.scene
    if args.demo:
        if bpy.data.filepath or not bpy.app.background:
            raise RuntimeError('Run the demo in a factory-startup background session')
        sys.path.insert(0,str(Path(__file__).resolve().parent))
        import demo
        demo.create(scene)
    root = build(scene,json.loads(args.rig.read_text('utf8')))
    if args.demo:
        scene.camera = root.children[6]
        scene.render.resolution_x = scene.render.resolution_y = 640
        root.select_set(True)
        bpy.context.view_layer.objects.active = root
        for area in bpy.context.screen.areas:
            if area.type == 'VIEW_3D':
                space = area.spaces.active
                space.shading.color_type = 'MATERIAL'
                space.shading.show_cavity = True
                space.region_3d.view_distance = 6.7
                space.overlay.show_floor = False
    if args.save:
        if args.save.exists():
            raise FileExistsError(args.save)
        args.save.resolve().parent.mkdir(parents=True,exist_ok=True)
        bpy.ops.wm.save_as_mainfile(filepath=str(args.save.resolve()),copy=True)
    first = args.start if args.start is not None else scene.frame_start
    if args.layout_only:
        scene.frame_set(first)
        info = describe(scene,root,sorted(root.children,key=lambda c:c['splat_index']))
        info.update(first=first,count=args.count)
        args.out.mkdir(exist_ok=True,parents=True)
        with (args.out/'rig.json').open('x',encoding='utf8') as f:
            json.dump(info,f,indent=2)
        return
    report = None
    if args.dashboard:
        sys.path.insert(0,str(Path(__file__).resolve().parent))
        from progress import report
    try:
        capture(scene,root,args.out.resolve(),first,args.count,args.samples,report)
    except Exception as error:
        if report:
            report('Capture stopped',str(error))
        raise


if __name__ == '__main__':
    if bpy.app.background:
        main()
    else:
        register()
