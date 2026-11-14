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
            try
            {
                int tier = DefenceRating.Tier(DefenceRating.Percent(HideoutCopy.Levels()));
                var waves = DefenceRating.Waves(tier, status.NextSeed);
                return waves.Length > 0 ? waves[waves.Length - 1].Name : null;
            }
            catch (Exception) { return null; }
        }

        private static string Ago(long when)
        {
            var t = TimeSpan.FromSeconds(Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - when));
            return t.TotalDays >= 1 ? $"{(int)t.TotalDays} d ago" : t.TotalHours >= 1 ? $"{(int)t.TotalHours} h ago" : $"{Math.Max(1, (int)t.TotalMinutes)} min ago";
        }

        private static string Result(string r)
        {
            switch (r)
            {
                case "held": return "Held";
                case "lost": return "Overrun";
                case "declined": return "Let them in";
                case "away": return "Raided while out";
                default: return r ?? "";
            }
        }

        internal static void Draw(SiegeStatus status, float unit)
        {
            if (left == null)
            {
                left = SiegeUi.Style(TextAnchor.MiddleLeft, false);
                right = SiegeUi.Style(TextAnchor.MiddleRight, false);
                middle = SiegeUi.Style(TextAnchor.MiddleCenter, false);
                title = SiegeUi.Style(TextAnchor.MiddleCenter, true);
            }
            float sw = Screen.width, sh = Screen.height, w = Mathf.Min(1000f * unit, sw - 64f), x = (sw - w) / 2f, row = 24f * unit;
            var close = new Rect(sw / 2f - 80f * unit, sh - 90f * unit, 160f * unit, 32f * unit);
            if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape) { Open = false; Event.current.Use(); return; }
            if (Event.current.type == EventType.Repaint)
            {
                SiegeUi.Fill(new Rect(0, 0, sw, sh), new Color(.015f, .015f, .015f, .94f));
                SiegeUi.Text(new Rect(0, 40f * unit, sw, 44f * unit), "THREAT BOARD", title, 32f * unit, SiegeUi.Ink);
                float y = 110f * unit;
                void Header(string text)
                {
                    SiegeUi.Text(new Rect(x, y, w, row), text, left, 15f * unit, SiegeUi.Ink);
                    y += row;
                    SiegeUi.Fill(new Rect(x, y - 1f, w, 1f), new Color(1f, 1f, 1f, .1f));
                    y += 4f * unit;
                }
                void Row(string label, string value, Color? colour = null)
                {
                    SiegeUi.Text(new Rect(x + 16f * unit, y, w * .6f, row), label, left, 13.5f * unit, SiegeUi.Dim);
                    SiegeUi.Text(new Rect(x, y, w - 8f * unit, row), value, right, 13.5f * unit, colour ?? SiegeUi.Ink);
                    y += row;
                }

                Header("The next attack");
                long left2 = status.NextInvasion - DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                Row("When", status.Invaded ? "Now: they're in" : left2 > 0 ? "In " + SiegeUi.Clock(left2) : "Any moment");
                float percent = DefenceRating.Percent(HideoutCopy.Levels());
                int tier = DefenceRating.Tier(percent);
                Row("Your defences", $"{percent:F0}%");
                int waves = DefenceRating.Waves(tier, null).Length;
                Row("How hard", $"{waves} waves, harder each one");
                string leader = status.Known ? Leader(status) : null;
                Row("Who leads it", leader ?? "Unknown: hold the Intelligence Center, or take a prisoner, to find out", leader != null ? new Color(1f, .8f, .35f, 1f) : (Color?)null);
                y += 18f * unit;

                Header("Your last sieges");
                if (status.History == null || status.History.Count == 0) Row("None yet", "-");
                else
                {
                    // Newest first.
                    foreach (var r in status.History.AsEnumerable().Reverse().Take(10))
                    {
                        string what = r.Result == "held" || r.Result == "lost"
                            ? $"{Result(r.Result)}  ·  {r.Waves} waves  ·  {r.Kills} killed  ·  in {r.Breaches} times{(string.IsNullOrEmpty(r.Leader) ? "" : "  ·  " + r.Leader)}"
                            : Result(r.Result);
                        Color c = r.Result == "held" ? new Color(.6f, .88f, .55f, 1f) : new Color(1f, .55f, .45f, 1f);
                        Row(Ago(r.When) + (r.Objectives != null && r.Objectives.Count > 0 ? "  ·  " + string.Join(", ", r.Objectives) : ""), what, c);
                    }
                    int held = status.History.Count(r => r.Result == "held");
                    y += 8f * unit;
                    Row("Held", $"{held} of {status.History.Count}");
                }
                bool over = close.Contains(Event.current.mousePosition);
                SiegeUi.Text(close, "CLOSE", middle, 18f * unit, over ? Color.white : SiegeUi.Ink);
            }
            if (GUI.Button(close, GUIContent.none, GUIStyle.none)) Open = false;
        }
    }
}
