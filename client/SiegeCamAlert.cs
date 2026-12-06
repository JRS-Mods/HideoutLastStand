using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using EFT;
using EFT.Hideout;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HideoutSiege
{
    /// <summary>
    /// While a wave's on: a red blip on your screen where your cameras see any of them, through the walls, with the room
    /// they're in under it ("WEST HALL", "WEST HALL x2"). Looking at a monitor in the middle of a fight is no use, so the
    /// cameras show you.
    /// A short beep when a camera picks someone up that it didn't have a moment ago. The host works it out
    /// (SiegeCctv.Spotting: each camera, how many, where) and every game shows it.
    /// </summary>
    internal static class SiegeCamAlert
    {
        private const float BeepGap = 3f, Linger = 1.5f;
        private static string heard = "";
        private static readonly HashSet<int> had = new HashSet<int>();
        // What's shown: a place, how many there, where (the middle of them).
        private static List<(string Place, int Count, Vector3 At)> shown = new List<(string, int, Vector3)>();
        private static float shownUntil, nextBeep;

        // Named places, found once a siege: the rooms Hideout Extensions has built (their floor), and the hideout's areas.
        private static List<(string Name, Vector2 Min, Vector2 Max)> rooms;
        private static List<(string Name, Vector3 At)> areas;

        internal static void Reset() { rooms = null; areas = null; }

        internal static void Draw(float w, float h, float unit, GUIStyle style)
        {
            if (SiegeState.Phase != SiegePhase.Fighting) { heard = ""; shown.Clear(); had.Clear(); return; }
            string now = SiegeState.Get("cams") ?? "";
            if (now != heard)
            {
                heard = now;
                var cams = new HashSet<int>();
                var seen = new List<(string Place, int Count, Vector3 At)>();
                foreach (var part in now.Split(','))
                {
                    var bits = part.Split(':');
                    if (bits.Length < 2 || !int.TryParse(bits[0], out int index) || !int.TryParse(bits[1], out int count)) continue;
                    cams.Add(index);
                    Vector3 at = Vector3.zero;
                    if (bits.Length >= 4 && float.TryParse(bits[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                        && float.TryParse(bits[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
                        at = new Vector3(x, bits.Length >= 5 && float.TryParse(bits[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) ? y : 0f, z);
                    seen.Add((NameAt(at), count, at));
                }
                bool fresh = cams.Any(c => !had.Contains(c));
                had.Clear();
                had.UnionWith(cams);
                if (fresh && Plugin.CamBeep.Value && Time.time >= nextBeep) { nextBeep = Time.time + BeepGap; SiegeSounds.Play("beep"); }
                // Two cameras on one room are one blip (counted once: the most either sees). Kept up a moment after they're
                // out of sight, so it doesn't flicker as one steps in and out of view.
                if (seen.Count > 0)
                    shown = seen.GroupBy(s => s.Place)
                        .Select(g => (g.Key, g.Max(s => s.Count), g.Aggregate(Vector3.zero, (sum, s) => sum + s.At) / g.Count()))
                        .ToList();
            }
            if (had.Count > 0) shownUntil = Time.time + Linger;
            if (shown.Count == 0 || Time.time > shownUntil || !Plugin.CamBlips.Value) return;

            // A blip on your screen where they are, through the walls, the room they're in under it. Off the screen, it
            // waits at the edge on the side they're on.
            var camera = Camera.main;
            if (camera == null) return;
            float fade = Mathf.Clamp01((shownUntil - Time.time) / .4f), pulse = .55f + .45f * Mathf.Abs(Mathf.Sin(Time.time * 5f));
            float size = 13f * unit, margin = 60f * unit;
            style.fontSize = Mathf.RoundToInt(size);
            // Labels that would land on one another (blips close together) are stacked one under the other.
            var placed = new List<Rect>();
            foreach (var s in shown)
            {
                Vector3 screen = camera.WorldToScreenPoint(s.At + Vector3.up * 1.1f);
                bool behind = screen.z < 0f;
                float sx = screen.x * w / camera.pixelWidth, sy = h - screen.y * h / camera.pixelHeight;
                if (behind) { sx = w - sx; sy = h - sy; }
                bool off = behind || sx < margin || sx > w - margin || sy < margin || sy > h - margin;
                if (off)
                {
                    Vector2 middle = new Vector2(w / 2f, h / 2f), way = new Vector2(sx, sy) - middle;
                    if (behind && way.sqrMagnitude < 1f) way = Vector2.down;
                    float scale = Mathf.Min((w / 2f - margin) / Mathf.Max(1f, Mathf.Abs(way.x)), (h / 2f - margin) / Mathf.Max(1f, Mathf.Abs(way.y)));
                    sx = middle.x + way.x * scale;
                    sy = middle.y + way.y * scale;
                }
                // A ring that swells out from the blip, like a radar's.
                float ring = 14f * unit + 18f * unit * ((Time.time * 1.2f) % 1f);
                GUI.color = new Color(SiegeUi.Red.r, SiegeUi.Red.g, SiegeUi.Red.b, .35f * (1f - (Time.time * 1.2f) % 1f) * fade);
                GUI.DrawTexture(new Rect(sx - ring / 2f, sy - ring / 2f, ring, ring), SiegeUi.Dot);
                float dot = 12f * unit;
                GUI.color = new Color(SiegeUi.Red.r, SiegeUi.Red.g, SiegeUi.Red.b, pulse * fade);
                GUI.DrawTexture(new Rect(sx - dot / 2f, sy - dot / 2f, dot, dot), SiegeUi.Dot);
                GUI.color = Color.white;
                string said = s.Count > 1 ? Loc.T("cam.blipMany", s.Place, s.Count) : s.Place;
                float textW = style.CalcSize(new GUIContent(said)).x;
                var at = new Rect(sx - textW / 2f - 4f * unit, sy + 9f * unit, textW + 8f * unit, 16f * unit);
                for (int tries = 0; tries < 8 && placed.Any(p => p.Overlaps(at)); tries++) at.y += 16f * unit;
                placed.Add(at);
                SiegeUi.Text(new Rect(at.center.x - 150f * unit, at.y, 300f * unit, 18f * unit), said, style, size, new Color(1f, .55f, .45f, fade));
            }
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        /// <summary>
        /// What to call where someone is: the extension room they're in, else the hideout area nearest them (within 9 m),
        /// else the front door if they're by it, else the nearest room or area there is.
        /// </summary>
        internal static string NameAt(Vector3 at)
        {
            Find();
            var p = new Vector2(at.x, at.z);
            foreach (var r in rooms)
                if (p.x >= r.Min.x && p.x <= r.Max.x && p.y >= r.Min.y && p.y <= r.Max.y) return r.Name;
            var area = areas.OrderBy(a => Flat(a.At - at).sqrMagnitude).FirstOrDefault();
            float areaFar = area.Name != null ? Flat(area.At - at).magnitude : float.MaxValue;
            if (areaFar < 9f) return Loc.T("cam.by", area.Name);
            if (Flat(SiegeBreach.Doorway - at).magnitude < 8f) return Loc.T("place.frontDoor");
            var room = rooms.OrderBy(r => (Vector2.Max(r.Min, Vector2.Min(p, r.Max)) - p).sqrMagnitude).FirstOrDefault();
            if (room.Name != null && (Vector2.Max(room.Min, Vector2.Min(p, room.Max)) - p).magnitude < areaFar) return room.Name;
            return area.Name != null ? Loc.T("cam.by", area.Name) : Loc.T("cam.inside");
        }

        private static void Find()
        {
            if (rooms != null && areas != null) return;
            rooms = new List<(string, Vector2, Vector2)>();
            areas = new List<(string, Vector3)>();
            try
            {
                foreach (var room in SiegeRooms.Shapes())
                {
                    if (string.IsNullOrEmpty(room.Name)) continue;
                    rooms.Add((room.Name.ToUpperInvariant(), room.Min, room.Max));
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Camera alert: couldn't read the rooms: " + e.Message); }
            try
            {
                var levels = HideoutCopy.Levels();
                var seen = new HashSet<EAreaType>();
                foreach (var area in Object.FindObjectsOfType<HideoutArea>())
                {
                    var type = area?.AreaTemplate?.Type;
                    if (type == null || !seen.Add(type.Value)) continue;
                    if (!SiegeAreas.Ours(type.Value) && (!levels.TryGetValue(type.Value, out int level) || level < 1)) continue;
                    areas.Add((SiegePlan.AreaName(type.Value).ToUpperInvariant(), SiegePlan.Middle(area)));
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Camera alert: couldn't read the areas: " + e.Message); }
            Plugin.Log.LogInfo($"[siege] Camera alert: {rooms.Count} rooms and {areas.Count} areas to name where they're seen.");
        }
    }
}
