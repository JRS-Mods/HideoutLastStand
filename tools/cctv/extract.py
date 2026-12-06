"""Pulls the game's own security camera (Security_Camera_01, from a map scene) out of your Tarkov install into the mod's
model format: assets/models\cctv_cam.mesh and cctv_cam_base.jpg. Needs UnityPy. Args: [game data folder] [level file]."""
import sys, os, struct, re
import UnityPy
from array import array

data = sys.argv[1] if len(sys.argv) > 1 else r"F:\SPT\EscapeFromTarkov_Data"
level = sys.argv[2] if len(sys.argv) > 2 else "level79"
out = os.path.join(os.path.dirname(__file__), "..", "..", "assets", "models")
env = UnityPy.load(os.path.join(data, level))
go = None
for obj in env.objects:
    if obj.type.name == "GameObject":
        g = obj.read()
        if g.m_Name == "Security_Camera_01_LOD0": go = g; break
if go is None: sys.exit("No Security_Camera_01_LOD0 in " + level)
mesh = material = None
for comp in go.m_Components:
    c = (comp.component if hasattr(comp, "component") else comp).read()
    t = type(c).__name__
    if t == "MeshFilter": mesh = c.m_Mesh.read()
    if t == "MeshRenderer": material = c.m_Materials[0].read()
print("mesh", mesh.m_Name, "material", material.m_Name)
# The mesh, through UnityPy's OBJ export (positions, normals, uvs, faces).
obj_text = mesh.export()
vs, ns, ts, faces = [], [], [], []
for line in obj_text.splitlines():
    p = line.split()
    if not p: continue
    if p[0] == "v": vs.append(tuple(map(float, p[1:4])))
    elif p[0] == "vn": ns.append(tuple(map(float, p[1:4])))
    elif p[0] == "vt": ts.append(tuple(map(float, p[1:3])))
    elif p[0] == "f": faces.append([tuple(int(x) if x else 0 for x in q.split("/")) for q in p[1:]])
seen = {}
positions, normals, tangents, coords, triangles = array("f"), array("f"), array("f"), array("f"), array("i")
for f in faces:
    idx = []
    for (vi, ti, ni) in f:
        key = (vi, ti, ni)
        if key not in seen:
            seen[key] = len(seen)
            x, y, z = vs[vi - 1]
            # OBJ export mirrors x for Unity's handedness: put it back.
            positions.extend((-x, y, z))
            nx, ny, nz = ns[ni - 1] if ni else (0, 1, 0)
            normals.extend((-nx, ny, nz))
            tangents.extend((1, 0, 0, 1))
            u, v = ts[ti - 1] if ti else (0, 0)
            coords.extend((u, v))
        idx.append(seen[key])
    for i in range(1, len(idx) - 1):
        # The mirror flips the winding too.
        triangles.extend((idx[0], idx[i + 1], idx[i]))
ys = positions[1::3]; xs = positions[0::3]; zs = positions[2::3]
print(f"{len(seen)} vertices, {len(triangles)//3} triangles, size x {min(xs):.3f}..{max(xs):.3f} y {min(ys):.3f}..{max(ys):.3f} z {min(zs):.3f}..{max(zs):.3f}")
with open(os.path.join(out, "cctv_cam.mesh"), "wb") as f:
    f.write(struct.pack("<ii3f", len(seen), len(triangles), 0.0, max(ys), 0.0))
    for part in (positions, normals, tangents, coords, triangles): part.tofile(f)
# Its picture.
props = material.m_SavedProperties.m_TexEnvs
for name, env_ in props:
    key = name if isinstance(name, str) else getattr(name, "name", str(name))
    if key == "_MainTex" and env_.m_Texture:
        tex = env_.m_Texture.read()
        img = tex.image.convert("RGB")
        img.save(os.path.join(out, "cctv_cam_base.jpg"), quality=92)
        print("texture", tex.m_Name, img.size)
