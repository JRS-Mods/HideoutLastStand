using System;
using System.Linq;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>
    /// From the main menu: what's coming and what's been. The next attack (when, how hard, and who leads it if you've
    /// learned that), and your last sieges: when, how they went, who led them, how often they got in, what you managed.
    /// </summary>
    internal static class SiegeThreatBoard
    {
        internal static bool Open;
        private static GUIStyle left, right, middle, title;

        /// <summary>Who leads the next attack, on the roll the server's made for it.</summary>
        internal static string Leader(SiegeStatus status)
        {
            if (status == null || status.NextSeed <= 0) return null;
            // Asked every frame the menu's drawn, and working it out makes the whole siege's waves: so kept a few seconds.
            if (status.NextSeed == keptSeed && keptLanguage == Loc.Language && Time.realtimeSinceStartup < keptUntil) return kept;
            kept = WorkOutLeader(status);
            keptSeed = status.NextSeed;
            keptLanguage = Loc.Language;
            keptUntil = Time.realtimeSinceStartup + 5f;
            return kept;
        }

        private static string kept, keptLanguage;
        private static int keptSeed;
        private static float keptUntil;

        private static string WorkOutLeader(SiegeStatus status)
        {
            try
            {
                int tier = DefenceRating.Tier(DefenceRating.Percent(HideoutCopy.Levels()));
                var waves = DefenceRating.Waves(tier, status.NextSeed);
                return waves.Length > 0 ? Loc.Show(Loc.Who(waves[waves.Length - 1].Name)) : null;
            }
            catch (Exception) { return null; }
        }

        private static string Ago(long when)
        {
            var t = TimeSpan.FromSeconds(Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - when));
            return t.TotalDays >= 1 ? Loc.T("board.daysAgo", (int)t.TotalDays) : t.TotalHours >= 1 ? Loc.T("board.hoursAgo", (int)t.TotalHours) : Loc.T("board.minutesAgo", Math.Max(1, (int)t.TotalMinutes));
        }

        private static string Result(string r)
        {
            switch (r)
            {
                case "held": return Loc.T("result.held");
                case "lost": return Loc.T("result.lost");
                case "declined": return Loc.T("result.declined");
                case "away": return Loc.T("result.away");
                default: return r ?? "";
            }
        }

        private static readonly Color Accent = new Color(1f, .74f, .32f, 1f), Good = new Color(.55f, .86f, .5f, 1f), Bad = new Color(1f, .45f, .35f, 1f),
            Card = new Color(1f, 1f, 1f, .04f), Edge = new Color(1f, 1f, 1f, .1f);
        private static GUIStyle leftBold, big, wrap;

        private static void Border(Rect r, Color c)
        {
            SiegeUi.Fill(new Rect(r.x, r.y, r.width, 1f), c);
            SiegeUi.Fill(new Rect(r.x, r.yMax - 1f, r.width, 1f), c);
            SiegeUi.Fill(new Rect(r.x, r.y, 1f, r.height), c);
            SiegeUi.Fill(new Rect(r.xMax - 1f, r.y, 1f, r.height), c);
        }

        internal static void Draw(SiegeStatus status, float unit)
        {
            if (left == null)
            {
                left = SiegeUi.Style(TextAnchor.MiddleLeft, false);
                right = SiegeUi.Style(TextAnchor.MiddleRight, false);
                middle = SiegeUi.Style(TextAnchor.MiddleCenter, false);
                title = SiegeUi.Style(TextAnchor.MiddleCenter, true);
                leftBold = SiegeUi.Style(TextAnchor.MiddleLeft, true);
                big = SiegeUi.Style(TextAnchor.MiddleLeft, true);
                big.clipping = TextClipping.Clip;
                wrap = SiegeUi.Style(TextAnchor.UpperLeft, false);
                wrap.wordWrap = true;
            }
            float sw = Screen.width, sh = Screen.height, u = unit;
            // A panel in the middle of the screen, and nothing of the menu's under it takes a click: CLOSE was where the
            // menu's EXIT is, and pressed it too.
            float w = Mathf.Min(980f * u, sw - 64f), hgt = Mathf.Min(760f * u, sh - 80f);
            var panel = new Rect((sw - w) / 2f, (sh - hgt) / 2f, w, hgt);
            var close = new Rect(panel.xMax - 150f * u - 24f * u, panel.yMax - 54f * u, 150f * u, 36f * u);
            var cross = new Rect(panel.xMax - 48f * u, panel.y, 48f * u, 48f * u);
            SiegeUiShield.Cover("threat board", new Rect(0, 0, sw, sh));
            var e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) { Open = false; e.Use(); return; }
            if (e.type == EventType.Repaint)
            {
                Vector2 mouse = e.mousePosition;
                SiegeUi.Fill(new Rect(0, 0, sw, sh), new Color(0f, 0f, 0f, .78f));
                SiegeUi.Fill(panel, new Color(.04f, .05f, .05f, .97f));
                Border(panel, Edge);
                // Along the top: the title, and a cross.
                SiegeUi.Fill(new Rect(panel.x, panel.y, w, 48f * u), new Color(0f, 0f, 0f, .35f));
                SiegeUi.Fill(new Rect(panel.x, panel.y + 48f * u, w, 1f), Edge);
                SiegeUi.Text(new Rect(panel.x + 24f * u, panel.y, w, 48f * u), Loc.Upper(Loc.T("board.title")), leftBold, 18f * u, Accent);
                bool overCross = cross.Contains(mouse);
                if (overCross) SiegeUi.Fill(cross, new Color(Bad.r, Bad.g, Bad.b, .35f));
                SiegeUi.Text(cross, "X", title, 16f * u, overCross ? SiegeUi.Ink : SiegeUi.Dim);

                float x = panel.x + 24f * u, cw = w - 48f * u, y = panel.y + 66f * u;
                // The next attack, big: when, and who leads it. Who leads it can be a long line ("Unknown: hold the
                // Intelligence Center, or..."), so it wraps inside the left part and the card grows to fit it: left to run
                // on, it went under the right column's "how hard".
                float rw = Mathf.Min(300f * u, cw * .36f), rx = x + cw - rw - 20f * u;
                float leftX = x + 20f * u, leftW = Mathf.Max(80f * u, rx - leftX - 28f * u);
                string leader = status.Known ? Leader(status) : null;
                string whoLine = Loc.T("board.who") + ":  " + (leader ?? Loc.T("board.unknown"));
                wrap.fontSize = Mathf.Max(8, Mathf.RoundToInt(14f * u));
                float whoH = Mathf.Max(24f * u, wrap.CalcHeight(new GUIContent(whoLine), leftW));
                var next = new Rect(x, y, cw, Mathf.Max(128f * u, 90f * u + whoH + 12f * u));
                long secondsLeft = status.NextInvasion - DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                bool now = status.Invaded;
                Color whenColour = now || (secondsLeft > 0 && secondsLeft < 600) ? Bad : SiegeUi.Ink;
                SiegeUi.Fill(next, Card);
                SiegeUi.Fill(new Rect(next.x, next.y, 3f * u, next.height), now ? Bad : Accent);
                SiegeUi.Text(new Rect(leftX, next.y + 12f * u, leftW, 20f * u), Loc.Upper(Loc.T("board.next")), leftBold, 12f * u, SiegeUi.Dim);
                SiegeUi.Text(new Rect(leftX, next.y + 34f * u, leftW, 50f * u), now ? Loc.T("board.now") : secondsLeft > 0 ? SiegeUi.Clock(secondsLeft) : Loc.T("board.anyMoment"), big, 40f * u, whenColour);
                SiegeUi.Text(new Rect(leftX, next.y + 90f * u, leftW, whoH), whoLine, wrap, 14f * u, leader != null ? Accent : SiegeUi.Dim);
                // Down its right: how ready you are, and how hard it'll be.
                float percent = DefenceRating.Percent(HideoutCopy.Levels());
                int tier = DefenceRating.Tier(percent), waves = DefenceRating.Waves(tier, null).Length;
                SiegeUi.Text(new Rect(rx, next.y + 14f * u, rw, 20f * u), Loc.Upper(Loc.T("defeat.defences")), leftBold, 12f * u, SiegeUi.Dim);
                SiegeUi.Text(new Rect(rx, next.y + 14f * u, rw, 20f * u), $"{percent:F0}%", right, 14f * u, SiegeUi.Ink);
                var meter = new Rect(rx, next.y + 40f * u, rw, 8f * u);
                SiegeUi.Fill(meter, new Color(1f, 1f, 1f, .08f));
                SiegeUi.Fill(new Rect(meter.x, meter.y, meter.width * Mathf.Clamp01(percent / 100f), meter.height), percent >= 66f ? Good : percent >= 33f ? Accent : Bad);
                SiegeUi.Text(new Rect(rx, next.y + 62f * u, rw, 20f * u), Loc.Upper(Loc.T("board.howHard")), leftBold, 12f * u, SiegeUi.Dim);
                SiegeUi.Text(new Rect(rx, next.y + 84f * u, rw, 24f * u), Loc.T("board.waves", waves), left, 14f * u, SiegeUi.Ink);
                y = next.yMax + 26f * u;
                // What Intelligence has learned the next siege brings, a line each under it.
                var intel = SiegeIntel.Next(status);
                if (intel.Count > 0)
                {
                    SiegeUi.Text(new Rect(x, next.yMax + 8f * u, cw, 18f * u), Loc.Upper(Loc.T("intel.board")), leftBold, 11f * u, SiegeUi.Dim);
                    for (int i = 0; i < intel.Count; i++)
                        SiegeUi.Text(new Rect(x + 12f * u, next.yMax + (28f + 20f * i) * u, cw - 12f * u, 20f * u), "•  " + intel[i], left, 13f * u, Accent);
                    y = next.yMax + (40f + 20f * intel.Count) * u;
                }

                // Your last sieges: a row each, newest first.
                int held = status.History?.Count(r => r.Result == "held") ?? 0, all = status.History?.Count ?? 0;
                SiegeUi.Text(new Rect(x, y, cw, 22f * u), Loc.Upper(Loc.T("board.last")), leftBold, 12f * u, SiegeUi.Dim);
                if (all > 0) SiegeUi.Text(new Rect(x, y, cw, 22f * u), Loc.T("result.held") + "  " + Loc.T("report.of", held, all), right, 13f * u, held > 0 ? Good : SiegeUi.Dim);
                y += 28f * u;
                float rowH = 40f * u, bottom = close.y - 14f * u;
                if (all == 0)
                {
                    SiegeUi.Fill(new Rect(x, y, cw, rowH), Card);
                    SiegeUi.Text(new Rect(x + 16f * u, y, cw, rowH), Loc.T("board.none"), left, 14f * u, SiegeUi.Dim);
                }
                else
                    foreach (var r in status.History.AsEnumerable().Reverse().Take(10))
                    {
                        if (y + rowH > bottom) break;
                        var row = new Rect(x, y, cw, rowH);
                        Color c = r.Result == "held" ? Good : r.Result == "lost" ? Bad : Accent;
                        SiegeUi.Fill(row, Card);
                        SiegeUi.Fill(new Rect(row.x, row.y, 3f * u, row.height), c);
                        // The result as a tag, when, who led it, and how it went.
                        var tag = new Rect(row.x + 14f * u, row.y + 9f * u, 128f * u, rowH - 18f * u);
                        SiegeUi.Fill(tag, new Color(c.r, c.g, c.b, .16f));
                        SiegeUi.Text(tag, Loc.Upper(Result(r.Result)), title, 11f * u, c);
                        SiegeUi.Text(new Rect(tag.xMax + 14f * u, row.y, 120f * u, rowH), Ago(r.When), left, 13f * u, SiegeUi.Dim);
                        string who = string.IsNullOrEmpty(r.Leader) ? "" : Loc.Show(Loc.Who(r.Leader));
                        SiegeUi.Text(new Rect(tag.xMax + 140f * u, row.y, cw * .3f, rowH), who, left, 13.5f * u, SiegeUi.Ink);
                        string detail = r.Result == "held" || r.Result == "lost" ? Loc.T("board.record", Result(r.Result), r.Waves, r.Kills, r.Breaches).Replace(Result(r.Result) + "  ·  ", "") : "";
                        if (r.Objectives != null && r.Objectives.Count > 0)
                            detail += (detail.Length > 0 ? "  ·  " : "") + string.Join(", ", r.Objectives.Select(o => Loc.Has("objective.short." + o) ? Loc.T("objective.short." + o) : o));
                        SiegeUi.Text(new Rect(row.x, row.y, cw - 16f * u, rowH), detail, right, 12.5f * u, SiegeUi.Dim);
                        y += rowH + 6f * u;
                    }

                bool over = close.Contains(mouse);
                SiegeUi.Fill(close, new Color(1f, 1f, 1f, over ? .14f : .06f));
                Border(close, over ? new Color(Accent.r, Accent.g, Accent.b, .7f) : Edge);
                SiegeUi.Text(close, Loc.T("board.close"), title, 15f * u, over ? Color.white : SiegeUi.Ink);
            }
            if (GUI.Button(close, GUIContent.none, GUIStyle.none) || GUI.Button(cross, GUIContent.none, GUIStyle.none)) Open = false;
            // A click anywhere off the panel closes it too.
            else if (e.type == EventType.MouseDown && !panel.Contains(e.mousePosition)) { e.Use(); Open = false; }
        }
    }
}
