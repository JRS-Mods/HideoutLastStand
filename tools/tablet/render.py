"""Blender, headless: a picture of the tablet face on, for the mod to draw as the tablet's case.
render.py -- <fbx> <out.png> <side: 1 or -1> <hide part or none> <width px>"""
import bpy, sys, math
from mathutils import Vector
a = sys.argv[sys.argv.index('--') + 1:]
src, out, side, hide, width = a[0], a[1], float(a[2]), a[3], int(a[4])
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=src)
scene = bpy.context.scene
for o in list(scene.objects):
    if o.type == 'MESH' and o.name == hide:
        bpy.data.objects.remove(o)
scene.render.engine = 'CYCLES'
scene.cycles.device = 'CPU'
scene.cycles.samples = 48
scene.render.film_transparent = True
scene.render.resolution_x = width
scene.render.resolution_y = round(width * .618)
scene.render.image_settings.file_format = 'PNG'
scene.render.image_settings.color_mode = 'RGBA'
scene.view_settings.view_transform = 'Standard'
world = bpy.data.worlds.new('w'); world.use_nodes = True
world.node_tree.nodes['Background'].inputs[0].default_value = (1, 1, 1, 1)
world.node_tree.nodes['Background'].inputs[1].default_value = .9
scene.world = world
sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN')); scene.collection.objects.link(sun)
sun.data.energy = 2.5
sun.rotation_euler = (math.radians(60), 0, math.radians(-25 if side < 0 else 155))
cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); scene.collection.objects.link(cam); scene.camera = cam
cam.data.type = 'ORTHO'
cam.data.ortho_scale = 1.0
cam.location = Vector((0, 3 * side, .309))
cam.rotation_euler = (Vector((0, 0, .309)) - cam.location).to_track_quat('-Z', 'Y').to_euler()
scene.render.filepath = out
bpy.ops.render.render(write_still=True)
print('RENDERED', out)
