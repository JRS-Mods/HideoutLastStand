# Run by make_equipment.ps1 inside Blender (blender -b --factory-startup --python make_equipment.py -- <out folder>).
# The Security station's equipment for the siege, in the same packed form as the other defences. Each has its origin in
# the middle of its foot, its front towards the game's +z (Blender's -y), as the steel barricade's.
#
#   shield.mesh         A blast shield: a 0.9 by 1.25 m plate, bent in three, with a vision slot, on a pair of castors
#                       and a folding prop behind.
#   cctv.mesh           A security camera on a 1.9 m stand, looking forward and a little down.
#   sensor.mesh         A motion sensor on a short tripod.
#   shutter_frame.mesh  A security shutter's frame: two rails and the roller housing, 1.5 wide and 2.3 high.
#   shutter_door.mesh   Its curtain of slats, 1.4 wide and 2.05 high, which rolls up into the housing.
import array
import math
import os
import struct
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

out = sys.argv[sys.argv.index('--') + 1]
os.makedirs(out, exist_ok=True)


def clear():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def box(lo, hi, bevel=0.0):
    centre = [(a + b) / 2 for a, b in zip(lo, hi)]
    size = [b - a for a, b in zip(lo, hi)]
    bpy.ops.mesh.primitive_cube_add(size=1, location=centre)
    o = bpy.context.active_object
    o.scale = size
    bpy.ops.object.transform_apply(location=True, rotation=False, scale=True)
    if bevel > 0:
        m = o.modifiers.new('chamfer', 'BEVEL')
        m.width = bevel
        m.segments = 1
        m.limit_method = 'ANGLE'
        bpy.ops.object.modifier_apply(modifier=m.name)
    return o


def bar(a, b, thick):
    a, b = Vector(a), Vector(b)
    o = box((-thick / 2, -thick / 2, 0), (thick / 2, thick / 2, (b - a).length), bevel=thick * .12)
    o.matrix_world = Matrix.Translation(a) @ (b - a).to_track_quat('Z', 'Y').to_matrix().to_4x4()
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    return o


def cylinder(centre, radius, depth, axis='Z', vertices=16):
    bpy.ops.mesh.primitive_cylinder_add(vertices=vertices, radius=radius, depth=depth, location=centre)
    o = bpy.context.active_object
    if axis == 'X':
        o.rotation_euler = (0, math.radians(90), 0)
    elif axis == 'Y':
        o.rotation_euler = (math.radians(90), 0, 0)
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    return o


def join(objects):
    bpy.ops.object.select_all(action='DESELECT')
    for o in objects:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objects[0]
    bpy.ops.object.join()
    return bpy.context.active_object


def uv_and_triangulate(o, cube):
    bpy.context.view_layer.objects.active = o
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.uv.cube_project(cube_size=cube)
    bpy.ops.object.mode_set(mode='OBJECT')
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bmesh.ops.triangulate(bm, faces=bm.faces)
    bm.to_mesh(o.data)
    bm.free()
    o.data.update()


def to_game(x, y, z):
    return -x, z, -y


def write(o, name):
    mesh = o.data
    mesh.calc_loop_triangles()
    mesh.calc_tangents()
    uvs = mesh.uv_layers.active.uv
    normals = mesh.corner_normals
    seen, positions, directions, tangents, coords, triangles = {}, array.array('f'), array.array('f'), array.array('f'), array.array('f'), array.array('i')
    for triangle in mesh.loop_triangles:
        corners = []
        for index in triangle.loops:
            loop = mesh.loops[index]
            n, uv, t = normals[index].vector, uvs[index].vector, loop.tangent
            key = (loop.vertex_index, round(n.x, 3), round(n.y, 3), round(n.z, 3), round(uv.x, 5), round(uv.y, 5), round(t.x, 2), round(t.y, 2), round(t.z, 2), loop.bitangent_sign)
            if key not in seen:
                seen[key] = len(seen)
                positions.extend(to_game(*mesh.vertices[loop.vertex_index].co))
                directions.extend(to_game(*n))
                tangents.extend(to_game(*t))
                tangents.append(-loop.bitangent_sign)
                coords.extend((uv.x, uv.y))
            corners.append(seen[key])
        triangles.extend((corners[0], corners[2], corners[1]))
    top = max(v.co.z for v in mesh.vertices)
    with open(os.path.join(out, name + '.mesh'), 'wb') as f:
        f.write(struct.pack('<ii3f', len(seen), len(triangles), 0.0, top, 0.0))
        for part in (positions, directions, tangents, coords, triangles):
            part.tofile(f)
    xs = [v.co.x for v in mesh.vertices]
    ys = [v.co.y for v in mesh.vertices]
    print(f'EQUIPMENT {name}: {len(triangles) // 3} triangles, {len(seen)} vertices, {max(xs) - min(xs):.2f} wide, {max(ys) - min(ys):.2f} deep, {top:.2f} high')


def finish(parts, name, cube, smooth=False):
    o = join(parts)
    if smooth:
        bpy.ops.object.shade_smooth()
    else:
        bpy.ops.object.shade_flat()
    uv_and_triangulate(o, cube)
    write(o, name)


# ---- the blast shield --------------------------------------------------------------------------------------------
WIDTH, HEIGHT, PLATE, FOOT = .9, 1.25, .025, .09
clear()
parts = []
# Three panels: the middle one flat, the wings bent back 20 degrees.
wing = WIDTH / 3
for k in (-1, 0, 1):
    panel = box((-wing / 2, -PLATE / 2, FOOT), (wing / 2, PLATE / 2, HEIGHT), bevel=.004)
    if k == 0:
        slot = box((-.13, -.2, 1.02), (.13, .2, 1.09))
        cut = panel.modifiers.new('slot', 'BOOLEAN')
        cut.operation = 'DIFFERENCE'
        cut.object = slot
        cut.solver = 'EXACT'
        bpy.context.view_layer.objects.active = panel
        bpy.ops.object.modifier_apply(modifier=cut.name)
        bpy.data.objects.remove(slot, do_unlink=True)
    else:
        panel.matrix_world = Matrix.Translation((k * wing / 2, 0, 0)) @ Matrix.Rotation(math.radians(-20 * k), 4, 'Z') @ Matrix.Translation((k * wing / 2, 0, 0))
        bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    parts.append(panel)
# A rim round the top, castors at the foot, a handle and a folding prop behind.
parts.append(box((-wing / 2, -.02, HEIGHT - .015), (wing / 2, .03, HEIGHT), bevel=.003))
for side in (-1, 1):
    parts.append(box((side * .3 - .03, -.05, .02), (side * .3 + .03, .1, FOOT), bevel=.005))
    parts.append(cylinder((side * .3, .04, .045), .045, .03, 'X'))
parts.append(bar((-.15, PLATE / 2 + .05, .95), (.15, PLATE / 2 + .05, .95), .025))
for end in (-1, 1):
    parts.append(bar((end * .15, PLATE / 2, .95), (end * .15, PLATE / 2 + .06, .95), .022))
parts.append(bar((0, PLATE / 2 + .01, .8), (0, .5, .02), .035))
finish(parts, 'shield', .8)

# ---- the camera ------------------------------------------------------------------------------------------------
clear()
parts = []
parts.append(cylinder((0, 0, .015), .18, .03, vertices=20))
parts.append(cylinder((0, 0, .95), .02, 1.9, vertices=10))
# The housing, pointing forward (-y) and tipped down 12 degrees, on a bracket.
parts.append(box((-.03, -.04, 1.86), (.03, .04, 1.92), bevel=.006))
housing = box((-.055, -.24, -.05), (.055, .06, .05), bevel=.012)
housing.matrix_world = Matrix.Translation((0, 0, 1.95)) @ Matrix.Rotation(math.radians(12), 4, 'X')
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
parts.append(housing)
lens = cylinder((0, -.25, 0), .032, .03, 'Y', vertices=16)
lens.matrix_world = Matrix.Translation((0, 0, 1.95)) @ Matrix.Rotation(math.radians(12), 4, 'X') @ lens.matrix_world
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
parts.append(lens)
hood = box((-.065, -.27, .045), (.065, .04, .055), bevel=.003)
hood.matrix_world = Matrix.Translation((0, 0, 1.95)) @ Matrix.Rotation(math.radians(12), 4, 'X')
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
parts.append(hood)
finish(parts, 'cctv', .3)

# ---- the motion sensor ------------------------------------------------------------------------------------------------
clear()
parts = []
for a in (0, 120, 240):
    r = math.radians(a)
    parts.append(bar((0, 0, .42), (math.sin(r) * .22, math.cos(r) * .22, 0), .018))
parts.append(cylinder((0, 0, .45), .015, .08, vertices=8))
parts.append(box((-.05, -.06, .48), (.05, .02, .62), bevel=.012))
# The domed window on its face.
dome = cylinder((0, -.065, .55), .035, .02, 'Y', vertices=16)
parts.append(dome)
finish(parts, 'sensor', .2)

# ---- the security shutter ------------------------------------------------------------------------------------------
FRAME_W, FRAME_H, RAIL, HOUSING = 1.5, 2.3, .07, .26
clear()
parts = []
for side in (-1, 1):
    x = side * (FRAME_W / 2 - RAIL / 2)
    parts.append(box((x - RAIL / 2, -.05, 0), (x + RAIL / 2, .05, FRAME_H - HOUSING), bevel=.006))
    # The channel the slats run in.
    parts.append(box((x - side * RAIL / 2 - .01, -.02, 0), (x - side * RAIL / 2 + .01, .02, FRAME_H - HOUSING), bevel=.002))
parts.append(box((-FRAME_W / 2, -.15, FRAME_H - HOUSING), (FRAME_W / 2, .15, FRAME_H), bevel=.02))
parts.append(box((FRAME_W / 2 - .02, -.18, FRAME_H - HOUSING + .05), (FRAME_W / 2 + .06, -.08, FRAME_H - .05), bevel=.008))
finish(parts, 'shutter_frame', 1.0)

clear()
parts = []
DOOR_W, DOOR_H, SLAT = 1.4, 2.05, .08
count = int(DOOR_H / SLAT)
for i in range(count):
    z = i * SLAT
    # Each slat bowed out a little, as rolled steel.
    parts.append(box((-DOOR_W / 2, -.012, z + .004), (DOOR_W / 2, .012, z + SLAT - .004), bevel=.006))
    parts.append(box((-DOOR_W / 2, -.018, z + SLAT * .35), (DOOR_W / 2, -.008, z + SLAT * .65), bevel=.002))
parts.append(box((-DOOR_W / 2, -.03, 0), (DOOR_W / 2, .03, .04), bevel=.006))
for side in (-.4, .4):
    parts.append(box((side - .06, -.045, .05), (side + .06, -.03, .09), bevel=.004))
finish(parts, 'shutter_door', 1.0)
