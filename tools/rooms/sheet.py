"""A contact sheet of the props props.py wrote, to see which way each faces: two pictures each, from above (Unity +Z up the
picture, +X to the right) and from Unity's -Z side looking towards +Z.

    blender -b --factory-startup --python tools/rooms/sheet.py -- <props folder> <out.png>
"""
import json
import math
import os
import sys

import bpy
from mathutils import Vector

folder, out = sys.argv[sys.argv.index('--') + 1:][:2]
props = json.load(open(os.path.join(folder, 'props.json')))
scene = bpy.context.scene
for o in list(bpy.data.objects):
    bpy.data.objects.remove(o)
scene.render.engine = 'BLENDER_WORKBENCH'
scene.display.shading.light = 'STUDIO'
scene.display.shading.color_type = 'SINGLE'
scene.render.resolution_x = scene.render.resolution_y = 240
scene.render.film_transparent = False
cam_data = bpy.data.cameras.new('cam')
cam_data.type = 'ORTHO'
cam = bpy.data.objects.new('cam', cam_data)
scene.collection.objects.link(cam)
scene.camera = cam
tiles = []
for key, p in props.items():
    bpy.ops.wm.obj_import(filepath=os.path.join(folder, p['obj']), forward_axis='Y', up_axis='Z')
    o = bpy.context.selected_objects[0]
    # A marker on the +Z side (Blender +Y), so the front can be told from the back.
    size = max(p['size'])
    mid = Vector((p['middle'][0], p['middle'][2], p['middle'][1]))
    cam_data.ortho_scale = size * 1.3
    for view in ('top', 'front'):
        if view == 'top':
            cam.location = mid + Vector((0, 0, 10))
            cam.rotation_euler = (0, 0, 0)
        else:
            cam.location = mid + Vector((0, -10, 0))
            cam.rotation_euler = (math.pi / 2, 0, 0)
        path = os.path.join(folder, f'tile_{p["obj"][:-4]}_{view}.png')
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        tiles.append((key, view, path))
    bpy.data.objects.remove(o)
json.dump(tiles, open(os.path.join(folder, 'tiles.json'), 'w'))
print('SHEET_OK', len(tiles))
