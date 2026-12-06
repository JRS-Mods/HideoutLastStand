using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.Quests;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>
    /// The tablet's Tasks page, in a raid: the tasks you've taken on, the ones for this map first, each with what's still
    /// to do and how far along it is. What's been done since the raid started is marked, and a task that's now ready to
    /// hand in says so, so you know before you're out that a trip's paid off (it's only finished once you're out alive).
    /// </summary>
    internal static class SiegeTabletTasks
    {
        internal sealed class Step
        {
            public string Text;
            public bool Done, JustDone;
            public float Have, Need;
        }

        internal sealed class Task
        {
            public string Name, Trader;
            public bool Here, Anywhere, Ready, JustReady;
            public readonly List<Step> Steps = new List<Step>();
        }

        // As things stood when the raid started: what was done of each task, and which were ready to hand in.
        private static readonly Dictionary<string, HashSet<string>> doneAtStart = new Dictionary<string, HashSet<string>>();
        private static readonly HashSet<string> readyAtStart = new HashSet<string>();
        private static bool taken;
        private static string here;
        private static float nextLook;
        private static List<Task> tasks = new List<Task>();

        internal static int ReadyCount { get; private set; }

        internal static void RaidStarted()
        {
            doneAtStart.Clear();
            readyAtStart.Clear();
            tasks = new List<Task>();
            taken = false;
            here = null;
            nextLook = 0f;
            ReadyCount = 0;
        }

        private static IEnumerable<Quest> OnTheGo(Player me)
        {
            var book = me?.QuestController?.Quests;
            if (book == null) return Enumerable.Empty<Quest>();
            return book.Where(q => q != null && (q.QuestStatus == EQuestStatus.Started || q.QuestStatus == EQuestStatus.AvailableForFinish)).ToList();
        }

        private static bool Done(Quest quest, Condition condition)
        {
            try { return quest.IsConditionDone(condition); }
            catch (Exception) { return false; }
        }

        /// <summary>Every frame in a raid: what's done as it starts, once; and, while the page is up, how it stands now.</summary>
        /// <param name="shown">Whether the page could be looked at: with no tablet on you (or in a siege, which has no Tasks
        /// page) only what's done as the raid starts is read, not every task again every few seconds.</param>
        internal static void Update(Player me, bool looking, bool shown = true)
        {
            if (!taken)
            {
                taken = true;
                try
                {
                    here = MapId();
                    foreach (var quest in OnTheGo(me))
                    {
                        if (quest.QuestStatus == EQuestStatus.AvailableForFinish) readyAtStart.Add(quest.Id);
                        doneAtStart[quest.Id] = new HashSet<string>(quest.NecessaryConditions.Where(c => Done(quest, c)).Select(c => c.id.ToString()));
                    }
                    Plugin.Log.LogInfo($"[siege] The tablet has {doneAtStart.Count} tasks on the go ({readyAtStart.Count} ready to hand in).");
                }
                catch (Exception e) { Plugin.Log.LogWarning("[siege] The tablet couldn't read your tasks: " + e.Message); }
                Look(me);
            }
            // Once a second while it's being looked at, and every few seconds otherwise, for the count by the page's name.
            if (!shown || Time.unscaledTime < nextLook) return;
            nextLook = Time.unscaledTime + (looking ? 1f : 5f);
            Look(me);
        }

        // The map's id as tasks give it (the raid's own name is "bigmap"; a task says "56f40101d2720b2a4d8b45d6").
        private static string MapId()
        {
            var world = Singleton<GameWorld>.Instance;
            var app = Singleton<ClientApplication<IEftSession>>.Instance as TarkovApplication;
            var places = app?.Session?.LocationSettings?.locations;
            if (world == null || places == null) return null;
            foreach (var place in places.Values)
                if (place != null && string.Equals(place.Id, world.LocationId, StringComparison.OrdinalIgnoreCase)) return place._Id;
            return null;
        }

        private static void Look(Player me)
        {
            var now = new List<Task>();
            try
            {
                foreach (var quest in OnTheGo(me))
                {
                    var template = quest.Template;
                    string at = template?.LocationId;
                    var task = new Task
                    {
                        Name = template?.Name ?? quest.Id,
                        Trader = template == null ? "" : (template.TraderId + " Nickname").Localized(),
                        Anywhere = string.IsNullOrEmpty(at) || string.Equals(at, "any", StringComparison.OrdinalIgnoreCase),
                        Ready = quest.QuestStatus == EQuestStatus.AvailableForFinish,
                    };
                    task.Here = here != null && string.Equals(at, here, StringComparison.OrdinalIgnoreCase);
                    task.JustReady = task.Ready && !readyAtStart.Contains(quest.Id);
                    doneAtStart.TryGetValue(quest.Id, out var before);
                    foreach (var condition in quest.NecessaryConditions)
                    {
                        var step = new Step { Text = condition.FormattedDescription, Done = Done(quest, condition), Need = condition.IsHiddenValue ? 0f : condition.value };
                        if (quest.ProgressCheckers != null && quest.ProgressCheckers.TryGetValue(condition, out var checker) && checker != null)
                            try { step.Have = (float)checker.CurrentValue; } catch (Exception) { }
                        if (step.Done) step.Have = step.Need;
                        step.JustDone = step.Done && (before == null || !before.Contains(condition.id.ToString()));
                        if (string.IsNullOrEmpty(step.Text)) continue;
                        task.Steps.Add(step);
                    }
                    now.Add(task);
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] The tablet's tasks: " + e.Message); }
            // Ready first, then this map's, then those that can be done anywhere, then the rest.
            tasks = now.OrderByDescending(t => t.JustReady).ThenByDescending(t => t.Ready).ThenByDescending(t => t.Here).ThenByDescending(t => t.Anywhere)
                .ThenByDescending(t => t.Steps.Any(s => s.JustDone)).ThenBy(t => t.Name).ToList();
            int ready = tasks.Count(t => t.Ready);
            if (ready > ReadyCount && taken && ReadyCount >= 0)
                foreach (var t in tasks.Where(t => t.JustReady)) Plugin.Log.LogInfo("[siege] Ready to hand in: " + t.Name);
            ReadyCount = ready;
        }

        /// <summary>The page; says how tall it came out, for scrolling.</summary>
        internal static float Draw(float w, float h, float u)
        {
            float x = 22f * u, cw = w - 44f * u, y = 16f * u;
            if (tasks.Count == 0)
            {
                SiegeUi.Text(new Rect(0, 0, w, h), Loc.T("tablet.noTasks"), SiegeTablet.middle, 16f * u, SiegeTablet.Dim);
                return h;
            }
            var near = tasks.Where(t => t.Ready || t.Here || t.Anywhere || t.Steps.Any(s => s.JustDone)).ToList();
            var far = tasks.Except(near).ToList();
            if (near.Count > 0) SiegeTablet.Heading(x, ref y, cw, u, Loc.T("tablet.tasksHere", near.Count));
            foreach (var task in near) y = Card(task, x, y, cw, u) + 10f * u;
            if (far.Count > 0)
            {
                y += 6f * u;
                SiegeTablet.Heading(x, ref y, cw, u, Loc.T("tablet.tasksElsewhere", far.Count));
                foreach (var task in far)
                {
                    var r = new Rect(x, y, cw, 28f * u);
                    SiegeUi.Fill(r, SiegeTablet.Card);
                    int done = task.Steps.Count(s => s.Done);
                    SiegeUi.Text(new Rect(r.x + 12f * u, r.y, r.width * .7f, r.height), task.Name, SiegeTablet.clipped, 13.5f * u, SiegeTablet.Dim);
                    SiegeUi.Text(new Rect(r.x, r.y, r.width - 12f * u, r.height), $"{task.Trader}   {done}/{task.Steps.Count}", SiegeTablet.right, 12f * u, SiegeTablet.Dim);
                    y += 30f * u;
                }
            }
            return y + 10f * u;
        }

        private static float Card(Task task, float x, float y, float w, float u)
        {
            float top = y, pad = 14f * u, text = w - pad * 2f - 26f * u;
            // How tall: the name, and each step's words, wrapped, and a bar for those that count.
            var style = SiegeTablet.wrapped;
            style.fontSize = Mathf.Max(8, Mathf.RoundToInt(13f * u));
            float tall = 40f * u;
            var heights = new List<float>();
            foreach (var step in task.Steps)
            {
                float lines = Mathf.Max(18f * u, style.CalcHeight(new GUIContent(step.Text), text - (step.Need > 1f ? 80f * u : 0f)));
                heights.Add(lines);
                tall += lines + 8f * u;
            }
            tall += 6f * u;
            var card = new Rect(x, y, w, tall);
            Color edge = task.JustReady || task.Ready ? SiegeTablet.Good : task.Here ? SiegeTablet.Accent : new Color(1f, 1f, 1f, .2f);
            SiegeUi.Fill(card, task.JustReady ? new Color(SiegeTablet.Good.r, SiegeTablet.Good.g, SiegeTablet.Good.b, .08f) : SiegeTablet.Card);
            SiegeUi.Fill(new Rect(card.x, card.y, 3f * u, card.height), edge);
            SiegeUi.Text(new Rect(x + pad, y + 8f * u, w * .62f, 24f * u), task.Name, SiegeTablet.clipped, 15.5f * u, SiegeTablet.Ink);
            // Down the right of the name: who it's for, or that it's ready.
            string tag = task.JustReady ? Loc.T("tablet.doneThisRaid") : task.Ready ? Loc.T("tablet.readyToHandIn") : task.Here ? Loc.T("tablet.thisMap") : task.Anywhere ? Loc.T("tablet.anyMap") : null;
            SiegeUi.Text(new Rect(x, y + 8f * u, w - pad, 24f * u), (tag != null ? Loc.Upper(tag) + "   " : "") + task.Trader, SiegeTablet.right, 11.5f * u,
                task.Ready ? SiegeTablet.Good : task.Here ? SiegeTablet.Accent : SiegeTablet.Dim);
            y += 38f * u;
            for (int i = 0; i < task.Steps.Count; i++)
            {
                var step = task.Steps[i];
                // A box, ticked (filled) once it's done.
                var box = new Rect(x + pad, y + 3f * u, 12f * u, 12f * u);
                if (step.Done) SiegeUi.Fill(box, step.JustDone ? SiegeTablet.Accent : SiegeTablet.Good);
                else SiegeTablet.Border(box, new Color(1f, 1f, 1f, .45f));
                bool counts = step.Need > 1f;
                var words = new Rect(x + pad + 24f * u, y, text - (counts ? 80f * u : 0f), heights[i]);
                SiegeUi.Text(words, step.Text, style, 13f * u, step.Done ? (step.JustDone ? SiegeTablet.Accent : SiegeTablet.Dim) : SiegeTablet.Ink);
                if (counts)
                {
                    var meter = new Rect(x + w - pad - 70f * u, y + 12f * u, 70f * u, 4f * u);
                    SiegeTablet.Meter(meter, step.Have / step.Need, step.Done ? SiegeTablet.Good : SiegeTablet.Accent);
                    SiegeUi.Text(new Rect(meter.x, y - 4f * u, meter.width, 16f * u), $"{Mathf.Min(step.Have, step.Need):0}/{step.Need:0}", SiegeTablet.right, 11f * u, SiegeTablet.Dim);
                }
                y += heights[i] + 8f * u;
            }
            return top + tall;
        }
    }
}
