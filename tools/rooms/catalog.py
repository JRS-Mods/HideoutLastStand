"""Lists the hideout's things as Hideout Interiors names them, with their sizes, from the game's own files:

    python tools/rooms/catalog.py [game data folder] > tools/rooms/catalog.tsv

The hideout is scene 161 (Assets/Content/Locations/bunker/bunker_2.unity: level161, with its meshes in
sharedassets161.assets). Hideout Interiors names a thing by its area and its path under that area's root, for example
"RestSpace/level3/highlight_transform/sofa_modul_1" (Interiors.Items.cs, Resolve). Each line here is that key, then the
thing's size in metres (x across, y up, z through, in its own space), then where its middle is above its own origin.
Needs UnityPy.
"""
import os
import sys
import math
import UnityPy

DATA = sys.argv[1] if len(sys.argv) > 1 else r'F:\SPT\EscapeFromTarkov_Data'
env = UnityPy.load(os.path.join(DATA, 'level161'), os.path.join(DATA, 'sharedassets161.assets'))

objects = {}
transforms = {}
for o in env.objects:
    if o.type.name in ('GameObject', 'Transform', 'MeshFilter', 'MonoBehaviour'):
        objects[o.path_id] = o


def read(path_id):
    o = objects.get(path_id)
    return o.read() if o is not None else None


# Every transform: its game object's name, its parent, its children, and its place, turn and scale.
nodes = {}
for pid, o in objects.items():
    if o.type.name != 'Transform':
        continue
    t = o.read()
    go = t.m_GameObject.read()
    nodes[pid] = {
        'name': go.m_Name, 'go': go, 'parent': t.m_Father.path_id, 'children': [c.path_id for c in t.m_Children],
        'pos': (t.m_LocalPosition.x, t.m_LocalPosition.y, t.m_LocalPosition.z),
        'rot': (t.m_LocalRotation.x, t.m_LocalRotation.y, t.m_LocalRotation.z, t.m_LocalRotation.w),
        'scale': (t.m_LocalScale.x, t.m_LocalScale.y, t.m_LocalScale.z),
    }


def components(node):
    out = []
    for c in node['go'].m_Component:
        ptr = c.component if hasattr(c, 'component') else c
        o = objects.get(ptr.path_id)
        if o is not None:
            out.append(o)
    return out


def script_name(o):
    try:
        mb = o.read()
        return mb.m_Script.read().m_ClassName
    except Exception:
        return ''


# The areas: each is a root named for its type's number ("13_library" is the Library), with a child for each level.
TYPES = ['Vents', 'Security', 'WaterCloset', 'Stash', 'Generator', 'Heating', 'WaterCollector', 'MedStation', 'Kitchen',
         'RestSpace', 'Workbench', 'IntelligenceCenter', 'ShootingRange', 'Library', 'ScavCase', 'Illumination', 'PlaceOfFame',
         'AirFilteringUnit', 'SolarPower', 'BoozeGenerator', 'BitcoinFarm', 'ChristmasIllumination', 'EmergencyWall', 'Gym',
         'WeaponStand', 'WeaponStandSecondary', 'EquipmentPresetsStand', 'CircleOfCultists']
areas = {}
for pid, n in nodes.items():
    kids = [nodes[c]['name'] for c in n['children'] if c in nodes]
    number = n['name'].split('_')[0]
    if n['parent'] not in nodes and 'level1' in kids and number.isdigit() and int(number) < len(TYPES):
        areas[pid] = TYPES[int(number)]


def quat_mul(a, b):
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return (aw * bx + ax * bw + ay * bz - az * by, aw * by - ax * bz + ay * bw + az * bx,
            aw * bz + ax * by - ay * bx + az * bw, aw * bw - ax * bx - ay * by - az * bz)


def rotate(q, v):
    x, y, z, w = q
    vx, vy, vz = v
    ix, iy, iz, iw = w * vx + y * vz - z * vy, w * vy + z * vx - x * vz, w * vz + x * vy - y * vx, -x * vx - y * vy - z * vz
    return (ix * w + iw * -x + iy * -z - iz * -y, iy * w + iw * -y + iz * -x - ix * -z, iz * w + iw * -z + ix * -y - iy * -x)


def bounds(pid, q=(0, 0, 0, 1), p=(0, 0, 0), s=(1, 1, 1), first=True, out=None):
    """The corners of every mesh under this thing, in this thing's own space."""
    out = [] if out is None else out
    n = nodes[pid]
    if not first:
        sp = (n['pos'][0] * s[0], n['pos'][1] * s[1], n['pos'][2] * s[2])
        p = tuple(a + b for a, b in zip(p, rotate(q, sp)))
        q = quat_mul(q, n['rot'])
        s = tuple(a * b for a, b in zip(s, n['scale']))
    for c in components(n):
        if c.type.name != 'MeshFilter':
            continue
        try:
            mesh = c.read().m_Mesh.read()
        except Exception:
            continue
        box = mesh.m_LocalAABB
        cx, cy, cz = box.m_Center.x, box.m_Center.y, box.m_Center.z
        ex, ey, ez = box.m_Extent.x, box.m_Extent.y, box.m_Extent.z
        for i in range(8):
            v = (cx + (ex if i & 1 else -ex), cy + (ey if i & 2 else -ey), cz + (ez if i & 4 else -ez))
            v = (v[0] * s[0], v[1] * s[1], v[2] * s[2])
            out.append(tuple(a + b for a, b in zip(p, rotate(q, v))))
    for child in n['children']:
        if child in nodes:
            bounds(child, q, p, s, False, out)
    return out


def named(parent, child):
    """A child's name as Hideout Interiors has it: with #n when it's the nth (from 0) of that name before it."""
    name = nodes[child]['name']
    same = 0
    for c in nodes[parent]['children']:
        if c == child:
            break
        if c in nodes and nodes[c]['name'] == name:
            same += 1
    return name if same == 0 else f'{name}#{same}'


print('# key	size x	size y	size z	middle x	middle y	middle z')
for pid, area_type in sorted(areas.items(), key=lambda a: a[1]):
    def walk(parent, child, path, depth):
        here = path + '/' + named(parent, child) if path else named(parent, child)
        # A thing HI offers: under a level's group (highlight_transform, immediate_enable), or a group in that (PROPS).
        if depth >= 2:
            corners = bounds(child)
            if corners:
                lo = [min(c[i] for c in corners) for i in range(3)]
                hi = [max(c[i] for c in corners) for i in range(3)]
                size = [h - l for h, l in zip(hi, lo)]
                mid = [(h + l) / 2 for h, l in zip(hi, lo)]
                if max(size) > .05:
                    print(f'{area_type}/{here}	' + '	'.join(f'{v:.2f}' for v in size + mid))
        if depth < 3:
            for g in nodes[child]['children']:
                if g in nodes:
                    walk(child, g, here, depth + 1)

    for child in nodes[pid]['children']:
        if child in nodes and nodes[child]['name'].startswith('level'):
            walk(pid, child, '', 0)
