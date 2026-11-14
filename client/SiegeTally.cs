using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>
    /// Who killed how many, on the host: each player by profile, and the mounted gun. Shared with the others as
    /// "kills" = "profile:count,profile:count". The siege's own total stays SiegeState.Kills.
    /// </summary>
    internal static class SiegeTally
    {
        internal const string Turret = "turret", Teammates = "teammates";
        private static readonly Dictionary<string, int> kills = new Dictionary<string, int>();

        internal static void Reset() => kills.Clear();

        /// <summary>An attacker's down: whoever hurt him last gets it.</summary>
        internal static void Killed(IPlayer by)
        {
            string who = by == null ? Turret : by.IsAI ? (SiegeCompat.PitFollower(by) ? Teammates : null) : by.ProfileId;
            if (who == null) return;
            kills.TryGetValue(who, out int n);
            kills[who] = n + 1;
            SiegeState.Set("kills", string.Join(",", kills.Select(p => p.Key + ":" + p.Value)));
        }

        /// <summary>Kills by player, as the host last said.</summary>
        internal static Dictionary<string, int> ByPlayer()
        {
            var all = new Dictionary<string, int>();
            foreach (string part in SiegeState.Get("kills").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int at = part.LastIndexOf(':');
                if (at > 0 && int.TryParse(part.Substring(at + 1), out int n)) all[part.Substring(0, at)] = n;
            }
            return all;
        }

        internal static int Mine()
        {
            var me = Singleton<GameWorld>.Instance?.MainPlayer;
            return me != null && ByPlayer().TryGetValue(me.ProfileId, out int n) ? n : 0;
        }
    }

    /// <summary>
    /// Where they're getting in: a marker on screen at the spot (or at the edge of the screen pointing to it), with what
    /// it is and how far. The host says where, as "breach" = "number|x|y|z|name"; each new one shows for a few seconds.
    /// </summary>
    internal static class SiegeMarkers
    {
        private const float ShownFor = 10f;
        private static int count;
        private static string shown = "";
        private static float since;
        private static Vector3 where;
        private static string name = "";
        private static GUIStyle label;

        internal static void Reset()
        {
            count = 0;
            shown = "";
            since = -100f;
        }

        /// <summary>On the host: they're coming in here.</summary>
        internal static void Breach(Vector3 at, string what)
        {
            count++;
            SiegeState.Set("breach", $"{count}|{at.x:F2}|{at.y:F2}|{at.z:F2}|{what}");
            Net.Broadcast();
        }

        /// <summary>Over the one who has your stolen gun, while he's in sight: what he's carrying.</summary>
        internal static void Carrier(float w, float h, float unit)
        {
            string said = SiegeState.Get("carrier");
            int bar = said.IndexOf('|');
            if (bar < 0) return;
            var camera = Camera.main;
            var world = Singleton<GameWorld>.Instance;
            if (camera == null || world == null) return;
            string id = said.Substring(0, bar);
            var him = world.AllAlivePlayersList.FirstOrDefault(p => p != null && p.ProfileId == id);
            if (him == null) return;
            Vector3 head = him.Position + Vector3.up * 2.1f;
            Vector3 screen = camera.WorldToScreenPoint(head);
            if (screen.z < 0f) return;
            // Only with a clear line to him: no seeing him through walls.
            Vector3 eye = camera.transform.position;
            if (Physics.Linecast(eye, head - Vector3.up * .3f, EFTHardSettings.Instance.MOVEMENT_MASK, QueryTriggerInteraction.Ignore)) return;
            if (label == null) label = SiegeUi.Style(TextAnchor.MiddleCenter, true);
            float sx = screen.x * w / camera.pixelWidth, sy = h - screen.y * h / camera.pixelHeight;
            SiegeUi.Text(new Rect(sx - 150f * unit, sy - 10f * unit, 300f * unit, 20f * unit), "YOUR " + said.Substring(bar + 1), label, 13f * unit, new Color(1f, .8f, .35f, .95f));
        }

        internal static void Draw(float w, float h, float unit)
        {
            string now = SiegeState.Get("breach");
            if (now != shown)
            {
                shown = now;
                since = Time.time;
                var parts = now.Split('|');
                if (parts.Length < 5 || !float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float x)
                    || !float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float y)
                    || !float.TryParse(parts[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float z))
                { since = -100f; return; }
                where = new Vector3(x, y, z);
                name = parts[4];
            }
            if (!Plugin.BreachMarkers.Value || Time.time - since > ShownFor || string.IsNullOrEmpty(shown)) return;
            var camera = Camera.main;
            var me = Singleton<GameWorld>.Instance?.MainPlayer;
            if (camera == null || me == null) return;
            if (label == null) label = SiegeUi.Style(TextAnchor.MiddleCenter, true);
            float fade = Mathf.Clamp01((ShownFor - (Time.time - since)) / 1f), pulse = .6f + .4f * Mathf.Abs(Mathf.Sin(Time.time * 4f));
            Vector3 screen = camera.WorldToScreenPoint(where + Vector3.up * .5f);
            bool behind = screen.z < 0f;
            float sx = screen.x * w / camera.pixelWidth, sy = h - screen.y * h / camera.pixelHeight;
            if (behind) { sx = w - sx; sy = h - sy; }
            float margin = 60f * unit;
            bool off = behind || sx < margin || sx > w - margin || sy < margin || sy > h - margin;
            if (off)
            {
                // To the edge of the screen, along the way from the middle to it.
                Vector2 middle = new Vector2(w / 2f, h / 2f), way = new Vector2(sx, sy) - middle;
                if (behind && way.sqrMagnitude < 1f) way = Vector2.down;
                float scale = Mathf.Min((w / 2f - margin) / Mathf.Max(1f, Mathf.Abs(way.x)), (h / 2f - margin) / Mathf.Max(1f, Mathf.Abs(way.y)));
                sx = middle.x + way.x * scale;
                sy = middle.y + way.y * scale;
            }
            float dot = 14f * unit;
            GUI.color = new Color(SiegeUi.Red.r, SiegeUi.Red.g, SiegeUi.Red.b, pulse * fade);
            GUI.DrawTexture(new Rect(sx - dot / 2f, sy - dot / 2f, dot, dot), SiegeUi.Dot);
            float metres = Vector3.Distance(me.Position, where);
            SiegeUi.Text(new Rect(sx - 150f * unit, sy + 10f * unit, 300f * unit, 20f * unit), $"{name}  {metres:F0} M", label, 14f * unit, new Color(1f, .55f, .45f, fade));
        }
    }
}
