using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>What the siege's on-screen pieces share: a plain texture to fill with, a font that suits the game, and shadowed text.</summary>
    internal static class SiegeUi
    {
        internal static Texture2D White, Dot, Lines;
        internal static UnityEngine.Font Font;
        internal static readonly Color Ink = new Color(.93f, .91f, .86f, 1f), Dim = new Color(.72f, .7f, .66f, .85f), Red = new Color(.95f, .2f, .14f, 1f);
        private static bool ready, hasDot = true;

        internal static void Prepare()
        {
            if (ready) return;
            ready = true;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            White = new Texture2D(1, 1) { name = "Hideout Siege white" };
            White.SetPixel(0, 0, Color.white);
            White.Apply();
            // A round dot, drawn rather than typed: a character the font hasn't got sends Unity looking through every font
            // Windows has for it, which froze the game for over a second the first time.
            const int size = 64;
            Dot = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Hideout Siege dot", wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + .5f, y + .5f), new Vector2(size / 2f, size / 2f));
                    Dot.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(size / 2f - 1f - d)));
                }
            Dot.Apply();
            // A camera picture's scan lines, as one picture repeated down the screen rather than a strip drawn for each.
            Lines = new Texture2D(1, 10, TextureFormat.RGBA32, false) { name = "Hideout Siege scan lines", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Point };
            for (int y = 0; y < 10; y++) Lines.SetPixel(0, y, new Color(0f, 0f, 0f, y < 3 ? .2f : 0f));
            Lines.Apply();
            long drawn = timer.ElapsedMilliseconds;
            // The game's own typeface if it has a plain font of it loaded, otherwise Windows' DIN-style one.
            try { Font = Resources.FindObjectsOfTypeAll<UnityEngine.Font>().FirstOrDefault(f => f.dynamic && f.name.IndexOf("Bender", StringComparison.OrdinalIgnoreCase) >= 0); }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Font search: " + e.Message); }
            if (Font == null)
                try { Font = UnityEngine.Font.CreateDynamicFontFromOSFont(new[] { "Bahnschrift", "Segoe UI", "Arial" }, 32); }
                catch (Exception e) { Plugin.Log.LogWarning("[siege] No system font: " + e.Message); }
            long found = timer.ElapsedMilliseconds;
            try { hasDot = Font == null || Font.HasCharacter('·'); }
            catch (Exception) { hasDot = false; }
            SiegeTrace.Note("ui", $"Ready to draw: textures {drawn} ms, font \"{Font?.name}\" {found - drawn} ms, dot {timer.ElapsedMilliseconds - found} ms.");
        }

        internal static GUIStyle Style(TextAnchor anchor, bool bold) => new GUIStyle(GUI.skin.label)
        {
            font = Font,
            alignment = anchor,
            fontStyle = bold ? FontStyle.Bold : FontStyle.Normal,
            wordWrap = false,
            clipping = TextClipping.Overflow,
            richText = false,
        };

        internal static void Text(Rect rect, string text, GUIStyle style, float size, Color colour)
        {
            if (!hasDot && text.IndexOf('·') >= 0) text = text.Replace('·', '/');
            style.fontSize = Mathf.Max(8, Mathf.RoundToInt(size));
            float drop = Mathf.Max(1f, size / 20f);
            GUI.color = new Color(0, 0, 0, colour.a * .75f);
            GUI.Label(new Rect(rect.x + drop, rect.y + drop, rect.width, rect.height), text, style);
            GUI.color = colour;
            GUI.Label(rect, text, style);
        }

        internal static void Fill(Rect rect, Color colour)
        {
            GUI.color = colour;
            GUI.DrawTexture(rect, White);
        }

        /// <summary>A rounded panel (Unity's own GUI rounding): filled, or with <paramref name="border"/> an outline that wide.</summary>
        internal static void Round(Rect rect, Color colour, float radius, float border = 0f)
        {
            GUI.color = Color.white;
            GUI.DrawTexture(rect, White, ScaleMode.StretchToFill, true, 0f, colour, border, radius);
        }

        private static Texture2D ramp;

        /// <summary>A soft glow from the left edge of a rect, fading out to the right.</summary>
        internal static void Glow(Rect rect, Color colour)
        {
            if (ramp == null)
            {
                ramp = new Texture2D(64, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
                for (int i = 0; i < 64; i++) { float a = 1f - i / 63f; ramp.SetPixel(i, 0, new Color(1f, 1f, 1f, a * a)); }
                ramp.Apply();
            }
            GUI.color = colour;
            GUI.DrawTexture(rect, ramp);
        }

        /// <summary>A cheap camera's scan lines over this much of the screen.</summary>
        internal static void ScanLines(Rect over, float unit)
        {
            GUI.color = Color.white;
            GUI.DrawTextureWithTexCoords(over, Lines, new Rect(0f, 0f, 1f, over.height / (Mathf.Max(2f, 3f * unit) * 2f)));
        }

        /// <summary>A picture breaking up: grey bars across it, more of them the worse it is (0 to 1).</summary>
        internal static void Static(Rect over, float unit, float much, int bars = 90)
        {
            for (int i = 0; much > 0f && i < bars; i++)
            {
                float grey = UnityEngine.Random.value;
                Fill(new Rect(over.x, over.y + UnityEngine.Random.value * over.height, over.width, UnityEngine.Random.Range(2f, 26f) * unit), new Color(grey, grey, grey, much * UnityEngine.Random.Range(.2f, .9f)));
            }
        }

        internal static string Clock(float seconds)
        {
            int s = Mathf.CeilToInt(Mathf.Max(0f, seconds));
            return s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";
        }
    }

    /// <summary>The small readout at the top of the screen, the big announcements, personal notices, and the security camera's picture.</summary>
    internal static class SiegeHud
    {
        private static GUIStyle label, value, title, notice, corner;
        private static string shownBanner = "";
        private static float bannerSince;
        internal static float Black; // full-screen fade, 0 to 1
        internal static bool SecurityCam;
        internal static float Static; // the camera's picture breaking up, 0 to 1

        private static void Prepare()
        {
            if (label != null) return;
            SiegeUi.Prepare();
            label = SiegeUi.Style(TextAnchor.MiddleCenter, true);
            value = SiegeUi.Style(TextAnchor.MiddleCenter, true);
            title = SiegeUi.Style(TextAnchor.MiddleCenter, true);
            notice = SiegeUi.Style(TextAnchor.MiddleCenter, false);
            corner = SiegeUi.Style(TextAnchor.UpperLeft, true);
        }

        private static void DrawCamera(float w, float h, float unit)
        {
            // Washes the colour out of the picture, then adds what a cheap camera's picture has.
            SiegeUi.Fill(new Rect(0, 0, w, h), new Color(.1f, .15f, .12f, .4f));
            SiegeUi.ScanLines(new Rect(0, 0, w, h), unit);
            SiegeUi.Fill(new Rect(0, Time.time * 90f * unit % h, w, 50f * unit), new Color(1f, 1f, 1f, .035f));
            Color ink = new Color(.85f, .95f, .85f, .9f);
            corner.alignment = TextAnchor.UpperLeft;
            SiegeUi.Text(new Rect(52 * unit, 40 * unit, w, 40 * unit), Loc.T("cam.front"), corner, 24 * unit, ink);
            corner.alignment = TextAnchor.UpperRight;
            SiegeUi.Text(new Rect(0, h - 76 * unit, w - 52 * unit, 40 * unit), DateTime.Now.ToString("yyyy-MM-dd   HH:mm:ss"), corner, 22 * unit, ink);
            if (Time.time % 1f < .6f)
            {
                var rec = new Color(1f, .25f, .2f, .95f);
                string recording = Loc.T("cam.rec");
                SiegeUi.Text(new Rect(0, 40 * unit, w - 52 * unit, 40 * unit), recording, corner, 24 * unit, rec);
                float recWidth = corner.CalcSize(new GUIContent(recording)).x, dot = 16f * unit;
                GUI.color = rec;
                GUI.DrawTexture(new Rect(w - 52 * unit - recWidth - dot - 10f * unit, 40 * unit + 7f * unit, dot, dot), SiegeUi.Dot);
            }
            SiegeUi.Static(new Rect(0, 0, w, h), unit, Static);
        }

        // A label, a number under it, and an optional line under that, centred at the top of the screen.
        private static void Readout(float w, float unit, string top, string number, string under, Color numberColour)
        {
            float y = 110f * unit;
            SiegeUi.Fill(new Rect((w - 26f * unit) / 2f, y, 26f * unit, 2f * unit), new Color(SiegeUi.Red.r, SiegeUi.Red.g, SiegeUi.Red.b, .9f));
            SiegeUi.Text(new Rect(0, y + 5f * unit, w, 18f * unit), top, label, 14f * unit, SiegeUi.Dim);
            if (!string.IsNullOrEmpty(number)) SiegeUi.Text(new Rect(0, y + 22f * unit, w, 34f * unit), number, value, 30f * unit, numberColour);
            if (!string.IsNullOrEmpty(under)) SiegeUi.Text(new Rect(0, y + 56f * unit, w, 16f * unit), under, label, 12f * unit, SiegeUi.Dim);
        }

        private static GUIStyle objective;
        // The host's "objectives" as last read: drawn every frame, split again only when it changes.
        private static string objectivesRead;
        private static readonly List<(string Text, string State)> objectives = new List<(string, string)>();
        // When each (by its place in the list) was first seen met or failed: it's shown a few seconds more, then it's gone
        // from the screen (the siege's report has them all).
        private static readonly Dictionary<int, float> settledAt = new Dictionary<int, float>();
        private const float SettledShown = 6f;

        // Top left: the objectives still to do, a square by each. One that's met (green) or failed (red) fades out after a few seconds.
        private static void DrawObjectives(float unit)
        {
            string all = SiegeState.Get("objectives");
            if (string.IsNullOrEmpty(all)) { settledAt.Clear(); objectivesRead = null; return; }
            if (all != objectivesRead)
            {
                objectivesRead = all;
                objectives.Clear();
                foreach (string line in all.Split(';'))
                {
                    int bar = line.LastIndexOf('|');
                    if (bar < 0) continue;
                    string state = line.Substring(bar + 1);
                    int at = objectives.Count;
                    objectives.Add((line.Substring(0, bar), state));
                    if (state != "ok" && state != "failed") settledAt.Remove(at);
                    else if (!settledAt.ContainsKey(at)) settledAt[at] = Time.time;
                }
            }
            if (objective == null) objective = SiegeUi.Style(TextAnchor.MiddleLeft, false);
            float x = 28f * unit, y = 150f * unit, row = 20f * unit, dot = 8f * unit;
            for (int i = 0; i < objectives.Count; i++)
            {
                var (said, state) = objectives[i];
                float a = settledAt.TryGetValue(i, out float since) ? Mathf.Clamp01(since + SettledShown - Time.time) : 1f;
                if (a <= 0f) continue;
                // Said in this game's language each time (its words are kept): it can change mid-siege.
                string text = Loc.Show(said);
                Color c = state == "ok" ? new Color(.55f, .85f, .5f, .9f * a) : state == "failed" ? new Color(.95f, .4f, .32f, .9f * a) : new Color(.8f, .78f, .72f, .9f);
                SiegeUi.Fill(new Rect(x, y + (row - dot) / 2f, dot, dot), c);
                var ink = state == "failed" ? SiegeUi.Dim : SiegeUi.Ink;
                SiegeUi.Text(new Rect(x + dot + 8f * unit, y, 600f * unit, row), text, objective, 13f * unit, new Color(ink.r, ink.g, ink.b, ink.a * a));
                y += row;
            }
        }

        // "WAVE 2/4", or in an endless siege just "WAVE 12".
        private static string WaveName() => SiegeState.TotalWaves > 0 ? Loc.T("hud.wave", SiegeState.Wave, SiegeState.TotalWaves) : Loc.T("hud.waveEndless", SiegeState.Wave);

        // "KILLS 7 · YOURS 3", or just the total alone; nothing before the first. Shown in the breaks.
        private static string KillLine()
        {
            if (!Plugin.KillCounter.Value || SiegeState.Kills <= 0) return null;
            int mine = SiegeTally.Mine();
            return Net.IsClient || Net.IsHost ? Loc.T("hud.killsYours", SiegeState.Kills, mine) : Loc.T("hud.kills", SiegeState.Kills);
        }

        internal static void Draw()
        {
            if (Event.current.type != EventType.Repaint) return;
            // The siege's wave and countdown only in a siege: a phase left behind outside one never shows at home.
            var phase = SiegeLauncher.InSiege ? SiegeState.Phase : SiegePhase.None;
            if (phase == SiegePhase.None && Black <= 0f && !SecurityCam) return;
            Prepare();
            float w = Screen.width, h = Screen.height, unit = h / 1080f;
            float left = SiegeState.CountdownUntil - Time.time;

            if (SecurityCam) DrawCamera(w, h, unit);
            if (Black > 0f) SiegeUi.Fill(new Rect(0, 0, w, h), new Color(0, 0, 0, Black));

            switch (phase)
            {
                case SiegePhase.Prep:
                    bool close = left <= 10f;
                    Color urgent = close && Time.time % .5f < .25f ? SiegeUi.Red : close ? new Color(1f, .45f, .35f, 1f) : SiegeUi.Ink;
                    if (Plugin.ShowCountdown.Value) Readout(w, unit, Loc.T("hud.breach"), SiegeUi.Clock(left), null, urgent);
                    else Readout(w, unit, Loc.T("hud.breach"), Loc.T("hud.getReady"), null, SiegeUi.Ink);
                    break;
                case SiegePhase.Intermission:
                    // Endless: a break is the time to leave, and that's what's said under it; otherwise the kills so far.
                    string between = SiegeLauncher.IsEndless ? Loc.T("hud.leaveNow", Plugin.LeaveKey.Value) : KillLine();
                    Readout(w, unit, Plugin.ShowCountdown.Value ? Loc.T("hud.intermission") : WaveName(),
                        Plugin.ShowCountdown.Value ? SiegeUi.Clock(left) : Loc.T("hud.coming"), between, SiegeUi.Ink);
                    break;
                case SiegePhase.Fighting:
                    // Just how many are left (the kills are shown in the breaks), or with that turned off, only which wave it is:
                    // that one's on goes without saying.
                    if (Plugin.HostilesLeft.Value) Readout(w, unit, WaveName(), SiegeState.Remaining.ToString(), Loc.T("hud.hostiles"), SiegeUi.Ink);
                    else Readout(w, unit, WaveName(), null, null, SiegeUi.Ink);
                    break;
                case SiegePhase.Won:
                    Readout(w, unit, Loc.T("hud.leavingIn"), SiegeUi.Clock(left), Loc.T("hud.leaveNow", Plugin.LeaveKey.Value), new Color(.65f, .92f, .6f, 1f));
                    break;
            }

            if (phase != SiegePhase.None && phase != SiegePhase.Cinematic)
            {
                SiegeMarkers.Draw(w, h, unit);
                SiegeMarkers.Carrier(w, h, unit);
                SiegeCamAlert.Draw(w, h, unit, label);
                DrawObjectives(unit);
                // A practice says so, above the counter (an endless siege's wave has no "of", which says it).
                string mode = SiegeLauncher.IsPractice ? Loc.T("hud.practice") : null;
                if (mode != null) SiegeUi.Text(new Rect(0, 86f * unit, w, 18f * unit), mode, label, 12f * unit, new Color(.65f, .85f, 1f, .9f));
            }

            if (SiegeState.Banner != shownBanner)
            {
                shownBanner = SiegeState.Banner;
                bannerSince = Time.time;
            }
            if (Plugin.Announcements.Value && Time.time < SiegeState.BannerUntil && !string.IsNullOrEmpty(SiegeState.Banner))
            {
                float a = Mathf.Clamp01((SiegeState.BannerUntil - Time.time) / .6f) * Mathf.Clamp01((Time.time - bannerSince) / .15f);
                float size = 42f * unit, y = h * .24f;
                title.fontSize = Mathf.RoundToInt(size);
                string banner = Loc.Show(SiegeState.Banner);
                float textWidth = title.CalcSize(new GUIContent(banner)).x;
                SiegeUi.Text(new Rect(0, y, w, size * 1.4f), banner, title, size, new Color(SiegeUi.Ink.r, SiegeUi.Ink.g, SiegeUi.Ink.b, a));
                float bar = textWidth + 48f * unit;
                SiegeUi.Fill(new Rect((w - bar) / 2f, y + size * 1.4f + 2f * unit, bar, 2f * unit), new Color(SiegeUi.Red.r, SiegeUi.Red.g, SiegeUi.Red.b, a * .85f));
            }

            // Another player asking for something of yours: who, what, and the two keys.
            var asking = SiegeAsk.Current;
            if (asking != null)
            {
                float y = h * .56f, wide = 520f * unit, tall = 74f * unit;
                SiegeUi.Fill(new Rect((w - wide) / 2f, y, wide, tall), new Color(0f, 0f, 0f, .55f));
                SiegeUi.Fill(new Rect((w - wide) / 2f, y, wide, 2f * unit), new Color(SiegeUi.Red.r, SiegeUi.Red.g, SiegeUi.Red.b, .9f));
                SiegeUi.Text(new Rect(0, y + 10f * unit, w, 24f * unit), Loc.T("ask.wants", asking.Name, asking.What), notice, 18f * unit, SiegeUi.Ink);
                SiegeUi.Text(new Rect(0, y + 40f * unit, w, 22f * unit), Loc.T("ask.keys", Plugin.AllowKey.Value, Plugin.DeclineKey.Value, SiegeUi.Clock(asking.Until - Time.time)), label, 14f * unit, SiegeUi.Dim);
            }

            if (Time.time < SiegeState.NoticeUntil && !string.IsNullOrEmpty(SiegeState.Notice))
            {
                float a = Mathf.Clamp01((SiegeState.NoticeUntil - Time.time) / .4f);
                SiegeUi.Text(new Rect(0, h * .68f, w, 24f * unit), Loc.Show(SiegeState.Notice), notice, 17f * unit, new Color(SiegeUi.Ink.r, SiegeUi.Ink.g, SiegeUi.Ink.b, a * .9f));
            }
            GUI.color = Color.white;
        }
    }
}
