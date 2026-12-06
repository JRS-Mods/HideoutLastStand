"""Writes the rolling shutter for the mod from rolling_shutter_door.blend (made by build_door_shutter.py):

    blender -b rolling_shutter_door.blend --python export_shutter.py -- <out folder>

(make_shutter.ps1 runs it into assets\\models.) No asset bundle: the mod reads these itself.

    shutter_frame.mesh  the rails and the roller box, which don't move
    shutter_slat.mesh   one slat, in its bone's space (every slat is the same)
    shutter_bar.mesh    the bottom bar, in its bone's space
    shutter_roll.bin    the Close clip, every frame: each bone's place and turn in the shutter's space. Opening is the
                        same played backwards (checked here).

The slats are rigid, each moved by one bone, so the clip comes down to a transform per slat per frame and the mod plays
it in code. The .mesh files are in the same packed form as the charge's and the defences' (SiegeCharge.ReadMesh).

Axes: Blender is right-handed, Z up, and the shutter's front faces -Y. The game is left-handed, Y up. As in the other
tools, a Blender point (x, y, z) is (-x, z, -y) in the game, so the front faces +Z in the game and the roller box is on
the -Z side. That swap flips handedness, so triangles are written the other way round, and a turn R in Blender is
P R P^-1 in the game (P being the swap), which is still a proper rotation. This is the one place it's done: to_game()
and turn_to_game().

shutter_roll.bin, little-endian:
    4 bytes  "ROLL"
    int32    version (1)
    int32    bones (the slats, top first, then the bottom bar last)
    int32    frames
    float32  frames a second
    float32  width (outside of the rails), height (floor to the top of the box), rail width, opening height (floor to
             the underside of the box), box front and box back (game z), all in metres
    then for each frame, for each bone: position (3 float32) and rotation (x, y, z, w float32)
"""
import os
import struct
import sys
import array

import bpy
import bmesh
import numpy as np
from mathutils import Matrix, Quaternion, Vector

OUT = sys.argv[sys.argv.index('--') + 1] if '--' in sys.argv else '.'
os.makedirs(OUT, exist_ok=True)

P = Matrix(((-1, 0, 0), (0, 0, 1), (0, -1, 0)))


def to_game(v):
    """A Blender point or direction as the game has it."""
    return -v[0], v[2], -v[1]


def turn_to_game(m3):
    """A Blender rotation (3 x 3) as the game's quaternion, (x, y, z, w)."""
    q = (P @ m3 @ P.inverted()).to_quaternion()
    return q.x, q.y, q.z, q.w


def write_mesh(name, verts, faces, cube=0.5):
    """A mesh from points (already in the space it's to be in) and faces, with box-mapped UVs, in the packed form."""
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(v) for v in verts], [], faces)
    me.update()
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    bpy.context.view_layer.objects.active = o
    for other in bpy.context.selected_objects:
        other.select_set(False)
    o.select_set(True)
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.uv.cube_project(cube_size=cube)
    bpy.ops.object.mode_set(mode='OBJECT')
    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.triangulate(bm, faces=bm.faces)
    bm.to_mesh(me)
    bm.free()
    # Flat faces: the slats and the box are folded sheet, with hard edges.
    for p in me.polygons:
        p.use_smooth = False
    me.update()
    me.calc_loop_triangles()
    me.calc_tangents()
    uvs = me.uv_layers.active.uv
    normals = me.corner_normals
    seen = {}
    positions, directions, tangents, coords, triangles = tuple(array.array('f') for _ in range(4)) + (array.array('i'),)
    for tri in me.loop_triangles:
        corners = []
        for index in tri.loops:
            loop = me.loops[index]
            n, uv, t = normals[index].vector, uvs[index].vector, loop.tangent
            key = (loop.vertex_index, round(n.x, 3), round(n.y, 3), round(n.z, 3), round(uv.x, 5), round(uv.y, 5))
            if key not in seen:
                seen[key] = len(seen)
                positions.extend(to_game(me.vertices[loop.vertex_index].co))
                directions.extend(to_game(n))
                tangents.extend(to_game(t))
                tangents.append(-loop.bitangent_sign)
                coords.extend((uv.x, uv.y))
            corners.append(seen[key])
        triangles.extend((corners[0], corners[2], corners[1]))
    with open(os.path.join(OUT, name + '.mesh'), 'wb') as f:
        f.write(struct.pack('<ii3f', len(seen), len(triangles), 0.0, 0.0, 0.0))
        for part in (positions, directions, tangents, coords, triangles):
            part.tofile(f)
    print(f'SHUTTER {name}: {len(triangles) // 3} triangles, {len(seen)} vertices')


scene = bpy.context.scene
root = bpy.data.objects.get('RollingShutter')
assert root is None or root.matrix_world == Matrix.Identity(4), 'The shutter is meant to sit at the origin.'
arm = bpy.data.objects['ShutterRig']
cur = bpy.data.objects['ShutterCurtain']
shell = [bpy.data.objects[n] for n in ('Rail_L', 'Rail_R', 'RollerBox')]

# ---- the frame ----------------------------------------------------------------------------------------------------
verts, faces = [], []
for o in shell:
    base = len(verts)
    verts += [o.matrix_world @ v.co for v in o.data.vertices]
    faces += [[base + i for i in p.vertices] for p in o.data.polygons]
write_mesh('shutter_frame', verts, faces)
rail_r = bpy.data.objects['Rail_R']
inner = min((rail_r.matrix_world @ v.co).x for v in rail_r.data.vertices)
outer = max((rail_r.matrix_world @ v.co).x for v in rail_r.data.vertices)
box = bpy.data.objects['RollerBox']
box_pts = [box.matrix_world @ v.co for v in box.data.vertices]
mouth = min(p.z for p in box_pts)
height = max(p.z for p in box_pts)
box_front, box_back = -min(p.y for p in box_pts), -max(p.y for p in box_pts)
print(f'SHUTTER frame: {2 * outer:.3f} wide, {height:.3f} high, rails {outer - inner:.3f}, opening {2 * inner:.3f} x {mouth:.3f}, box z {box_back:.3f} to {box_front:.3f}')

# ---- the slats, each in its bone's space --------------------------------------------------------------------------
bones = sorted(arm.data.bones, key=lambda b: b.name)
groups = {g.index: g.name for g in cur.vertex_groups}
by_bone = {b.name: [] for b in bones}
me = cur.data
to_arm = arm.matrix_world.inverted() @ cur.matrix_world
for v in me.vertices:
    named = [groups[g.group] for g in v.groups if g.weight > .5]
    assert len(named) == 1, 'Each vertex is meant to follow one slat.'
    by_bone[named[0]].append(v.index)
local = {}
for b in bones:
    rest_inv = b.matrix_local.inverted()
    local[b.name] = {i: rest_inv @ (to_arm @ me.vertices[i].co) for i in by_bone[b.name]}


def part(name):
    """A slat's points (in its bone's space) and faces, numbered from 0 in the order of the mesh's vertices."""
    ids = sorted(local[name])
    index = {i: k for k, i in enumerate(ids)}
    pts = [local[name][i] for i in ids]
    fs = [[index[i] for i in p.vertices] for p in me.polygons if all(i in index for i in p.vertices)]
    return pts, fs


slats, bar = bones[:-1], bones[-1]
first, first_faces = part(slats[0].name)
# A slat's shape against the first one's: if a bone's space turns it, that turn goes into its transforms (Kabsch).
fix = {}
for b in slats:
    pts, _ = part(b.name)
    a = np.array([tuple(p) for p in first])
    c = np.array([tuple(p) for p in pts])
    if np.abs(a - c).max() < 1e-5:
        fix[b.name] = Matrix.Identity(4)
        continue
    ca, cc = a.mean(0), c.mean(0)
    u, _, vt = np.linalg.svd((a - ca).T @ (c - cc))
    d = np.sign(np.linalg.det(vt.T @ u.T))
    r = vt.T @ np.diag([1, 1, d]) @ u.T
    m = Matrix.Translation(Vector(cc - r @ ca)) @ Matrix([list(row) + [0] for row in r] + [[0, 0, 0, 1]])
    err = max((m @ Vector(p) - Vector(q)).length for p, q in zip(a, c))
    assert err < 1e-4, f'{b.name} is a different shape from the first slat ({err:.5f} m).'
    fix[b.name] = m
fix[bar.name] = Matrix.Identity(4)
print(f'SHUTTER slats: {len(slats)} the same shape ({sum(1 for b in slats if fix[b.name] != Matrix.Identity(4))} turned in their bone\'s space), and the bar')
write_mesh('shutter_slat', first, first_faces, cube=.1)
bar_pts, bar_faces = part(bar.name)
write_mesh('shutter_bar', bar_pts, bar_faces, cube=.1)

# ---- the clip -----------------------------------------------------------------------------------------------------
fps = scene.render.fps


def sample(action_name):
    act = bpy.data.actions[action_name]
    arm.animation_data.action = act
    if hasattr(arm.animation_data, 'action_slot') and act.slots:
        arm.animation_data.action_slot = act.slots[0]
    start, end = (int(round(x)) for x in act.frame_range)
    frames = []
    for f in range(start, end + 1):
        scene.frame_set(f)
        row = []
        for b in bones:
            m = arm.matrix_world @ arm.pose.bones[b.name].matrix @ fix[b.name]
            row.append(m)
        frames.append(row)
    return frames


close = sample('Close')
opening = sample('Open')
worst = max((a.translation - b.translation).length for fa, fb in zip(close, reversed(opening)) for a, b in zip(fa, fb))
print(f'SHUTTER clip: {len(close)} frames at {fps} a second; Open is Close backwards to within {worst * 1000:.2f} mm')
assert worst < 1e-3, 'Open isn\'t Close played backwards: export both.'
scales = [s for row in close for m in row for s in m.to_scale()]
assert max(abs(s - 1) for s in scales) < 1e-4, 'A bone scales: the slats would need skinning instead.'

with open(os.path.join(OUT, 'shutter_roll.bin'), 'wb') as f:
    f.write(b'ROLL')
    f.write(struct.pack('<iiif', 1, len(bones), len(close), fps))
    f.write(struct.pack('<6f', 2 * outer, height, outer - inner, mouth, box_front, box_back))
    for row in close:
        for m in row:
            f.write(struct.pack('<3f', *to_game(m.translation)))
            f.write(struct.pack('<4f', *turn_to_game(m.to_3x3().normalized())))

# ---- the check: a frame's numbers next to Blender's ---------------------------------------------------------------
# Every point of every slat on a middle frame, as Blender deforms it and as the game would put it from the files' numbers.
mid = len(close) // 2
arm.animation_data.action = bpy.data.actions['Close']
scene.frame_set(int(bpy.data.actions['Close'].frame_range[0]) + mid)
deformed = cur.evaluated_get(bpy.context.evaluated_depsgraph_get()).to_mesh()
worst = 0.0
for b in bones:
    m = close[mid][bones.index(b)]
    q = turn_to_game(m.to_3x3().normalized())
    turn = Quaternion((q[3], q[0], q[1], q[2])).to_matrix()
    t = Vector(to_game(m.translation))
    shape = first if b != bar else bar_pts
    ids = sorted(local[b.name])
    for k, i in enumerate(ids):
        game = turn @ Vector(to_game(shape[k])) + t
        blender = Vector(to_game(cur.matrix_world @ deformed.vertices[i].co))
        worst = max(worst, (game - blender).length)
b = bones[len(bones) // 2]
m = close[mid][bones.index(b)]
print(f'SHUTTER check, frame {mid}, {b.name}: Blender at {tuple(round(x, 4) for x in m.translation)}, '
      f'game at {tuple(round(x, 4) for x in to_game(m.translation))} turned {tuple(round(x, 4) for x in turn_to_game(m.to_3x3().normalized()))}')
print(f'SHUTTER check: the game\'s slats are within {worst * 1000:.3f} mm of Blender\'s on that frame')
assert worst < 1e-3, 'The game would put the slats somewhere else than Blender does.'
print('SHUTTER_OK')
