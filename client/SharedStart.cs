using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using SPTushonka.Common.Http;
using UnityEngine;

namespace HideoutSiege
{
    internal sealed class SharedStartProfile
    {
        public string Id, Name;
        public int Stations, Levels;
        public bool Layouts, Me;
    }

    internal sealed class SharedStartChoices
    {
        public bool Fresh;
        public string By, From;
        public List<SharedStartProfile> Profiles = new List<SharedStartProfile>();
    }

    /// <summary>
    /// The first time anyone presses SHARED HIDEOUT on a server, before going in: how the shared hideout starts. A copy of a hideout
    /// on the server (yours, or another player's from the list), or from scratch. The copy is of the stations' levels, the walls and
    /// floor, the front door's upgrades, Hideout Extensions' rooms and Hideout Interiors' decorations; never what's in a station or
    /// a rack. Whoever's hideout it is keeps theirs as it was. Once it's started, it's everyone's, and this isn't asked again.
    /// </summary>
    internal static class SharedStart
    {
        internal static bool Open { get; private set; }

        private static SharedStartChoices choices;
        private static int picked, scroll;
        private static bool listOpen;
        private const int RowsShown = 7;

        private static readonly Color Accent = new Color(1f, .74f, .32f, 1f), Blue = new Color(.2f, .6f, .85f, 1f),
            Card = new Color(1f, 1f, 1f, .04f), Edge = new Color(1f, 1f, 1f, .1f);
        private static GUIStyle left, leftBold, right, middle, wrap;

        /// <summary>Whether the shared hideout's still to be started, and what it could start from. Null if the server didn't say (an older one). Off the main thread.</summary>
        internal static SharedStartChoices Fetch()
        {
            try
            {
                string body = RequestHandler.PostJson(SiegeIds.RouteSharedStart, "{}");
                return string.IsNullOrEmpty(body) ? null : Json.Read<SharedStartChoices>(body);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[siege] shared: couldn't ask how the shared hideout starts: " + e.Message);
                return null;
            }
        }

        internal static void Show(SharedStartChoices c)
        {
            choices = c;
            choices.Profiles = choices.Profiles ?? new List<SharedStartProfile>();
            picked = Math.Max(0, choices.Profiles.FindIndex(p => p.Me));
            scroll = 0;
            listOpen = false;
            Open = true;
            Plugin.Log.LogInfo($"[siege] shared: nobody's started the shared hideout yet: asking how ({choices.Profiles.Count} hideouts to copy: {string.Join(", ", choices.Profiles.Select(p => p.Name + " " + p.Levels))}).");
        }

        internal static void Close()
        {
            if (Open) Plugin.Log.LogInfo("[siege] shared: the start of the shared hideout was left for now.");
            Open = false;
            listOpen = false;
        }

        // The answer: closed, and in with it.
        private static void Choose(string from)
        {
            Open = false;
            listOpen = false;
            Plugin.Log.LogInfo($"[siege] shared: starting the shared hideout {(from == SharedHideout.Scratch ? "from scratch" : "as a copy of " + (choices.Profiles.FirstOrDefault(p => p.Id == from)?.Name ?? from) + "'s")}.");
            SharedHideout.Press(from);
        }

        /// <summary>For a test's picture: the list opened (or shut) as if the field were clicked.</summary>
        internal static void ListForTest(bool open) => listOpen = open && Open && choices != null && choices.Profiles.Count > 1;

        /// <summary>For a test: the choice made as if pressed. "me", "scratch", or a profile's id or name.</summary>
        internal static bool Pick(string which)
        {
            if (!Open || choices == null) return false;
            if (string.Equals(which, SharedHideout.Scratch, StringComparison.OrdinalIgnoreCase)) { Choose(SharedHideout.Scratch); return true; }
            var p = string.Equals(which, "me", StringComparison.OrdinalIgnoreCase) ? choices.Profiles.FirstOrDefault(x => x.Me)
                : choices.Profiles.FirstOrDefault(x => x.Id == which || string.Equals(x.Name, which, StringComparison.OrdinalIgnoreCase));
            if (p == null) return false;
            Choose(p.Id);
            return true;
        }

        private static void Border(Rect r, Color c)
        {
            SiegeUi.Fill(new Rect(r.x, r.y, r.width, 1f), c);
            SiegeUi.Fill(new Rect(r.x, r.yMax - 1f, r.width, 1f), c);
            SiegeUi.Fill(new Rect(r.x, r.y, 1f, r.height), c);
            SiegeUi.Fill(new Rect(r.xMax - 1f, r.y, 1f, r.height), c);
        }

        private static string Label(SharedStartProfile p) => p.Me ? Loc.T("shared.start.you", p.Name) : p.Name;

        private static string Detail(SharedStartProfile p) =>
            Loc.T("shared.start.levels", p.Stations, p.Levels) + "  ·  " + (p.Layouts ? Loc.T("shared.start.layouts") : Loc.T("shared.start.noLayouts"));

        // A row of the list, or the field: the name on the left, what it has on the right.
        private static void Row(Rect r, SharedStartProfile p, float u, bool over, bool chosen)
        {
            SiegeUi.Fill(r, new Color(1f, 1f, 1f, over ? .12f : chosen ? .07f : .03f));
            if (chosen) SiegeUi.Fill(new Rect(r.x, r.y, 3f * u, r.height), Blue);
            SiegeUi.Text(new Rect(r.x + 14f * u, r.y, r.width * .5f, r.height), Label(p), leftBold, 14f * u, SiegeUi.Ink);
            SiegeUi.Text(new Rect(r.x, r.y, r.width - 40f * u, r.height), Detail(p), right, 12.5f * u, p.Layouts ? SiegeUi.Dim : Accent);
        }

        // A small arrow pointing down, drawn (a character the font hasn't got stalls the game while Windows looks for it).
        private static void Arrow(Vector2 at, float u, Color c)
        {
            for (int i = 0; i < 5; i++)
            {
                float w = (10f - i * 2f) * u;
                SiegeUi.Fill(new Rect(at.x - w / 2f, at.y + i * u, w, u), c);
            }
        }

        private static bool DrawButton(Rect r, string text, float u, bool main, bool enabled, Vector2 mouse)
        {
            bool over = enabled && r.Contains(mouse);
            if (Event.current.type == EventType.Repaint)
            {
                SiegeUi.Fill(r, main && enabled ? new Color(Blue.r, Blue.g, Blue.b, over ? .55f : .35f) : new Color(1f, 1f, 1f, over ? .14f : .06f));
                Border(r, over ? new Color(Accent.r, Accent.g, Accent.b, .7f) : Edge);
                SiegeUi.Text(r, text, middle, 14f * u, enabled ? (over ? Color.white : SiegeUi.Ink) : new Color(SiegeUi.Dim.r, SiegeUi.Dim.g, SiegeUi.Dim.b, .4f));
            }
            // One that can't be pressed never takes the click (it'd take it from the list over it).
            return enabled && GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        internal static void Draw(float u)
        {
            if (!Open || choices == null) return;
            if (left == null)
            {
                left = SiegeUi.Style(TextAnchor.MiddleLeft, false);
                leftBold = SiegeUi.Style(TextAnchor.MiddleLeft, true);
                right = SiegeUi.Style(TextAnchor.MiddleRight, false);
                middle = SiegeUi.Style(TextAnchor.MiddleCenter, true);
                wrap = SiegeUi.Style(TextAnchor.UpperLeft, false);
                wrap.wordWrap = true;
                wrap.clipping = TextClipping.Clip;
            }
            var list = choices.Profiles;
            if (picked >= list.Count) picked = 0;
            var chosen = list.Count > 0 ? list[picked] : null;
            float sw = Screen.width, sh = Screen.height;
            float w = Mathf.Min(820f * u, sw - 64f), h = Mathf.Min(470f * u, sh - 80f);
            var panel = new Rect((sw - w) / 2f, (sh - h) / 2f, w, h);
            float x = panel.x + 28f * u, cw = w - 56f * u;
            var cross = new Rect(panel.xMax - 48f * u, panel.y, 48f * u, 48f * u);
            var intro = new Rect(x, panel.y + 66f * u, cw, 64f * u);
            var label = new Rect(x, intro.yMax + 12f * u, cw, 20f * u);
            var field = new Rect(x, label.yMax + 6f * u, cw, 42f * u);
            var copies = new Rect(x, field.yMax + 12f * u, cw, 44f * u);
            var note = new Rect(x, copies.yMax + 4f * u, cw, 44f * u);
            float by = panel.yMax - 62f * u;
            var copy = new Rect(x, by, 250f * u, 40f * u);
            var scratch = new Rect(copy.xMax + 14f * u, by, 250f * u, 40f * u);
            var cancel = new Rect(panel.xMax - 28f * u - 150f * u, by, 150f * u, 40f * u);
            int shown = Mathf.Min(RowsShown, list.Count);
            scroll = Mathf.Clamp(scroll, 0, Mathf.Max(0, list.Count - shown));
            float rowH = 38f * u;
            var drop = new Rect(field.x, field.yMax + 2f * u, field.width, shown * rowH);

            SiegeUiShield.Cover("shared start", new Rect(0, 0, sw, sh));
            var e = Event.current;
            Vector2 mouse = e.mousePosition;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                if (listOpen) listOpen = false;
                else Close();
                e.Use();
                return;
            }

            if (e.type == EventType.Repaint)
            {
                SiegeUi.Fill(new Rect(0, 0, sw, sh), new Color(0f, 0f, 0f, .78f));
                SiegeUi.Fill(panel, new Color(.04f, .05f, .05f, .97f));
                Border(panel, Edge);
                SiegeUi.Fill(new Rect(panel.x, panel.y, w, 48f * u), new Color(0f, 0f, 0f, .35f));
                SiegeUi.Fill(new Rect(panel.x, panel.y + 48f * u, w, 1f), Edge);
                SiegeUi.Fill(new Rect(panel.x, panel.y, 3f * u, 48f * u), Blue);
                SiegeUi.Text(new Rect(panel.x + 24f * u, panel.y, w, 48f * u), Loc.Upper(Loc.T("shared.start.title")), leftBold, 18f * u, Accent);
                bool overCross = cross.Contains(mouse) && !listOpen;
                if (overCross) SiegeUi.Fill(cross, new Color(1f, .45f, .35f, .35f));
                SiegeUi.Text(cross, "X", middle, 16f * u, overCross ? SiegeUi.Ink : SiegeUi.Dim);

                SiegeUi.Text(intro, Loc.T("shared.start.intro"), wrap, 14.5f * u, SiegeUi.Ink);
                SiegeUi.Text(label, Loc.Upper(Loc.T("shared.start.copyFrom")), leftBold, 12f * u, SiegeUi.Dim);
                if (chosen != null)
                {
                    Row(field, chosen, u, field.Contains(mouse) && !listOpen, false);
                    Border(field, listOpen ? new Color(Blue.r, Blue.g, Blue.b, .8f) : Edge);
                    Arrow(new Vector2(field.xMax - 20f * u, field.center.y - 2f * u), u, SiegeUi.Ink);
                }
                else
                {
                    SiegeUi.Fill(field, Card);
                    SiegeUi.Text(new Rect(field.x + 14f * u, field.y, field.width, field.height), Loc.T("shared.start.none"), left, 14f * u, SiegeUi.Dim);
                }
                SiegeUi.Text(copies, Loc.T("shared.start.copies"), wrap, 12.5f * u, SiegeUi.Dim);
                if (chosen != null && !chosen.Layouts)
                    SiegeUi.Text(note, Loc.T(chosen.Me ? "shared.start.noLayoutsMine" : "shared.start.noLayoutsWhy", chosen.Name), wrap, 12.5f * u, Accent);
            }

            if (listOpen)
            {
                // The buttons drawn, not pressable, under the list.
                DrawButton(copy, Loc.T("shared.start.copy"), u, true, false, mouse);
                DrawButton(scratch, Loc.T("shared.start.scratch"), u, false, false, mouse);
                DrawButton(cancel, Loc.T("shared.start.cancel"), u, false, false, mouse);
                // The list's on top: only it (and the field, to shut it) takes a click.
                if (e.type == EventType.ScrollWheel && drop.Contains(mouse))
                {
                    scroll = Mathf.Clamp(scroll + (e.delta.y > 0 ? 1 : -1), 0, Mathf.Max(0, list.Count - shown));
                    e.Use();
                }
                for (int i = 0; i < shown; i++)
                {
                    int at = scroll + i;
                    var r = new Rect(drop.x, drop.y + i * rowH, drop.width, rowH);
                    if (e.type == EventType.Repaint)
                    {
                        SiegeUi.Fill(r, new Color(.06f, .07f, .07f, 1f));
                        Row(r, list[at], u, r.Contains(mouse), at == picked);
                        SiegeUi.Fill(new Rect(r.x, r.yMax - 1f, r.width, 1f), Edge);
                    }
                    if (GUI.Button(r, GUIContent.none, GUIStyle.none)) { picked = at; listOpen = false; }
                }
                if (e.type == EventType.Repaint)
                {
                    Border(drop, new Color(Blue.r, Blue.g, Blue.b, .8f));
                    if (list.Count > shown)
                    {
                        float bar = drop.height * shown / list.Count, top = drop.height * scroll / list.Count;
                        SiegeUi.Fill(new Rect(drop.xMax - 4f * u, drop.y + top, 3f * u, bar), new Color(1f, 1f, 1f, .3f));
                    }
                }
                if (listOpen && GUI.Button(field, GUIContent.none, GUIStyle.none)) listOpen = false;
                else if (e.type == EventType.MouseDown && !drop.Contains(mouse) && !field.Contains(mouse)) { listOpen = false; e.Use(); }
                return;
            }

            if (chosen != null && list.Count > 1 && GUI.Button(field, GUIContent.none, GUIStyle.none)) listOpen = true;
            if (DrawButton(copy, Loc.T("shared.start.copy"), u, true, chosen != null, mouse)) Choose(chosen.Id);
            else if (DrawButton(scratch, Loc.T("shared.start.scratch"), u, false, true, mouse)) Choose(SharedHideout.Scratch);
            else if (DrawButton(cancel, Loc.T("shared.start.cancel"), u, false, true, mouse) || GUI.Button(cross, GUIContent.none, GUIStyle.none)) Close();
            // A click off the panel does nothing: this is a choice to make, not one to lose by a stray click.
            else if (e.type == EventType.MouseDown && !panel.Contains(mouse)) e.Use();
        }
    }
}
