"""A picture of one of the siege's areas as SiegeFurnish builds it, with the props' real shapes, without starting the game:

    blender -b --factory-startup --python tools/rooms/preview.py -- <props pictures folder> <area> <out.png>

<props pictures folder> is what `props.py <folder>` wrote (the .obj files); <area> "barracks" or "surveillance". Two views
side by side: from above (the wall behind the area at the top) and from the front, at head height. The sums are the same
as SiegeFurnish.Build's, so the picture is what the game would get.
"""
import json
import math
import os
import sys

import bpy

pics, area, out = sys.argv[sys.argv.index('--') + 1:][:3]
root = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..')
props = json.load(open(os.path.join(root, 'assets', 'rooms', 'props.json')))
layout = json.load(open(os.path.join(root, 'assets', 'rooms', 'layouts.json')))[area]
objs = json.load(open(os.path.join(pics, 'props.json')))
FACES = {'front': (0, -1), 'back': (0, 1), 'left': (-1, 0), 'right': (1, 0)}
FRONTS = {'+x': (1, 0), '-x': (-1, 0), '+z': (0, 1), '-z': (0, -1)}

scene = bpy.context.scene
for o in list(bpy.data.objects):
    bpy.data.objects.remove(o)
scene.render.engine = 'BLENDER_WORKBENCH'
scene.display.shading.light = 'STUDIO'
scene.display.shading.color_type = 'RANDOM'
for piece in layout['pieces']:
    if 'p' not in piece:
        bpy.ops.mesh.primitive_cylinder_add(radius=.18, depth=1.8 if piece.get('spot') else .05, location=(piece['x'], piece['z'], .9 if piece.get('spot') else 1.2))
        continue
    prop = props[piece['p']]
    f, p = FACES[piece.get('face', 'front')], FRONTS[prop['front']]
    yaw = math.atan2(f[0], f[1]) - math.atan2(p[0], p[1])
    c, s = math.cos(yaw), math.sin(yaw)
    mx, mz = prop['middle']
    ox, oz = mx * c + mz * s, -mx * s + mz * c
    bpy.ops.wm.obj_import(filepath=os.path.join(pics, objs[piece['p']]['obj']), forward_axis='Y', up_axis='Z')
    o = bpy.context.selected_objects[0]
    o.rotation_euler = (0, 0, -yaw)
    o.location = (piece['x'] - ox, piece['z'] - oz, piece.get('y', 0) - prop['bottom'])
depth = layout['depth']
# The floor, and the wall behind it.
bpy.ops.mesh.primitive_plane_add(size=1, location=(0, 0, -.01))
bpy.context.active_object.scale = (6, depth + 3, 1)
bpy.ops.mesh.primitive_cube_add(size=1, location=(0, depth / 2 + .12 + .05, 1.5))
bpy.context.active_object.scale = (6, .1, 3)
cam_data = bpy.data.cameras.new('cam')
cam_data.type = 'ORTHO'
cam = bpy.data.objects.new('cam', cam_data)
scene.collection.objects.link(cam)
scene.camera = cam
scene.render.resolution_x, scene.render.resolution_y = 900, 700
shots = []
for name, loc, rot, scale in (('top', (0, 0, 20), (0, 0, 0), 6.5), ('front', (0, -15, 1.2), (math.pi / 2, 0, 0), 5.5)):
    cam.location, cam.rotation_euler, cam_data.ortho_scale = loc, rot, scale
    path = out.replace('.png', f'_{name}.png')
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    shots.append(path)
print('PREVIEW', area, ', '.join(shots))
