using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.Hideout;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace HideoutSiege
{
    /// <summary>
    /// The tablet's map page: the hideout's floor plan, drawn from the floor the siege walked (so it has your rooms as they
    /// are, bought ones included), its walls outlined and a 5 m grid on it, with the rooms and areas named. On it: the front
    /// door and the inner doors, the shutters (amber while down), your cameras with what each one sees (click one to watch
    /// it), yourselves, anyone of theirs a
    /// working camera can see, and where they last got in. The wheel zooms, dragging moves it about, and the buttons fit it
    /// to the hideout or follow you. Drawn as a siege starts; a siege in your own hideout keeps it, with what was placed,
    /// to show in a raid.
    /// </summary>
    internal static class SiegePlan
    {
        private sealed class Kept
        {
            public float MinX, MaxZ, Scale;
            public float[] Door;
            // Where you live, without the range's far end: what the page fits to first (min x, min z, max x, max z).
            public float[] Core;
            // x, z, the way it looks (degrees from north), 1 if it's on a wall.
            public List<float[]> Cameras = new List<float[]>();
            // x, z.
            public List<float[]> Sensors = new List<float[]>();
            // x, z, the way through the doorway (degrees from north).
            public List<float[]> Shutters = new List<float[]>();
            public List<float[]> Doors = new List<float[]>();
            public List<Label> Labels = new List<Label>();
        }

        private sealed class Label
        {
            public float X, Z;
            public string Text;
            public bool Room;
        }

        private const int Size = 1024;
        private const float MostPixelsAMetre = 14f, SensorRange = 6f, CameraReach = 14f;
        private static Texture2D plan, cone, ring;
        private static Kept kept;
        private static bool drawn, live;

        // The view: its middle in the world (x, z), and how far in it's zoomed from fitting the hideout.
        private static Vector2 centre;
        private static float zoom = 1f, metresAPixel = .1f;
        private static bool follow, placed;

        private static string Folder => Path.Combine(BepInEx.Paths.ConfigPath, "HideoutSiege");

        internal static void RaidStarted()
        {
            if (plan != null) Object.Destroy(plan);
            plan = null;
            kept = null;
            drawn = live = placed = follow = false;
            zoom = 1f;
            try
            {
                string picture = Path.Combine(Folder, "plan.png"), about = Path.Combine(Folder, "plan.json");
                if (!File.Exists(picture) || !File.Exists(about)) return;
                kept = JsonConvert.DeserializeObject<Kept>(File.ReadAllText(about));
                plan = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "Hideout Siege plan", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                if (kept == null || !ImageConversion.LoadImage(plan, File.ReadAllBytes(picture))) { Object.Destroy(plan); plan = null; kept = null; }
            }
            catch (Exception e) { plan = null; kept = null; Plugin.Log.LogWarning("[siege] Couldn't read the kept floor plan: " + e.Message); }
        }

        /// <summary>In a siege, once the floor's been walked: draws the plan, the once.</summary>
        internal static void Update()
        {
            if (drawn || !SiegeLauncher.InSiege || (SiegeState.Phase != SiegePhase.Prep && SiegeState.Phase != SiegePhase.Fighting)) return;
            drawn = true;
            try { Make(); }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't draw the floor plan: " + e); }
        }

        // ---- the picture -----------------------------------------------------------------------------------------------

        private static void Make()
        {
            var floor = NavMesh.CalculateTriangulation();
            if (floor.vertices == null || floor.vertices.Length < 3) return;
            float minX = floor.vertices.Min(v => v.x) - 1.5f, maxX = floor.vertices.Max(v => v.x) + 1.5f, minZ = floor.vertices.Min(v => v.z) - 1.5f, maxZ = floor.vertices.Max(v => v.z) + 1.5f;
            float scale = Mathf.Min(MostPixelsAMetre, Size / Mathf.Max(maxX - minX, maxZ - minZ));
            int w = Mathf.Clamp(Mathf.CeilToInt((maxX - minX) * scale), 8, Size), h = Mathf.Clamp(Mathf.CeilToInt((maxZ - minZ) * scale), 8, Size);
            var walked = new bool[w * h];
            Vector2 At(Vector3 v) => new Vector2((v.x - minX) * scale, (v.z - minZ) * scale);
            for (int i = 0; i + 2 < floor.indices.Length; i += 3)
            {
                Vector2 a = At(floor.vertices[floor.indices[i]]), b = At(floor.vertices[floor.indices[i + 1]]), c = At(floor.vertices[floor.indices[i + 2]]);
                float area = (b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y);
                if (Mathf.Abs(area) < 1e-5f) continue;
                int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x)))), x1 = Mathf.Min(w - 1, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y)))), y1 = Mathf.Min(h - 1, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float px = x + .5f, py = y + .5f;
                        float u = ((b.x - a.x) * (py - a.y) - (px - a.x) * (b.y - a.y)) / area, v = ((px - a.x) * (c.y - a.y) - (c.x - a.x) * (py - a.y)) / area;
                        // A little over the edges, so neighbouring pieces of floor meet.
                        if (u >= -.03f && v >= -.03f && u + v <= 1.03f) walked[y * w + x] = true;
                    }
            }
            // The floor, a faint line every 5 m on it, and the walls: the edge of the floor, drawn just outside it.
            var pixels = new Color32[w * h];
            Color32 ground = new Color32(52, 64, 57, 255), grid = new Color32(62, 76, 68, 255), wall = new Color32(178, 194, 180, 255);
            bool Walked(int x, int y) => x >= 0 && y >= 0 && x < w && y < h && walked[y * w + x];
            float step = 5f * scale;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (walked[y * w + x])
                    {
                        float gx = (x + minX * scale) % step, gy = (y + minZ * scale) % step;
                        if (gx < 0f) gx += step;
                        if (gy < 0f) gy += step;
                        pixels[y * w + x] = gx < 1f || gy < 1f ? grid : ground;
                    }
                    else if (Walked(x - 1, y) || Walked(x + 1, y) || Walked(x, y - 1) || Walked(x, y + 1) || Walked(x - 1, y - 1) || Walked(x + 1, y + 1) || Walked(x - 1, y + 1) || Walked(x + 1, y - 1))
                        pixels[y * w + x] = wall;
                }
            if (plan != null) Object.Destroy(plan);
            plan = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "Hideout Siege plan", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            plan.SetPixels32(pixels);
            plan.Apply();
            kept = new Kept { MinX = minX, MaxZ = maxZ, Scale = scale, Door = new[] { SiegeBreach.Doorway.x, SiegeBreach.Doorway.z } };
            Things(kept);
            Names(kept);
            kept.Core = Core(kept, minX, minZ, maxX, maxZ);
            live = true;
            placed = false;
            Plugin.Log.LogInfo($"[siege] Drew the floor plan for the tablet: {w} by {h} ({scale:F1} px a metre), {floor.indices.Length / 3} pieces of floor, {kept.Labels.Count} names, {kept.Cameras.Count} cameras, {kept.Sensors.Count} sensors, {kept.Shutters.Count} shutters.");
            if (!SiegeOwner.IsMe) return;
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllBytes(Path.Combine(Folder, "plan.png"), ImageConversion.EncodeToPNG(plan));
                File.WriteAllText(Path.Combine(Folder, "plan.json"), JsonConvert.SerializeObject(kept));
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't keep the floor plan: " + e.Message); }
        }

        private static float Yaw(Vector3 way) => Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg;

        // What's placed: the cameras (and which way they look), the sensors, the shutters and the inner doors.
        private static void Things(Kept k)
        {
            foreach (var camera in SiegeCctv.Cameras.Where(c => c != null))
            {
                var (eye, look) = SiegeCctv.View(camera);
                k.Cameras.Add(new[] { eye.x, eye.z, Yaw(look * Vector3.forward), SiegeCctv.OnWall(camera) ? 1f : 0f });
            }
            foreach (var shutter in SiegeShutters.All.Where(s => s != null)) k.Shutters.Add(new[] { shutter.position.x, shutter.position.z, Yaw(shutter.forward) });
            try { foreach (var (_, at) in SiegeBreach.InnerDoors()) k.Doors.Add(new[] { at.x, at.z }); }
            catch (Exception) { }
        }

        // The rooms Hideout Extensions has built, and the hideout's areas that are built, by name, where they are.
        private static void Names(Kept k)
        {
            try
            {
                foreach (var room in SiegeRooms.Shapes())
                {
                    if (string.IsNullOrEmpty(room.Name) || room.Name.IndexOf("tunnel", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    var middle = (room.Min + room.Max) / 2f;
                    k.Labels.Add(new Label { X = middle.x, Z = middle.y, Text = room.Name, Room = true });
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't name the rooms on the plan: " + e.Message); }
            try
            {
                var levels = HideoutCopy.Levels();
                var seen = new HashSet<EAreaType>();
                foreach (var area in Object.FindObjectsOfType<HideoutArea>())
                {
                    var type = area?.AreaTemplate?.Type;
                    if (type == null || !seen.Add(type.Value)) continue;
                    if (!SiegeAreas.Ours(type.Value) && (!levels.TryGetValue(type.Value, out int level) || level < 1)) continue;
                    var at = Middle(area);
                    k.Labels.Add(new Label { X = at.x, Z = at.z, Text = AreaName(type.Value) });
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't name the areas on the plan: " + e.Message); }
        }

        // The middle of what an area shows, or where it stands if it shows nothing.
        internal static Vector3 Middle(HideoutArea area)
        {
            Bounds? all = null;
            foreach (var r in area.GetComponentsInChildren<Renderer>())
            {
                if (r == null || !r.enabled || r.bounds.size.x > 14f || r.bounds.size.z > 14f) continue;
                if (all.HasValue) { var b = all.Value; b.Encapsulate(r.bounds); all = b; }
                else all = r.bounds;
            }
            return all.HasValue && all.Value.size.x < 20f && all.Value.size.z < 20f ? all.Value.center : area.transform.position;
        }

        internal static string AreaName(EAreaType type)
        {
            if (SiegeAreas.Ours(type)) return SiegeAreas.Name(type);
            string key = "hideout_area_" + (int)type + "_name", name = null;
            try { name = key.Localized(); }
            catch (Exception) { }
            if (string.IsNullOrEmpty(name) || name == key)
                name = System.Text.RegularExpressions.Regex.Replace(type.ToString(), "(?<=[a-z])(?=[A-Z])", " ");
            return name;
        }

        // The part of the plan you live in: the named places, the doors and what's placed, and the front door, with a margin.
        private static float[] Core(Kept k, float minX, float minZ, float maxX, float maxZ)
        {
            var points = new List<Vector2> { new Vector2(k.Door[0], k.Door[1]) };
            points.AddRange(k.Labels.Select(l => new Vector2(l.X, l.Z)));
            points.AddRange(k.Cameras.Concat(k.Sensors).Concat(k.Shutters).Concat(k.Doors).Select(p => new Vector2(p[0], p[1])));
            // Not the long room the range has become: its far end stretches the page into a strip.
            points.RemoveAll(p => p.x < minX || p.x > maxX || p.y < minZ || p.y > maxZ);
            if (points.Count < 2) return new[] { minX, minZ, maxX, maxZ };
            float x0 = points.Min(p => p.x) - 5f, x1 = points.Max(p => p.x) + 5f, z0 = points.Min(p => p.y) - 5f, z1 = points.Max(p => p.y) + 5f;
            return new[] { Mathf.Max(minX, x0), Mathf.Max(minZ, z0), Mathf.Min(maxX, x1), Mathf.Min(maxZ, z1) };
        }

        // ---- moving it about -----------------------------------------------------------------------------------------

        internal static void Zoom(float wheel)
        {
            zoom = Mathf.Clamp(zoom * (wheel > 0f ? 1.3f : 1f / 1.3f), .3f, 8f);
        }

        internal static void Drag(Vector2 by)
        {
            if (by.sqrMagnitude < .01f) return;
            follow = false;
            centre.x -= by.x * metresAPixel;
            centre.y += by.y * metresAPixel;
        }

        private static void Fit()
        {
            if (kept == null) return;
            var core = kept.Core != null && kept.Core.Length == 4 ? kept.Core : null;
            centre = core != null ? new Vector2((core[0] + core[2]) / 2f, (core[1] + core[3]) / 2f)
                : new Vector2(kept.MinX + plan.width / kept.Scale / 2f, kept.MaxZ - plan.height / kept.Scale / 2f);
            zoom = 1f;
            follow = false;
        }

        // ---- the page ---------------------------------------------------------------------------------------------------

        private static readonly Color Blue = new Color(.45f, .75f, 1f, 1f), Grey = new Color(.5f, .52f, .5f, 1f), Green = new Color(.5f, .95f, .5f, 1f), Red = new Color(1f, .35f, .28f, 1f);
        private static readonly List<Rect> labelled = new List<Rect>();
        private static GUIStyle small, big;
        // Who of theirs a camera can see (worked out a few times a second), and when it was.
        private static readonly List<Vector3> seen = new List<Vector3>();
        private static float nextLook;

        internal static void Draw(float w, float h, float u, bool siege, GUIStyle left, GUIStyle middle)
        {
            if (plan == null || kept == null)
            {
                SiegeUi.Text(new Rect(0, 0, w, h), Loc.T("tablet.noPlan"), middle, 16f * u, new Color(.55f, .6f, .56f, 1f));
                return;
            }
            Textures();
            if (small == null) { small = SiegeUi.Style(TextAnchor.MiddleLeft, false); big = SiegeUi.Style(TextAnchor.MiddleCenter, true); }
            bool current = siege && live;
            float foot = 34f * u;
            var box = new Rect(0, 0, w, h - foot);
            SiegeUi.Fill(box, new Color(.03f, .045f, .04f, 1f));
            var core = kept.Core != null && kept.Core.Length == 4 ? kept.Core
                : new[] { kept.MinX, kept.MaxZ - plan.height / kept.Scale, kept.MinX + plan.width / kept.Scale, kept.MaxZ };
            float fitted = Mathf.Max((core[2] - core[0]) / box.width, (core[3] - core[1]) / box.height) * 1.08f;
            if (!placed) { placed = true; Fit(); }
            metresAPixel = fitted / zoom;
            var me = Singleton<GameWorld>.Instance?.MainPlayer;
            if (follow && me != null && current) centre = new Vector2(me.Position.x, me.Position.z);

            // What of the picture's in view.
            float worldW = box.width * metresAPixel, worldH = box.height * metresAPixel;
            float planW = plan.width / kept.Scale, planH = plan.height / kept.Scale, planMinZ = kept.MaxZ - planH;
            var uv = new Rect((centre.x - worldW / 2f - kept.MinX) / planW, (centre.y - worldH / 2f - planMinZ) / planH, worldW / planW, worldH / planH);
            GUI.color = Color.white;
            GUI.DrawTextureWithTexCoords(box, plan, uv);

            Vector2 On(float x, float z) => new Vector2(box.x + box.width / 2f + (x - centre.x) / metresAPixel, box.y + box.height / 2f + (centre.y - z) / metresAPixel);
            bool InView(Vector2 p, float margin = 0f) => p.x > box.x - margin && p.x < box.xMax + margin && p.y > box.y - margin && p.y < box.yMax + margin;
            float pixelsAMetre = 1f / metresAPixel;
            labelled.Clear();

            GUI.BeginGroup(box);
            try
            {
                // Names first, under everything else: the rooms big and faint, the areas small.
                foreach (var l in kept.Labels.Where(l => l.Room))
                {
                    var p = On(l.X, l.Z);
                    if (InView(p, 100f)) Name(p, Loc.Upper(l.Text), big, 13f * u, new Color(.8f, .86f, .8f, .32f), true);
                }
                if (zoom > .7f)
                    foreach (var l in kept.Labels.Where(l => !l.Room))
                    {
                        var p = On(l.X, l.Z);
                        if (InView(p, 60f)) Name(p, l.Text, small, 10.5f * u, new Color(.78f, .82f, .76f, .75f), false);
                    }

                // The cameras' view, under the marks.
                var cameras = new List<(Vector2 At, float Yaw, bool Working, int Index)>();
                for (int i = 0; i < kept.Cameras.Count; i++)
                {
                    var c = kept.Cameras[i];
                    bool working = !current || (i < SiegeCctv.Cameras.Count && SiegeCctv.Working(SiegeCctv.Cameras[i]));
                    var p = On(c[0], c[1]);
                    cameras.Add((p, c.Length > 2 ? c[2] : 0f, working, i));
                    if (!working || !InView(p, CameraReach * pixelsAMetre)) continue;
                    float r = CameraReach * pixelsAMetre;
                    var before = GUI.matrix;
                    GUIUtility.RotateAroundPivot(c.Length > 2 ? c[2] : 0f, p);
                    GUI.color = new Color(Blue.r, Blue.g, Blue.b, .3f);
                    GUI.DrawTexture(new Rect(p.x - r, p.y - r, r * 2f, r * 2f), cone);
                    GUI.matrix = before;
                }

                // The doors and the shutters.
                foreach (var d in kept.Doors)
                {
                    var p = On(d[0], d[1]);
                    if (InView(p)) Square(p, 5f * u, new Color(.75f, .78f, .74f, .7f));
                }
                for (int i = 0; i < kept.Shutters.Count; i++)
                {
                    var s = kept.Shutters[i];
                    var p = On(s[0], s[1]);
                    if (!InView(p, 20f)) continue;
                    bool down = current && i < SiegeShutters.All.Count && SiegeShutters.All[i] != null && !SiegeShutters.IsOpen(SiegeShutters.All[i]);
                    bool gone = current && i < SiegeShutters.All.Count && (SiegeShutters.All[i] == null || !SiegeShutters.All[i].gameObject.activeInHierarchy);
                    if (gone) continue;
                    // A bar across the doorway: as wide as a door, thick when down.
                    float long_ = Mathf.Max(6f * u, 1.1f * pixelsAMetre), thick = (down ? 4f : 2f) * u;
                    var before = GUI.matrix;
                    GUIUtility.RotateAroundPivot(s[2], p);
                    SiegeUi.Fill(new Rect(p.x - long_ / 2f, p.y - thick / 2f, long_, thick), down ? SiegeTablet.Accent : new Color(.7f, .66f, .5f, .55f));
                    GUI.matrix = before;
                }
                if (kept.Door != null && kept.Door.Length == 2)
                {
                    var p = On(kept.Door[0], kept.Door[1]);
                    if (InView(p, 80f)) { Square(p, 9f * u, Color.white); Name(p + new Vector2(10f * u, 0f), Loc.T("place.frontDoor"), small, 11f * u, Color.white, false, false); }
                }

                // The cameras themselves.
                int hovered = -1;
                var mouse = Event.current.mousePosition;
                foreach (var (p, _, working, i) in cameras)
                {
                    if (!InView(p)) continue;
                    bool over = working && current && (mouse - p).sqrMagnitude < (12f * u) * (12f * u);
                    if (over) hovered = i;
                    Dot(p, (over ? 12f : 9f) * u, working ? Blue : Grey);
                    if (zoom > .6f || over) Name(p + new Vector2(8f * u, -9f * u), over ? Loc.T("map.watch", Loc.T("cam.number", (i + 1).ToString("00"))) : Loc.T("cam.number", (i + 1).ToString("00")), small, 10.5f * u, working ? Blue : Grey, false, over);
                }
                if (hovered >= 0 && Event.current.type == EventType.MouseDown && Event.current.button == 0 && hovered < SiegeCctv.Cameras.Count)
                {
                    Event.current.Use();
                    SiegeTablet.Watch(SiegeCctv.Cameras[hovered]);
                }

                if (current)
                {
                    // Anyone of theirs a working camera can see.
                    Look();
                    foreach (var at in seen)
                    {
                        var p = On(at.x, at.z);
                        if (InView(p)) Dot(p, 9f * u, new Color(Red.r, Red.g, Red.b, .7f + .3f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 5f))));
                    }
                    // You and yours: a dot, and you a short line the way you're looking.
                    foreach (var defender in SiegeDirector.Defenders())
                    {
                        if (defender == null) continue;
                        var p = On(defender.Position.x, defender.Position.z);
                        if (!InView(p)) continue;
                        if (defender == me)
                        {
                            var look = me.LookDirection;
                            var flat = new Vector2(look.x, -look.z).normalized;
                            for (int i = 1; i <= 5; i++) Dot(p + flat * (i * 4.5f * u), (7f - i) * u, Green);
                        }
                        Dot(p, (defender == me ? 12f : 9f) * u, Green);
                    }
                    // Where they last got in, while the HUD's marker would be up.
                    var parts = SiegeState.Get("breach").Split('|');
                    if (parts.Length >= 5 && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float bx) && float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float bz))
                    {
                        var p = On(bx, bz);
                        if (InView(p, 80f))
                        {
                            Dot(p, 13f * u, new Color(1f, .42f, .32f, .6f + .4f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 4f))));
                            Name(p + new Vector2(10f * u, 0f), Loc.Upper(parts[4]), small, 11f * u, Red, false, false);
                        }
                    }
                }

                // North, and how far 5 m is.
                SiegeUi.Text(new Rect(box.width - 40f * u, 8f * u, 30f * u, 20f * u), "N", SiegeTablet.middle, 14f * u, SiegeTablet.Ink);
                SiegeUi.Fill(new Rect(box.width - 26f * u, 28f * u, 2f * u, 14f * u), SiegeTablet.Ink);
                float five = 5f * pixelsAMetre;
                float bar = five < 30f * u ? five * 4f : five > 160f * u ? five / 5f : five;
                string barText = five < 30f * u ? "20 m" : five > 160f * u ? "1 m" : "5 m";
                SiegeUi.Fill(new Rect(14f * u, box.height - 16f * u, bar, 3f * u), SiegeTablet.Ink);
                SiegeUi.Text(new Rect(14f * u, box.height - 36f * u, 80f * u, 18f * u), barText, SiegeTablet.left, 11f * u, SiegeTablet.Ink);
            }
            finally { GUI.EndGroup(); }

            // Along the bottom: what the colours are, and the buttons.
            float by = box.yMax + 5f * u, bh = foot - 8f * u, bxr = w;
            void Button(string words, float bw, Action does)
            {
                bxr -= bw;
                var r = new Rect(bxr, by, bw, bh);
                bool over = r.Contains(Event.current.mousePosition);
                if (over && Event.current.type == EventType.MouseDown && Event.current.button == 0) { Event.current.Use(); does(); }
                SiegeUi.Fill(r, new Color(1f, 1f, 1f, over ? .13f : .06f));
                SiegeUi.Text(r, words, SiegeTablet.middle, 13f * u, over ? SiegeTablet.Ink : SiegeTablet.Dim);
                bxr -= 6f * u;
            }
            if (current) Button(Loc.T("tablet.mapMe"), 80f * u, () => { follow = true; if (zoom < 1.8f) zoom = 2.2f; });
            Button(Loc.T("map.fit"), 60f * u, Fit);
            Button("-", bh * 1.4f, () => Zoom(-1f));
            Button("+", bh * 1.4f, () => Zoom(1f));
            float lx = 10f * u;
            void Key(Color colour, string words)
            {
                small.fontSize = Mathf.Max(8, Mathf.RoundToInt(10.5f * u));
                float tw = small.CalcSize(new GUIContent(words)).x;
                if (lx + 14f * u + tw > bxr - 8f * u) return;
                Dot(new Vector2(lx + 4f * u, by + bh / 2f), 8f * u, colour);
                SiegeUi.Text(new Rect(lx + 11f * u, by, tw + 4f, bh), words, small, 10.5f * u, SiegeTablet.Dim);
                lx += 11f * u + tw + 14f * u;
            }
            if (!current) { SiegeUi.Text(new Rect(lx, by, 200f * u, bh), Loc.T("map.kept"), small, 10.5f * u, SiegeTablet.Accent); small.fontSize = Mathf.Max(8, Mathf.RoundToInt(10.5f * u)); lx += small.CalcSize(new GUIContent(Loc.T("map.kept"))).x + 16f * u; }
            if (current) Key(Green, Loc.T("map.you"));
            Key(Blue, Loc.T("map.cameras"));
            Key(SiegeTablet.Accent, Loc.T("map.shutters"));
            if (current) Key(Red, Loc.T("map.seen"));
            GUI.color = Color.white;
        }

        private static void Dot(Vector2 at, float size, Color colour)
        {
            GUI.color = new Color(0f, 0f, 0f, colour.a * .8f);
            GUI.DrawTexture(new Rect(at.x - size / 2f - 1.5f, at.y - size / 2f - 1.5f, size + 3f, size + 3f), SiegeUi.Dot);
            GUI.color = colour;
            GUI.DrawTexture(new Rect(at.x - size / 2f, at.y - size / 2f, size, size), SiegeUi.Dot);
        }

        private static void Square(Vector2 at, float size, Color colour)
        {
            SiegeUi.Fill(new Rect(at.x - size / 2f - 1f, at.y - size / 2f - 1f, size + 2f, size + 2f), new Color(0f, 0f, 0f, .8f));
            SiegeUi.Fill(new Rect(at.x - size / 2f, at.y - size / 2f, size, size), colour);
        }

        // A name, where there's room for it: one that would cover another already written goes a line down, or isn't written.
        private static void Name(Vector2 at, string text, GUIStyle style, float size, Color colour, bool centred, bool always = false)
        {
            style.fontSize = Mathf.Max(8, Mathf.RoundToInt(size));
            var measure = style.CalcSize(new GUIContent(text));
            var r = centred ? new Rect(at.x - measure.x / 2f, at.y - measure.y / 2f, measure.x, measure.y) : new Rect(at.x, at.y - measure.y / 2f, measure.x, measure.y);
            for (int tries = 0; tries < 3 && !always; tries++)
            {
                if (!labelled.Any(o => o.Overlaps(r))) break;
                r.y += measure.y * .9f;
                if (tries == 2) return;
            }
            labelled.Add(r);
            SiegeUi.Text(new Rect(r.x, r.y, r.width + 4f, r.height), text, style, size, colour);
        }

        // Who of theirs the working cameras can see: near enough, in front of the lens, and nothing in between.
        private static void Look()
        {
            if (Time.unscaledTime < nextLook) return;
            nextLook = Time.unscaledTime + .4f;
            seen.Clear();
            var world = Singleton<GameWorld>.Instance;
            if (world == null) return;
            var ours = new HashSet<Player>(SiegeDirector.Defenders().Where(d => d != null));
            var eyes = SiegeCctv.Cameras.Where(SiegeCctv.Working).Select(SiegeCctv.View).ToList();
            if (eyes.Count == 0) return;
            int mask = LayerMask.GetMask("HighPolyCollider", "LowPolyCollider", "Terrain");
            foreach (var p in world.AllAlivePlayersList)
            {
                if (p == null || ours.Contains(p) || p.HealthController == null || !p.HealthController.IsAlive) continue;
                Vector3 chest = p.Position + Vector3.up * 1.3f;
                foreach (var (eye, look) in eyes)
                {
                    Vector3 to = chest - eye;
                    if (to.sqrMagnitude > CameraReach * CameraReach) continue;
                    Vector3 flatTo = new Vector3(to.x, 0f, to.z), flatLook = look * Vector3.forward;
                    flatLook.y = 0f;
                    if (Vector3.Angle(flatTo, flatLook) > 42f) continue;
                    if (Physics.Linecast(eye, chest, mask, QueryTriggerInteraction.Ignore)) continue;
                    seen.Add(p.Position);
                    break;
                }
            }
        }

        private static readonly Color Amber = new Color(1f, .72f, .28f, 1f);
        private const float TripShown = 3f;

        // A camera's view (a wedge pointing up, fading out) and a sensor's reach (a ring), drawn once.
        private static void Textures()
        {
            if (cone != null && ring != null) return;
            const int size = 128;
            float half = size / 2f;
            cone = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Hideout Siege camera view", wrapMode = TextureWrapMode.Clamp };
            ring = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Hideout Siege sensor reach", wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    var v = new Vector2(x + .5f - half, y + .5f - half);
                    float r = v.magnitude / half, angle = Mathf.Abs(Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg);
                    float wedge = r < 1f && angle < 39f ? Mathf.Clamp01((39f - angle) / 3f) * (1f - r * .8f) : 0f;
                    cone.SetPixel(x, y, new Color(1f, 1f, 1f, wedge));
                    float edge = Mathf.Clamp01(1f - Mathf.Abs(r - .97f) * half / 1.6f);
                    ring.SetPixel(x, y, new Color(1f, 1f, 1f, r < 1f ? Mathf.Max(edge, .06f) : edge));
                }
            cone.Apply();
            ring.Apply();
        }
    }
}
