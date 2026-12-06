"""For the props a room layout uses: how each stands in the hideout (its turn in the scene, which keeps it upright), its
footprint and height that way up, and its shape as an .obj for a picture. From the game's files, like catalog.py:

    python tools/rooms/props.py [<pictures folder>]

Reads tools/rooms/props_list.json (a short name for each prop, its key, and which way its front faces) and writes
assets/rooms/props.json, which the mod lays the rooms out with: for each name, the key, the turn that stands it as the
scene has it but squared up to the axes (the scene has some a few degrees off), its size that way up, the middle of its
footprint and its bottom from its pivot, and its front, all in Unity's axes. With a pictures folder, an .obj of each
there too (Blender's axes: x, z, y, so up is up), for tools/rooms/sheet.py. Needs UnityPy.
"""
import json
import math
import os
import sys

import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler

DATA = r'F:\SPT\EscapeFromTarkov_Data'
HERE = os.path.dirname(os.path.abspath(__file__))
LIST = {k: v for k, v in json.load(open(os.path.join(HERE, 'props_list.json'))).items() if not k.startswith('_')}
OUT = sys.argv[1] if len(sys.argv) > 1 else None
if OUT:
    os.makedirs(OUT, exist_ok=True)

env = UnityPy.load(os.path.join(DATA, 'level161'), os.path.join(DATA, 'sharedassets161.assets'))
objects = {o.path_id: o for o in env.objects if o.type.name in ('GameObject', 'Transform', 'MeshFilter')}
nodes = {}
for pid, o in objects.items():
    if o.type.name != 'Transform':
        continue
    t = o.read()
    go = t.m_GameObject.read()
    nodes[pid] = {'name': go.m_Name, 'go': go, 'parent': t.m_Father.path_id, 'children': [c.path_id for c in t.m_Children],
                  'pos': (t.m_LocalPosition.x, t.m_LocalPosition.y, t.m_LocalPosition.z),
                  'rot': (t.m_LocalRotation.x, t.m_LocalRotation.y, t.m_LocalRotation.z, t.m_LocalRotation.w),
                  'scale': (t.m_LocalScale.x, t.m_LocalScale.y, t.m_LocalScale.z)}

TYPES = ['Vents', 'Security', 'WaterCloset', 'Stash', 'Generator', 'Heating', 'WaterCollector', 'MedStation', 'Kitchen',
         'RestSpace', 'Workbench', 'IntelligenceCenter', 'ShootingRange', 'Library', 'ScavCase', 'Illumination', 'PlaceOfFame',
         'AirFilteringUnit', 'SolarPower', 'BoozeGenerator', 'BitcoinFarm', 'ChristmasIllumination', 'EmergencyWall', 'Gym',
         'WeaponStand', 'WeaponStandSecondary', 'EquipmentPresetsStand', 'CircleOfCultists']
roots = {}
for pid, n in nodes.items():
    number = n['name'].split('_')[0]
    kids = [nodes[c]['name'] for c in n['children'] if c in nodes]
    if n['parent'] not in nodes and 'level1' in kids and number.isdigit() and int(number) < len(TYPES):
        roots[TYPES[int(number)]] = pid


def qmul(a, b):
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return (aw * bx + ax * bw + ay * bz - az * by, aw * by - ax * bz + ay * bw + az * bx,
            aw * bz + ax * by - ay * bx + az * bw, aw * bw - ax * bx - ay * by - az * bz)


def rot(q, v):
    x, y, z, w = q
    vx, vy, vz = v
    ix, iy, iz, iw = w * vx + y * vz - z * vy, w * vy + z * vx - x * vz, w * vz + x * vy - y * vx, -x * vx - y * vy - z * vz
    return (ix * w + iw * -x + iy * -z - iz * -y, iy * w + iw * -y + iz * -x - ix * -z, iz * w + iw * -z + ix * -y - iy * -x)


def find(key):
    """The transform HI's key names (Interiors.Items.cs Resolve: name#n is the nth of that name)."""
    area, *parts = key.split('/')
    t = roots[area]
    chain = [t]
    for part in parts:
        name, index = part, 0
        if '#' in part and part.rsplit('#', 1)[1].isdigit():
            name, index = part.rsplit('#', 1)[0], int(part.rsplit('#', 1)[1])
        hits = [c for c in nodes[t]['children'] if c in nodes and nodes[c]['name'] == name]
        t = hits[index]
        chain.append(t)
    return chain


def world_turn(chain):
    q, s = (0, 0, 0, 1), (1, 1, 1)
    for t in chain:
        q = qmul(q, nodes[t]['rot'])
        s = tuple(a * b for a, b in zip(s, nodes[t]['scale']))
    return q, s


def gather(pid, q, s, p, verts, faces, first):
    """Every mesh under this thing, turned and scaled as the scene has it, its pivot at 0."""
    n = nodes[pid]
    if not first:
        sp = tuple(a * b for a, b in zip(n['pos'], s))
        p = tuple(a + b for a, b in zip(p, rot(q, sp)))
        q = qmul(q, n['rot'])
        s = tuple(a * b for a, b in zip(s, n['scale']))
    low = n['name'].lower()
    skip = any(w in low for w in ('lod1', 'lod2', 'lod3', 'shadow', 'colider', 'collider', 'ballistic'))
    if not skip:
        for c in n['go'].m_Component:
            ptr = c.component if hasattr(c, 'component') else c
            o = objects.get(ptr.path_id)
            if o is None or o.type.name != 'MeshFilter':
                continue
            try:
                mesh = o.read().m_Mesh.read()
                h = MeshHandler(mesh)
                h.process()
                base = len(verts)
                for v in h.m_Vertices:
                    v = tuple(a * b for a, b in zip(v, s))
                    verts.append(tuple(a + b for a, b in zip(p, rot(q, v))))
                for tri in h.get_triangles():
                    for f in tri:
                        faces.append(tuple(base + i for i in f))
            except Exception as e:
                print('  (no mesh for', n['name'], e, ')', file=sys.stderr)
    for c in n['children']:
        if c in nodes:
            gather(c, q, s, p, verts, faces, False)


def footprint(verts):
    xs, zs = [v[0] for v in verts], [v[2] for v in verts]
    return (max(xs) - min(xs)) * (max(zs) - min(zs))


def yaw(degrees):
    """A turn about Unity's up (y), as a quaternion (x, y, z, w)."""
    half = math.radians(degrees) / 2
    return (0.0, math.sin(half), 0.0, math.cos(half))


def squared(verts):
    """The turn about the vertical (degrees, -45 to 45) that gives the footprint its smallest box: the scene has some off."""
    best, angle = None, 0.0
    for step in range(-90, 91):
        a = step / 2
        area = footprint([rot(yaw(a), v) for v in verts[::max(1, len(verts) // 400)]])
        if best is None or area < best - 1e-9:
            best, angle = area, a
    return angle


result = {}
for i, (name, entry) in enumerate(LIST.items()):
    key = entry['key']
    chain = find(key)
    q, s = world_turn(chain)
    verts, faces = [], []
    gather(chain[-1], q, s, (0, 0, 0), verts, faces, True)
    if not verts:
        print('nothing to see in', key, file=sys.stderr)
        continue
    # Squared up: turned about the vertical so its footprint lines up with x and z.
    angle = entry["yaw"] if "yaw" in entry else squared(verts)
    verts = [rot(yaw(angle), v) for v in verts]
    q = qmul(yaw(angle), q)
    lo = [min(v[k] for v in verts) for k in range(3)]
    hi = [max(v[k] for v in verts) for k in range(3)]
    result[name] = {'key': key, 'front': entry['front'], 'turn': [round(x, 6) for x in q],
                    'size': [round(h - l, 3) for h, l in zip(hi, lo)],
                    'middle': [round((hi[0] + lo[0]) / 2, 3), round((hi[2] + lo[2]) / 2, 3)], 'bottom': round(lo[1], 3)}
    if OUT:
        with open(os.path.join(OUT, f'{i}.obj'), 'w') as f:
            for v in verts:
                f.write(f'v {v[0]:.4f} {v[2]:.4f} {v[1]:.4f}\n')
            for a, b, c in faces:
                f.write(f'f {a + 1} {c + 1} {b + 1}\n')
    r = result[name]
    print(f'{name}: {r["size"][0]:.2f} x {r["size"][2]:.2f}, {r["size"][1]:.2f} high (squared by {angle:+.1f} degrees)', file=sys.stderr)

dest = os.path.join(HERE, '..', '..', 'assets', 'rooms')
os.makedirs(dest, exist_ok=True)
with open(os.path.join(dest, 'props.json'), 'w', encoding='utf-8', newline='\n') as f:
    json.dump(result, f, indent=1)
if OUT:
    # For sheet.py: each one's picture, and its middle as x, y, z.
    pictures = {name: {'obj': f'{i}.obj', 'size': r['size'], 'middle': [r['middle'][0], (r['size'][1]) / 2 + r['bottom'], r['middle'][1]], 'front': r['front']}
                for name, r in result.items() for i in [list(LIST).index(name)]}
    json.dump(pictures, open(os.path.join(OUT, 'props.json'), 'w'), indent=1)


