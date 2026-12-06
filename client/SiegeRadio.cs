using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>
    /// The security radio, carried in the special slot on a raid (it's the item the tablet was: ordered at the Security
    /// station). No screen: it talks. As the raid starts, base says when the next contact's expected and who leads it if
    /// Intelligence knows; it calls the countdown at 60, 30, 10 and 5 minutes; its key asks for a radio check. If they come
    /// while you're out, there's a burst of chatter from the hideout as they break in, then static, and the signal's lost
    /// for the rest of the raid. In a siege it's quiet: the monitors and the Security console are for that.
    /// </summary>
    internal static class SiegeRadio
    {
        private static readonly int[] Marks = { 60, 30, 10, 5 };
        private const float CheckEvery = 20f, LineFor = 6f;

        private static bool inRaid, siege, has, lost, told;
        private static float invasionAt, nextHave, lastCheck = -999f;
        private static int nextMark;
        private static string leader;
        private static SiegeStatus status;
        // What's to be said, each with how long after the one before; and the line on screen now.
        private static readonly Queue<(string Line, float After, string Sound)> waiting = new Queue<(string, float, string)>();
        private static string showing;
        private static float showingUntil, nextLineAt;
        private static GUIStyle style;
        /// <summary>For the test driver: as if the radio's in the special slot.</summary>
        internal static bool TestCarry;

        internal static void RaidStarted(bool isSiege)
        {
            inRaid = true;
            siege = isSiege;
            lost = told = false;
            invasionAt = 0f;
            nextHave = 0f;
            nextMark = 0;
            leader = null;
            status = null;
            waiting.Clear();
            showing = null;
            if (!siege) Ask();
        }

        internal static void RaidEnded()
        {
            inRaid = false;
            waiting.Clear();
            showing = null;
            invasionAt = 0f;
        }

        private static async void Ask()
        {
            var said = await SiegeBackend.GetStatus();
            if (said == null || !inRaid) return;
            status = said;
            try { leader = said.Known ? SiegeThreatBoard.Leader(said) : null; }
            catch (Exception) { leader = null; }
            long now = said.Now > 0 ? said.Now : DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (!said.Invaded && said.NextInvasion > 0)
            {
                invasionAt = Time.realtimeSinceStartup + (said.NextInvasion - now);
                // The marks already passed aren't called.
                float left = (said.NextInvasion - now) / 60f;
                while (nextMark < Marks.Length && Marks[nextMark] >= left) nextMark++;
            }
        }

        private static string Name => Singleton<GameWorld>.Instance?.MainPlayer?.Profile?.Nickname ?? "";

        private static void Say(string line, float after = 0f, string sound = "beep")
        {
            waiting.Enqueue((line, after, sound));
            Plugin.Log.LogInfo("[siege] Radio: " + line);
        }

        // Where things stand, as base would put it.
        private static void Report(bool check)
        {
            if (lost) { Say(Loc.T("radio.lost"), 0f, "static"); return; }
            if (status == null) { Say(Loc.T("radio.noContact"), 0f, "static"); return; }
            // They're there now, waiting for you to come home and fight.
            if (status.Invaded) Say(Loc.T("radio.invaded", Name), 0f, "alarm");
            else if (invasionAt <= 0f) Say(Loc.T(check ? "radio.checkQuiet" : "radio.quiet", Name));
            else Say(Loc.T(check ? "radio.checkDue" : "radio.due", Name, SiegeUi.Clock(Mathf.Max(0f, invasionAt - Time.realtimeSinceStartup))));
            if (!string.IsNullOrEmpty(leader) && !status.Invaded) Say(Loc.T("radio.leader", leader), 2.5f);
            if (!status.Invaded) foreach (var line in SiegeIntel.Next(status)) Say(Loc.T("radio.intel", line), 2.5f);
        }

        private static void BreakIn()
        {
            Plugin.Log.LogInfo("[siege] The invasion's come while you're out on a raid: the radio hears it.");
            Say(Loc.T("radio.breakIn1"), 0f, "alarm");
            Say(Loc.T("radio.breakIn2"), 2.5f, "static");
            Say(Loc.T("radio.breakIn3"), 2.5f, "breach");
            Say(Loc.T("radio.breakIn4"), 3f, "static");
            Say(Loc.T("radio.lost"), 3f, "static");
            lost = true;
        }

        internal static void Update()
        {
            if (!inRaid || siege) return;
            var me = Singleton<GameWorld>.Instance?.MainPlayer;
            if (me == null) return;
            if (Time.unscaledTime >= nextHave)
            {
                nextHave = Time.unscaledTime + 1f;
                has = Carrying(me);
            }
            bool alive = me.HealthController != null && me.HealthController.IsAlive;
            if (!alive) { waiting.Clear(); showing = null; return; }

            if (has && !told && status != null) { told = true; Report(false); }
            if (!lost && invasionAt > 0f)
            {
                float left = invasionAt - Time.realtimeSinceStartup;
                if (left <= 0f)
                {
                    invasionAt = 0f;
                    if (has) BreakIn();
                    else { lost = true; Plugin.Log.LogInfo("[siege] The invasion's come while you're out on a raid (no radio on you to hear it)."); }
                }
                else if (has && nextMark < Marks.Length && left <= Marks[nextMark] * 60f)
                {
                    Say(Loc.T("radio.mark", Marks[nextMark]));
                    nextMark++;
                }
            }
            // Its key: a radio check, not more often than base will answer one.
            if (Plugin.TabletKey.Value.IsDown())
            {
                if (!has) SiegeState.Notify(Loc.T("radio.none"), 3f);
                else if (Time.unscaledTime - lastCheck >= CheckEvery) { lastCheck = Time.unscaledTime; Report(true); }
            }

            // The next line, once the one before has had its time.
            if (waiting.Count > 0 && Time.unscaledTime >= nextLineAt)
            {
                var (line, after, sound) = waiting.Peek();
                if (showing == null || Time.unscaledTime >= showingUntil - LineFor + after)
                {
                    waiting.Dequeue();
                    showing = line;
                    showingUntil = Time.unscaledTime + LineFor;
                    nextLineAt = Time.unscaledTime + .5f;
                    if (!string.IsNullOrEmpty(sound)) SiegeSounds.Play(sound);
                }
            }
            if (showing != null && Time.unscaledTime > showingUntil) showing = null;
        }

        private static bool Carrying(Player me)
        {
            if (TestCarry) return true;
            try { return me.Inventory?.Equipment?.GetAllItems().Any(i => i.StringTemplateId == SiegeIds.TabletTemplate) ?? false; }
            catch (Exception) { return false; }
        }

        /// <summary>The line being said, low in the middle of the screen, as a subtitle.</summary>
        internal static void Draw()
        {
            if (showing == null || Event.current.type != EventType.Repaint) return;
            SiegeUi.Prepare();
            if (style == null) style = SiegeUi.Style(TextAnchor.MiddleCenter, true);
            float unit = Screen.height / 1080f;
            float fade = Mathf.Clamp01((showingUntil - Time.unscaledTime) / .5f);
            var box = new Rect(Screen.width / 2f - 420f * unit, Screen.height - 190f * unit, 840f * unit, 30f * unit);
            SiegeUi.Fill(box, new Color(0f, 0f, 0f, .55f * fade));
            SiegeUi.Text(box, Loc.T("radio.tag") + "  " + showing, style, 15f * unit, new Color(.85f, .92f, .8f, fade));
        }
    }
}
