"""Original clockwork survey sub. X points toward the bow, Z up."""
import math
import bpy
from math import pi, cos, sin


def create(scene):
    for obj in list(scene.objects):
        bpy.data.objects.remove(obj,do_unlink=True)
    scene.frame_start,scene.frame_end,scene.render.fps = 1,32,16
    scene.world.use_nodes = True
    sky = scene.world.node_tree.nodes.get('Background')
    sky.inputs[0].default_value = (.61,.74,1,1)
    sky.inputs[1].default_value = 0.75
    scene.cycles.max_bounces = 1
    scene.cycles.use_adaptive_sampling = False
    for name,angle,power in [('Key',(.55,.35,-.3),3.1),('Rim',(-1,-.4,.4),2.3)]:
        bpy.ops.object.light_add(type='SUN',rotation=angle)
        bpy.context.object.name = name
        bpy.context.object.data.energy = power
        bpy.context.object.data.angle = 0.25
    def material(name,color,glow=0):
        m = bpy.data.materials.new(name)
        m.diffuse_color = (*color,1)
        m.use_nodes = True
        node = m.node_tree.nodes.get('Principled BSDF')
        node.inputs['Base Color'].default_value = (*color,1)
        node.inputs['Roughness'].default_value = .38
        node.inputs['Emission Color'].default_value = (*color,1)
        node.inputs['Emission Strength'].default_value = glow
        return m
    yellow = material('Marigold',(1,.35,.009))
    red = material('Vermilion',(.91,.042,.016))
    dark = material('Deep sea enamel',(.009,.031,.062))
    brass = material('Brass',(.89,.46,.095))
    pearl = material('Ivory',(.97,.88,.62))
    glass = material('Lagoon',(.007,.31,.48),.25)
    lamp = material('Beacon',(.25,.97,1),2)
    def empty(name,loc,parent=None):
        obj = bpy.data.objects.new(name,None)
        obj.parent = parent
        obj.location = loc
        scene.collection.objects.link(obj)
        return obj
    body = empty('Nautilus',(0,0,0))
    def part(name,loc,scale,mat,rot=(0,0,0),parent=body,ring=None):
        if ring:
            bpy.ops.mesh.primitive_torus_add(major_radius=ring[0],minor_radius=ring[1],major_segments=48,minor_segments=12)
        else:
            bpy.ops.mesh.primitive_uv_sphere_add(segments=40,ring_count=24)
        o = bpy.context.object
        o.name,o.parent,o.location,o.scale,o.rotation_euler = name,parent,loc,scale,rot
        o.data.materials.append(mat)
        o.data.polygons.foreach_set('use_smooth',[True]*len(o.data.polygons))
        return o
    axial = (0,pi/2,0)
    part('Hull',(.06,0,0),(1.04,.544,.544),yellow)
    part('Tail',(-.76,0,0),(.38,.31,.31),red)
    for x in (-.58,.65):
        radius = .544*math.sqrt(1-((x-.06)/1.04)**2)
        part('Band',(x,0,0),(1,1,1),dark,axial,ring=(radius,.041))
    part('Dome',(.94,0,0),(.22,.31,.31),glass)
    part('Seal',(.943,0,0),(1,1,1),dark,axial,ring=(.305,.047))
    for sign in (-1,1):
        for x,r in ((.22,.21),(-.28,.136)):
            y = sign*.516
            part('Porthole',(x,y,0),(r,.067,r),glass)
            for radius,width,mat,offset in [(r,.044,dark,0),(r,.024,brass,.036)]:
                part('Rim',(x,y+sign*offset,0),(1,1,1),mat,(pi/2,0,0),ring=(radius,width))
            part('Gleam',(x+r*.3,y+sign*.061,r*.38),(r*.29,.016,r*.12),lamp,(0,.38,0))
        part('Diving plane',(-.53,sign*.55,-.15),(.22,.46,.053),red,(sign*.17,0,sign*.44))
        part('Skid',(.05,sign*.28,-.48),(.56,.055,.052),dark)
    part('Fin',(-.83,0,.24),(.2,.07,.37),red,(0,-.45,0))
    part('Cabin',(.03,0,.51),(.36,.284,.205),red)
    part('Hatch',(.03,0,.67),(.268,.217,.056),pearl)
    part('Scope',(.02,0,.79),(.066,.066,.176),dark)
    part('Scope head',(.08,0,.92),(.154,.091,.092),yellow)
    part('Beam',(.198,0,.92),(.062,.07,.07),lamp)
    rotor = empty('Propeller',(-1.18,0,0),body)
    part('Axle',(-1.11,0,0),(.2,.104,.104),dark)
    for i in range(3):
        a = i*2*pi/3
        part('Blade',(0,-.23*sin(a),.23*cos(a)),(.052,.109,.218),brass,(a,0,0),rotor)
    part('Cap',(-1.28,0,0),(.082,.083,.083),yellow)
    for i in range(33):
        a = i*2*pi/32
        body.location = (0,0,.12*sin(a))
        body.rotation_euler = (.18*cos(a),-.13*cos(a),-.38+.67*sin(a))
        rotor.rotation_euler.x = a*4
        for o,prop in [(body,'location'),(body,'rotation_euler'),(rotor,'rotation_euler')]:
            o.keyframe_insert(data_path=prop,frame=i+1)
    scene.frame_set(1)
    scene.view_settings.view_transform = 'AgX'
    bpy.ops.object.select_all(action='DESELECT')
