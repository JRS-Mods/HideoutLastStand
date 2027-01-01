using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using System.Text.Json.Serialization;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace HideoutSiege
{
    /// <summary>
    /// The tablet's map of the raid you're in: the ground you can walk on, from above, drawn the first time it's looked at
    /// on each map and kept (config\HideoutSiege\maps), with you, the way you're facing, and your ways out over it. The wheel zooms in on you, dragging moves it about, and a button puts you back in the middle.
    /// </summary>
    internal static class SiegeRaidMap
    {
        private const int Size = 2048, Version = 5;
        // The grids the navmesh is felt over (roughly, then closely), how far apart the floors tried are, and how far
        // from each it looks: and how long a frame it may take.
        private const int Rough = 128, Fine = 512;
        private const float FloorEvery = 3f, FloorReach = 2f, FrameBudget = .006f;

        private sealed class Kept
        {
            public int Version;
            public string Map;
            public float MinX, MinZ, Span;
            // Where most of the ground is on the picture, 0 to 1 each way: what's shown zoomed right out.
            public float U0, V0, U1 = 1f, V1 = 1f;
            public bool Walkable;
        }

        private static Texture2D picture;
        private static Kept kept;
        private static bool tried, making, siegeRaid;
        private static string map;
        private static float zoom = 1f;
        private static Vector2 centre = new Vector2(.5f, .5f);
        private static bool follow = true;
        private static Vector2 lastBox = Vector2.one;
        // How much of the picture's height is in view, as last drawn.
        private static float fitted = 1f;
        // The ways out, looked at once a second rather than every time the page is drawn.
        private static readonly List<(Vector3 At, string Name, EExfiltrationStatus Status)> exits = new List<(Vector3, string, EExfiltrationStatus)>();
        private static float nextExits;

        private static string Folder => Path.Combine(BepInEx.Paths.ConfigPath, "HideoutSiege", "maps");

        internal static void RaidStarted(bool isSiege)
        {
            if (picture != null) Object.Destroy(picture);
            picture = null;
            kept = null;
            tried = making = false;
            siegeRaid = isSiege;
            map = Singleton<GameWorld>.Instance?.LocationId;
            zoom = 1f;
            follow = true;
            exits.Clear();
            nextExits = 0f;
        }

        internal static bool Ready => picture != null || (tried && !making);

        internal static void Zoom(float wheel)
        {
            zoom = Mathf.Clamp(zoom * (wheel > 0f ? 1.4f : 1f / 1.4f), 1f, 12f);
            if (zoom <= 1.01f) follow = true;
        }

        internal static void Drag(Vector2 by, Vector2 page)
        {
            if (by.sqrMagnitude < .01f || zoom <= 1.01f) return;
            if (follow) { centre = Me() ?? centre; follow = false; }
            float span = fitted, tall = Mathf.Max(1f, lastBox.y);
            centre.x -= by.x / tall * span;
            centre.y += by.y / tall * span;
        }

        // Where you are on the picture, from 0 to 1 each way.
        private static Vector2? Me()
        {
            var me = Singleton<GameWorld>.Instance?.MainPlayer;
            if (me == null || kept == null) return null;
            return Uv(me.Position);
        }

        private static Vector2 Uv(Vector3 at) => new Vector2((at.x - kept.MinX) / kept.Span, (at.z - kept.MinZ) / kept.Span);

        private static void Begin()
        {
            tried = true;
            if (siegeRaid || string.IsNullOrEmpty(map)) return;
            try
            {
                string png = Path.Combine(Folder, map + ".png"), about = Path.Combine(Folder, map + ".json");
                if (File.Exists(png) && File.Exists(about))
                {
                    var was = Json.Read<Kept>(File.ReadAllText(about));
                    if (was != null && was.Version == Version)
                    {
                        var loaded = new Texture2D(2, 2, TextureFormat.RGB24, true) { name = "Hideout Siege raid map", wrapMode = TextureWrapMode.Clamp };
                        if (ImageConversion.LoadImage(loaded, File.ReadAllBytes(png), true)) { picture = loaded; kept = was; return; }
                        Object.Destroy(loaded);
                    }
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't read the kept map of " + map + ": " + e.Message); }
            if (Plugin.Instance != null) { making = true; Plugin.Instance.StartCoroutine(Make()); }
        }

        private static IEnumerator Make()
        {
            // A frame for the page to say it's at it, first.
            yield return null;
            float started = Time.realtimeSinceStartup;
            // This game's Unity can't hand the navmesh over as triangles, so it's felt for. First, roughly, across everywhere
            // the map's spawns and ways out are, to find where the ground really is.
            var marks = Marks();
            if (marks.Count == 0) { Failed("nowhere to start from"); yield break; }
            float minX = marks.Min(p => p.x) - 80f, maxX = marks.Max(p => p.x) + 80f, minZ = marks.Min(p => p.z) - 80f, maxZ = marks.Max(p => p.z) + 80f;
            float roughCell = Mathf.Max(maxX - minX, maxZ - minZ) / Rough, lowest = marks.Min(p => p.y) - 10f, highest = marks.Max(p => p.y) + 30f;
            var found = new List<Vector3>();
            float frame = Time.realtimeSinceStartup;
            for (int i = 0; i < Rough * Rough; i++)
            {
                float x = minX + (i % Rough + .5f) * roughCell, z = minZ + (i / Rough + .5f) * roughCell;
                if (FloorAt(x, z, lowest, highest, roughCell * .75f, out float y)) found.Add(new Vector3(x, y, z));
                if (Time.realtimeSinceStartup - frame > FrameBudget) { yield return null; frame = Time.realtimeSinceStartup; }
            }
            if (found.Count < 3) { Failed("no ground to walk on"); yield break; }
            // Its size from where most of it is: a stray piece of floor far out on its own doesn't shrink the rest.
            var xs = found.Select(p => p.x).OrderBy(v => v).ToList();
            var zs = found.Select(p => p.z).OrderBy(v => v).ToList();
            var ys = found.Select(p => p.y).OrderBy(v => v).ToList();
            minX = Percentile(xs, .005f); maxX = Percentile(xs, .995f); minZ = Percentile(zs, .005f); maxZ = Percentile(zs, .995f);
            float low = Percentile(ys, .05f), rise = Mathf.Max(3f, Percentile(ys, .98f) - low);
            float span = Mathf.Max(maxX - minX, maxZ - minZ) + 40f;
            var made = new Kept { Version = Version, Map = map, MinX = (minX + maxX) / 2f - span / 2f, MinZ = (minZ + maxZ) / 2f - span / 2f, Span = span, Walkable = true };
            made.U0 = (minX - made.MinX) / span; made.U1 = (maxX - made.MinX) / span;
            made.V0 = (minZ - made.MinZ) / span; made.V1 = (maxZ - made.MinZ) / span;
            // Then closely, over just that: the highest floor at each point, 0 to 1 (under 0: none).
            float cell = span / Fine, top = ys[ys.Count - 1] + 4f, bottom = ys[0] - 4f;
            var height = new float[Fine * Fine];
            for (int i = 0; i < height.Length; i++)
            {
                float x = made.MinX + (i % Fine + .5f) * cell, z = made.MinZ + (i / Fine + .5f) * cell;
                height[i] = FloorAt(x, z, bottom, top, cell * .75f, out float y) ? Mathf.Clamp01((y - low) / rise) : -1f;
                if (Time.realtimeSinceStartup - frame > FrameBudget) { yield return null; frame = Time.realtimeSinceStartup; }
            }
            // Drawn off the game's own thread, so the raid doesn't stop while it is (known to the game's runtime, for Mathf and Color32).
            Color32[] pixels = null;
            Exception failed = null;
            var drawing = System.Threading.Tasks.Task.Run(() =>
            {
                using var attached = MainThread.AttachToIl2Cpp();
                try { pixels = Walkable(height); }
                catch (Exception e) { failed = e; }
            });
            while (!drawing.IsCompleted) yield return null;
            making = false;
            if (failed != null || pixels == null) { Plugin.Log.LogWarning("[siege] Couldn't map " + map + ": " + (failed?.Message ?? "nothing drawn")); yield break; }
            var shot = new Texture2D(Size, Size, TextureFormat.RGBA32, true) { name = "Hideout Siege raid map", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            shot.SetPixels32(pixels);
            shot.Apply(true);
            if (picture != null) Object.Destroy(picture);
            picture = shot;
            kept = made;
            Plugin.Log.LogInfo($"[siege] Mapped {map} for the tablet ({made.Span:F0} m across) in {Time.realtimeSinceStartup - started:F1} s.");
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllBytes(Path.Combine(Folder, map + ".png"), ImageConversion.EncodeToPNG(shot));
                File.WriteAllText(Path.Combine(Folder, map + ".json"), Json.Write(made));
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't keep the map of " + map + ": " + e.Message); }
        }

        private static void Failed(string why)
        {
            Plugin.Log.LogWarning("[siege] Couldn't map " + map + ": " + why);
            making = false;
        }

        // Where the map's spawns and ways out are, and you.
        private static List<Vector3> Marks()
        {
            var marks = new List<Vector3>();
            try
            {
                foreach (var marker in Object.FindObjectsOfType<EFT.Game.Spawning.SpawnPointMarker>()) if (marker != null) marks.Add(marker.transform.position);
                foreach (var point in Object.FindObjectsOfType<ExfiltrationPoint>()) if (point != null) marks.Add(point.transform.position);
                var me = Singleton<GameWorld>.Instance?.MainPlayer;
                if (me != null) marks.Add(me.Position);
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] The raid map's spawns and ways out: " + e.Message); }
            return marks;
        }

        // The highest floor at (x, z) between bottom and top, felt for from the top down; within: how far off it may be found.
        private static bool FloorAt(float x, float z, float bottom, float top, float within, out float y)
        {
            for (float at = top; at >= bottom; at -= FloorEvery)
                if (NavMesh.SamplePosition(new Vector3(x, at, z), out var hit, FloorReach, NavMesh.AllAreas)
                    && Mathf.Abs(hit.position.x - x) <= within && Mathf.Abs(hit.position.z - z) <= within)
                {
                    y = hit.position.y;
                    return true;
                }
            y = 0f;
            return false;
        }

        private static float Percentile(List<float> sorted, float at) => sorted[Mathf.Clamp(Mathf.RoundToInt(at * (sorted.Count - 1)), 0, sorted.Count - 1)];

        /// <summary>
        /// The ground you can walk on, from above: the lowest dark, upper floors and roofs lighter, and an edge where it meets
        /// what you can't walk on, so buildings and walls stand out. Where floors overlap, the highest is what's seen.
        /// </summary>
        private static Color32[] Walkable(float[] grid)
        {
            var height = new float[Size * Size];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                    height[y * Size + x] = grid[y * Fine / Size * Fine + x * Fine / Size];
            var back = new Color32(14, 17, 17, 255);
            var pixels = new Color32[Size * Size];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    int i = y * Size + x;
                    float here = height[i];
                    // Nothing at the very edge, or it's smeared out past it when the map's drawn to the page's edges.
                    if (here < 0f || x < 2 || y < 2 || x >= Size - 2 || y >= Size - 2) { pixels[i] = back; continue; }
                    // An edge: next to nothing, or to a floor well above or below this one.
                    bool edge = false;
                    for (int k = 0; k < 4 && !edge; k++)
                    {
                        int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0), ny = y + (k == 2 ? 1 : k == 3 ? -1 : 0);
                        if (nx < 0 || ny < 0 || nx >= Size || ny >= Size) continue;
                        float there = height[ny * Size + nx];
                        edge = there < 0f || Mathf.Abs(there - here) > .12f;
                    }
                    float shade = Mathf.Pow(here, .7f);
                    pixels[i] = edge
                        ? new Color32((byte)(150 + 70 * shade), (byte)(165 + 70 * shade), (byte)(150 + 70 * shade), 255)
                        : new Color32((byte)(46 + 84 * shade), (byte)(60 + 92 * shade), (byte)(52 + 80 * shade), 255);
                }
            return pixels;
        }

        private static void LookAtExits()
        {
            if (Time.unscaledTime < nextExits) return;
            nextExits = Time.unscaledTime + 1f;
            exits.Clear();
            try
            {
                var me = Singleton<GameWorld>.Instance?.MainPlayer;
                var controller = Singleton<GameWorld>.Instance?.ExfiltrationController;
                if (me == null || controller == null) return;
                foreach (var point in controller.EligiblePoints(me.Profile) ?? new ExfiltrationPoint[0])
                    if (point != null) exits.Add((point.transform.position, point.Settings?.Name?.Localized() ?? point.name, point.Status));
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] The tablet's ways out: " + e.Message); nextExits = Time.unscaledTime + 30f; }
        }


        private static readonly Color Back = new Color32(14, 17, 17, 255);

        internal static void Draw(float w, float h, float u)
        {
            if (!tried) Begin();
            if (picture == null || kept == null)
            {
                SiegeUi.Text(new Rect(0, 0, w, h), making ? Loc.T("tablet.mapMaking") : Loc.T("tablet.mapNone"), SiegeTablet.middle, 16f * u, SiegeTablet.Dim);
                return;
            }
            LookAtExits();
            float foot = 34f * u;
            var box = new Rect(0, 0, w, h - foot);
            lastBox = box.size;
            SiegeUi.Fill(box, Back);
            // What of the picture's in view: zoomed right out, the whole of the ground, as big as the page has room for.
            float aspect = box.width / box.height, cw = kept.U1 - kept.U0, ch = kept.V1 - kept.V0;
            var middle = new Vector2((kept.U0 + kept.U1) / 2f, (kept.V0 + kept.V1) / 2f);
            float vh = Mathf.Max(ch, cw / aspect) * 1.06f / zoom, vw = vh * aspect;
            fitted = vh;
            var mine = Me();
            if (zoom <= 1.01f) centre = middle;
            else if (follow && mine.HasValue) centre = mine.Value;
            centre.x = Mathf.Clamp(centre.x, kept.U0, kept.U1);
            centre.y = Mathf.Clamp(centre.y, kept.V0, kept.V1);
            float u0 = centre.x - vw / 2f, v0 = centre.y - vh / 2f;
            GUI.color = Color.white;
            GUI.DrawTextureWithTexCoords(box, picture, new Rect(u0, v0, vw, vh));
            Vector2? Screen(Vector3 at)
            {
                var uv = Uv(at);
                var s = new Vector2(box.x + (uv.x - u0) / vw * box.width, box.y + (1f - (uv.y - v0) / vh) * box.height);
                return box.Contains(s) ? s : (Vector2?)null;
            }
            // The ways out: green open, amber if something's asked of you first, grey shut.
            foreach (var (at, name, state) in exits)
            {
                var s = Screen(at);
                if (!s.HasValue) continue;
                Color colour = state == EExfiltrationStatus.NotPresent ? new Color(.6f, .6f, .6f, .9f)
                    : state == EExfiltrationStatus.UncompleteRequirements || state == EExfiltrationStatus.AwaitsManualActivation ? SiegeTablet.Accent : SiegeTablet.Good;
                float d = 11f * u;
                SiegeUi.Fill(new Rect(s.Value.x - d / 2f - 2f, s.Value.y - d / 2f - 2f, d + 4f, d + 4f), new Color(0f, 0f, 0f, .8f));
                SiegeUi.Fill(new Rect(s.Value.x - d / 2f, s.Value.y - d / 2f, d, d), colour);
                var label = new Rect(s.Value.x + d, s.Value.y - 10f * u, 240f * u, 20f * u);
                if (label.xMax > box.xMax) label.x = s.Value.x - d - label.width;
                SiegeUi.Text(label, name, label.x < s.Value.x ? SiegeTablet.right : SiegeTablet.left, 12.5f * u, colour);
            }
            // You: a dot, and a short line the way you're looking.
            var me = Singleton<GameWorld>.Instance?.MainPlayer;
            if (me != null)
            {
                var s = Screen(me.Position);
                if (s.HasValue)
                {
                    var look = me.LookDirection;
                    var flat = new Vector2(look.x, -look.z).normalized;
                    GUI.color = SiegeTablet.Accent;
                    for (int i = 1; i <= 6; i++)
                    {
                        var p = s.Value + flat * (i * 5f * u);
                        float d = (8f - i) * u;
                        GUI.DrawTexture(new Rect(p.x - d / 2f, p.y - d / 2f, d, d), SiegeUi.Dot);
                    }
                    GUI.color = new Color(0f, 0f, 0f, .85f);
                    GUI.DrawTexture(new Rect(s.Value.x - 9f * u, s.Value.y - 9f * u, 18f * u, 18f * u), SiegeUi.Dot);
                    GUI.color = SiegeTablet.Accent;
                    GUI.DrawTexture(new Rect(s.Value.x - 6.5f * u, s.Value.y - 6.5f * u, 13f * u, 13f * u), SiegeUi.Dot);
                }
            }
            // North, and how far 100 m is.
            SiegeUi.Text(new Rect(box.xMax - 40f * u, box.y + 8f * u, 30f * u, 20f * u), "N", SiegeTablet.middle, 14f * u, SiegeTablet.Ink);
            SiegeUi.Fill(new Rect(box.xMax - 26f * u, box.y + 28f * u, 2f * u, 14f * u), SiegeTablet.Ink);
            float hundred = 100f / kept.Span / vh * box.height;
            if (hundred > 20f * u && hundred < box.width * .5f)
            {
                var scale = new Rect(box.x + 14f * u, box.yMax - 18f * u, hundred, 3f * u);
                SiegeUi.Fill(scale, SiegeTablet.Ink);
                SiegeUi.Text(new Rect(scale.x, scale.y - 20f * u, 80f * u, 18f * u), "100 m", SiegeTablet.left, 11f * u, SiegeTablet.Ink);
            }
            // Along the bottom: buttons, and what the mouse does.
            float by = box.yMax + 5f * u, bh = foot - 8f * u, bx = w;
            void Button(string words, float bw, Action does)
            {
                bx -= bw;
                var r = new Rect(bx, by, bw, bh);
                bool over = r.Contains(Event.current.mousePosition);
                if (over && Event.current.type == EventType.MouseDown && Event.current.button == 0) { Event.current.Use(); does(); }
                SiegeUi.Fill(r, new Color(1f, 1f, 1f, over ? .13f : .06f));
                SiegeUi.Text(r, words, SiegeTablet.middle, 13f * u, over ? SiegeTablet.Ink : SiegeTablet.Dim);
                bx -= 6f * u;
            }
            Button(Loc.T("tablet.mapMe"), 90f * u, () => { follow = true; if (zoom < 2f) zoom = 3f; });
            Button("-", bh * 1.4f, () => Zoom(-1f));
            Button("+", bh * 1.4f, () => Zoom(1f));
            SiegeUi.Text(new Rect(12f * u, by, bx - 18f * u, bh), Loc.T("tablet.mapHelp"), SiegeTablet.clipped, 11f * u, SiegeTablet.Dim);
            GUI.color = Color.white;
        }
    }
}
