"""Door-sized rolling shutter: clean frame, compact roller box, baked animations.

blender -b --factory-startup --python build.py -- <out_dir>

Units are metres. Origin = floor, centre of the doorway; the curtain sits in the
y = 0 plane, front faces -Y. Clips: Open (up), Close (down), OpenClose (preview).
"""
import bpy, bmesh, sys, os, math
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1]

# ---------------------------------------------------------------- tunables
WIDTH = 1.00          # overall outside width (rail to rail)
HEIGHT = 2.10         # overall height, floor to top of the box
RAIL_W = 0.050        # rail width (x)
RAIL_D = 0.060        # rail depth (y)
SLOT = 0.018          # channel the slat ends run in
BOX = 0.150           # roller box height; its depth comes from the roll size
PITCH = 0.035         # slat height
SLAT_T = 0.009        # visible slat thickness
LAYER = 0.0062        # spacing between roll layers (hidden inside the box)
CORE_R = 0.028        # roller core radius
BAR_H = 0.040         # bottom bar height
OPEN_CLEAR = 0.035    # bottom bar stops this far under the box
FRAMES = 120          # 4 s @ 30 fps per move
HOLD = 30             # pause at the top in the OpenClose preview

X_IN = WIDTH / 2 - RAIL_W                  # inner face of the rails
X_SLAT = WIDTH / 2 - RAIL_W * 0.25         # slat ends, inside the channel
MOUTH_Z = HEIGHT - BOX                      # box underside / rail top
OPEN_H = MOUTH_Z - OPEN_CLEAR - BAR_H       # bottom-bar z when fully open

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.fps = 30

def metal(name, rgb, rough):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*rgb, 1)
    b.inputs["Metallic"].default_value = 0.75
    b.inputs["Roughness"].default_value = rough
    m.diffuse_color = (*rgb, 1)
    return m

frame_mat = metal("shutter_frame", (0.36, 0.37, 0.39), 0.5)
slat_mat = metal("shutter_slat", (0.29, 0.30, 0.31), 0.45)
bar_mat = metal("shutter_bottom_bar", (0.20, 0.21, 0.22), 0.5)

def extrude(name, profile, axis, a, b, mat, smooth_cap=False):
    """Prism from a 2D profile. axis 'z': profile is (x, y); axis 'x': (y, z)."""
    bm = bmesh.new()
    rings = []
    for t in (a, b):
        ring = []
        for (u, v) in profile:
            co = (u, v, t) if axis == "z" else (t, u, v)
            ring.append(bm.verts.new(co))
        rings.append(ring)
    n = len(profile)
    for k in range(n):
        bm.faces.new((rings[0][k], rings[0][(k + 1) % n], rings[1][(k + 1) % n], rings[1][k]))
    bm.faces.new(list(reversed(rings[0])))
    bm.faces.new(rings[1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me); bm.free()
    me.materials.append(mat)
    o = bpy.data.objects.new(name, me)
    scene.collection.objects.link(o)
    return o

# ---------------------------------------------------------------- roll geometry
def roll_radius(W):
    return math.sqrt(CORE_R ** 2 + max(W, 0.0) * LAYER / math.pi)

# roll centre placed after we know the full-open radius (needs curtain length);
# first pass with a provisional centre to size things
ROLL_C = Vector((0.0, 0.0))

def tangent(R):
    M = Vector((0.0, MOUTH_Z))
    D = M - ROLL_C
    L = D.length
    psi_m = math.atan2(D.y, -D.x)
    psi_t = psi_m + math.acos(min(1.0, R / L))
    T = ROLL_C + R * Vector((-math.cos(psi_t), math.sin(psi_t)))
    return psi_t, T, (T - M).length

def size_roll():
    global ROLL_C, CURTAIN_LEN, N, R_OPEN
    R_guess = 0.07
    for _ in range(6):
        ROLL_C = Vector((R_guess - 0.012, MOUTH_Z + BOX / 2))
        F0 = tangent(CORE_R)[2]
        L = MOUTH_Z + F0 + 1.0 * 2 * math.pi * CORE_R
        N = int(math.ceil((L - BAR_H) / PITCH)) + 1
        CURTAIN_LEN = (N - 1) * PITCH + BAR_H
        R_OPEN = roll_radius(CURTAIN_LEN - (MOUTH_Z - OPEN_H) - F0)
        R_guess = R_OPEN

def layout(h):
    rail = MOUTH_Z - h
    W = CURTAIN_LEN - rail - tangent(CORE_R)[2]
    for _ in range(8):
        W = CURTAIN_LEN - rail - tangent(roll_radius(W))[2]
    R = roll_radius(W)
    psi_t, T, F = tangent(R)
    M = Vector((0.0, MOUTH_Z))
    up_free = (T - M).normalized()
    out = []
    for i in range(N):
        e = BAR_H / 2 if i == N - 1 else CURTAIN_LEN - (i + 0.5) * PITCH
        if e <= rail:
            p, beta = Vector((0.0, h + e)), 0.0
        elif e - rail <= F:
            p = M + up_free * (e - rail)
            beta = -math.atan2(up_free.x, up_free.y)
        else:
            a = e - rail - F
            disc = max(0.0, R * R - LAYER * a / math.pi)
            psi = psi_t + (R - math.sqrt(disc)) * 2 * math.pi / LAYER
            r = R - LAYER * (psi - psi_t) / (2 * math.pi)
            p = ROLL_C + r * Vector((-math.cos(psi), math.sin(psi)))
            beta = -psi
        out.append((p, beta))
    return out

size_roll()
BOX_Y0 = -RAIL_D / 2 - 0.004                       # box front, just proud of the rails
BOX_Y1 = ROLL_C.x + R_OPEN + 0.012                 # box back clears the full roll
print("SLATS", N, "CURTAIN", round(CURTAIN_LEN, 3), "ROLL_R open", round(R_OPEN, 3),
      "BOX depth", round(BOX_Y1 - BOX_Y0, 3), "x height", BOX,
      "CLEAR opening", round(2 * X_IN, 3), "x", round(OPEN_H, 3))

# ---------------------------------------------------------------- frame
shell = []
hs, hd = SLOT / 2, RAIL_D / 2
for side in (-1, 1):
    xo, xi, xc = side * WIDTH / 2, side * X_IN, side * (WIDTH / 2 - 0.010)
    prof = [(xo, -hd), (xi, -hd), (xi, -hs), (xc, -hs), (xc, hs), (xi, hs), (xi, hd), (xo, hd)]
    if side > 0:
        prof.reverse()
    shell.append(extrude("Rail_L" if side < 0 else "Rail_R", prof, "z", 0.0, MOUTH_Z, frame_mat))

c = 0.022  # chamfer on the box's front edges
box_prof = [(BOX_Y0 + c, MOUTH_Z), (BOX_Y1, MOUTH_Z), (BOX_Y1, HEIGHT),
            (BOX_Y0 + c, HEIGHT), (BOX_Y0, HEIGHT - c), (BOX_Y0, MOUTH_Z + c)]
shell.append(extrude("RollerBox", box_prof, "x", -WIDTH / 2, WIDTH / 2, frame_mat))

# ---------------------------------------------------------------- curtain
SLAT_PROFILE = [(-0.0035, -0.0180), (-0.0058, -0.0120), (-0.0066, 0.0),
                (-0.0058, 0.0120), (-0.0035, 0.0180), (0.0016, 0.0180),
                (0.0024, 0.0060), (0.0024, -0.0060), (0.0016, -0.0180)]
k = SLAT_T / 0.009
SLAT_PROFILE = [(y * k, z) for (y, z) in SLAT_PROFILE]
BAR_PROFILE = [(-0.012, -BAR_H / 2), (-0.012, BAR_H / 2 - 0.008), (-0.006, BAR_H / 2),
               (0.006, BAR_H / 2), (0.012, BAR_H / 2 - 0.008), (0.012, -BAR_H / 2)]

def slat_matrix(p, beta):
    return Matrix.Translation((0.0, p.x, p.y)) @ Matrix.Rotation(beta, 4, "X")

closed = layout(0.0)

arm_data = bpy.data.armatures.new("ShutterRig")
arm = bpy.data.objects.new("ShutterRig", arm_data)
scene.collection.objects.link(arm)
bpy.context.view_layer.objects.active = arm
arm.select_set(True)
bpy.ops.object.mode_set(mode="EDIT")
for i, (p, beta) in enumerate(closed):
    b = arm_data.edit_bones.new("slat_%02d" % i)
    m = slat_matrix(p, beta)
    b.head = m @ Vector((0, 0, 0))
    b.tail = m @ Vector((0, 0, 0.02))
bpy.ops.object.mode_set(mode="OBJECT")

me = bpy.data.meshes.new("ShutterCurtain")
cur = bpy.data.objects.new("ShutterCurtain", me)
scene.collection.objects.link(cur)
me.materials.append(slat_mat)
me.materials.append(bar_mat)
for i in range(N):
    cur.vertex_groups.new(name="slat_%02d" % i)
bm = bmesh.new()
dl = bm.verts.layers.deform.verify()
for i, (p, beta) in enumerate(closed):
    bar = i == N - 1
    prof = BAR_PROFILE if bar else SLAT_PROFILE
    xf = slat_matrix(p, beta)
    rings = []
    for x in (-X_SLAT, X_SLAT):
        ring = []
        for (y, z) in prof:
            v = bm.verts.new(xf @ Vector((x, y, z)))
            v[dl][i] = 1.0
            ring.append(v)
        rings.append(ring)
    n = len(prof)
    fs = [bm.faces.new((rings[0][j], rings[0][(j + 1) % n], rings[1][(j + 1) % n], rings[1][j]))
          for j in range(n)]
    fs += [bm.faces.new(list(reversed(rings[0]))), bm.faces.new(rings[1])]
    for f in fs:
        f.material_index = 1 if bar else 0
bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
bm.to_mesh(me); bm.free()
cur.parent = arm
cur.modifiers.new("Armature", "ARMATURE").object = arm

# ---------------------------------------------------------------- bake clips
rest = {b.name: b.matrix_local.copy() for b in arm_data.bones}
closed_inv = [slat_matrix(*c).inverted() for c in closed]

def ease(x):
    return x * x * x * (x * (6 * x - 15) + 10)  # smootherstep

def bake(name, heights):
    act = bpy.data.actions.new(name)
    act.use_fake_user = True
    arm.animation_data_create()
    arm.animation_data.action = act
    for f, h in enumerate(heights):
        for i, (p, beta) in enumerate(layout(h)):
            pb = arm.pose.bones["slat_%02d" % i]
            pb.rotation_mode = "QUATERNION"
            r = rest[pb.name]
            pb.matrix_basis = r.inverted() @ slat_matrix(p, beta) @ closed_inv[i] @ r
            pb.keyframe_insert("location", frame=f + 1)
            pb.keyframe_insert("rotation_quaternion", frame=f + 1)
    return act

up = [OPEN_H * ease(f / FRAMES) for f in range(FRAMES + 1)]
down = list(reversed(up))
bake("Open", up)
bake("Close", down)
preview = bake("OpenClose", up + [OPEN_H] * HOLD + down[1:])
arm.animation_data.action = preview
scene.frame_start, scene.frame_end = 1, len(up) + HOLD + len(down) - 1

root = bpy.data.objects.new("RollingShutter", None)
scene.collection.objects.link(root)
for o in shell + [arm]:
    o.parent = root

os.makedirs(OUT, exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT, "rolling_shutter_door.blend"))
bpy.ops.object.select_all(action="SELECT")
bpy.ops.export_scene.fbx(
    filepath=os.path.join(OUT, "rolling_shutter_door.fbx"),
    use_selection=False, add_leaf_bones=False, bake_anim=True,
    bake_anim_use_all_actions=True, bake_anim_use_nla_strips=False,
    bake_anim_simplify_factor=0.0)
print("BUILD_OK")
