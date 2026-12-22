using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using Comfort.Common;
using EFT;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace HideoutSiege.Dev
{
    /// <summary>
    /// The filmed 1.0.0 tests' parts outside the siege, each logging "[show] &lt;test id&gt;: ..." for cutting the clips:
    ///   SIEGE_BOARD       the threat board, each time the main menu's up and ready (and once more after the last raid)
    ///   SIEGE_SETTINGS    F12's settings window on this mod's settings, once
    ///   SIEGE_DECLINE     the invasion turned down from the alert (pressed twice), and the Hideout Raided screen
    ///   SIEGE_MODES       what each launch is: "practice,endless" (practice with the wave countdown hidden, endless on Hard,
    ///                     left with F10 after its second wave)
    ///   SIEGE_HIDEOUT_WALK  in the hideout, walking: the sentry and its arc, a shutter's switch, a monitor, the Security
    ///                     station, the front door's repair, and Hideout Interiors' Defences tab
    ///   SIEGE_RAID_DIE    in a normal raid, leave it 10 s after the radio's "Signal lost." (the invasion came while out)
    /// </summary>
    internal sealed class Tours : ILogListener
    {
        internal static readonly bool Board = On("SIEGE_BOARD"), Settings = On("SIEGE_SETTINGS"), Decline = On("SIEGE_DECLINE"),
            Walk = On("SIEGE_HIDEOUT_WALK"), RaidDie = On("SIEGE_RAID_DIE");
        internal static readonly string[] Modes = (Environment.GetEnvironmentVariable("SIEGE_MODES") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
        internal static bool Busy;
        private static bool boardThisVisit, settingsDone, declineDone, finalBoard, endlessLeft, raidDied;
        private static float signalLostAt = -1f;

        private static bool On(string name) => Environment.GetEnvironmentVariable(name) != null;

        private static void Show(string id, string what) => DevDriver.Log.LogInfo($"[show] {id}: {what}");

        internal static void Listen() => BepInEx.Logging.Logger.Listeners.Add(new Tours());

        public void LogEvent(object sender, LogEventArgs e)
        {
            string line = e.Data?.ToString();
            if (line != null && line.Contains("Radio:") && line.Contains("Signal lost")) signalLostAt = Time.realtimeSinceStartup;
        }

        public void Dispose() { }

        // ---- at the main menu -----------------------------------------------------------------------------------------

        /// <summary>A new visit to the main menu (back for another siege): the board's shown again.</summary>
        internal static void NewVisit() => boardThisVisit = false;

        /// <summary>From the driver's menu step, before it launches anything. True while something here is going on.</summary>
        internal static bool MenuStep(MonoBehaviour host)
        {
            if (Busy) return true;
            if (!SiegeLauncher.MenuReady) return false;
            if (Board && !boardThisVisit) { boardThisVisit = true; Busy = true; host.StartCoroutine(ShowBoard()); return true; }
            if (Settings && !settingsDone) { settingsDone = true; Busy = true; host.StartCoroutine(ShowSettings()); return true; }
            if (Decline && !declineDone) { declineDone = true; Busy = true; host.StartCoroutine(DoDecline()); return true; }
            return false;
        }

        /// <summary>After the last raid, back at the menu: the board once more before anything else.</summary>
        internal static bool FinalBoard(MonoBehaviour host)
        {
            if (!Board || finalBoard || Busy || !SiegeLauncher.MenuReady) return Busy;
            finalBoard = true;
            Busy = true;
            host.StartCoroutine(ShowBoard());
            return true;
        }

        private static IEnumerator ShowBoard()
        {
            yield return new WaitForSecondsRealtime(2f);
            Show("A1", "the threat board, open");
            SiegeThreatBoard.Open = true;
            yield return new WaitForSecondsRealtime(10f);
            SiegeThreatBoard.Open = false;
            Show("A1", "the threat board, closed");
            yield return new WaitForSecondsRealtime(2f);
            Busy = false;
        }

        private static IEnumerator ShowSettings()
        {
            var info = BepInEx.Bootstrap.Chainloader.PluginInfos.Values.FirstOrDefault(p => p.Metadata.GUID.IndexOf("configurationmanager", StringComparison.OrdinalIgnoreCase) >= 0);
            var manager = info?.Instance;
            var window = manager == null ? null : AccessTools.Property(manager.GetType(), "DisplayingWindow");
            if (window == null) { DevDriver.Log.LogWarning("[show] B1: no Configuration Manager to show the settings in."); Busy = false; yield break; }
            var search = AccessTools.Property(manager.GetType(), "SearchString");
            try { search?.SetValue(manager, "Last Stand"); } catch (Exception e) { DevDriver.Log.LogInfo("[show] B1: search: " + e.Message); }
            Show("B1", "F12's settings, on the siege's");
            window.SetValue(manager, true);
            yield return new WaitForSecondsRealtime(12f);
            window.SetValue(manager, false);
            try { search?.SetValue(manager, ""); } catch (Exception) { }
            Show("B1", "settings closed");
            yield return new WaitForSecondsRealtime(2f);
            Busy = false;
        }

        private static IEnumerator DoDecline()
        {
            var status = AccessTools.Field(typeof(MenuAlert), "status");
            float wait = Time.realtimeSinceStartup;
            while (!(status.GetValue(null) is SiegeStatus s && s.Invaded) && Time.realtimeSinceStartup - wait < 40f) yield return new WaitForSecondsRealtime(1f);
            if (!(status.GetValue(null) is SiegeStatus st && st.Invaded)) { DevDriver.Log.LogWarning("[show] A2: never invaded, nothing to decline."); Busy = false; yield break; }
            yield return new WaitForSecondsRealtime(3f);
            var asked = AccessTools.Field(typeof(MenuAlert), "declineAsked");
            var hidden = AccessTools.Field(typeof(MenuAlert), "hidden");
            Show("A2", "Decline pressed: are you sure?");
            asked.SetValue(null, Time.realtimeSinceStartup);
            yield return new WaitForSecondsRealtime(3f);
            Show("A2", "Decline pressed again: they're let in");
            asked.SetValue(null, -10f);
            hidden.SetValue(null, true);
            SiegeDecline.Start(() => { MenuAlert.Refresh(); });
            wait = Time.realtimeSinceStartup;
            while (SiegeDecline.Busy && Time.realtimeSinceStartup - wait < 40f) yield return new WaitForSecondsRealtime(.5f);
            wait = Time.realtimeSinceStartup;
            while (!SiegeDefeatScreen.Showing && Time.realtimeSinceStartup - wait < 40f) yield return new WaitForSecondsRealtime(.5f);
            if (SiegeDefeatScreen.Showing)
            {
                Show("A2", "Hideout Raided is up");
                yield return new WaitForSecondsRealtime(12f);
                SiegeDefeatScreen.Next();
                Show("A2", "Hideout Raided, NEXT");
            }
            else DevDriver.Log.LogWarning("[show] A2: no Hideout Raided screen after the decline.");
            yield return new WaitForSecondsRealtime(4f);
            Busy = false;
        }

        private static SiegeDifficulty tourDifficulty;
        private static bool difficultyHeld;

        /// <summary>The mode for this launch, and its settings: practice with the countdown hidden, endless on Hard.</summary>
        internal static string ModeFor(int launch)
        {
            if (Modes.Length == 0) return "";
            string mode = Modes[Mathf.Min(launch, Modes.Length - 1)].Trim().ToLowerInvariant();
            Plugin.ShowCountdown.Value = mode != "practice";
            tourDifficulty = mode == "endless" ? SiegeDifficulty.Hard : SiegeDifficulty.Normal;
            if (!difficultyHeld)
            {
                difficultyHeld = true;
                DevDriver.TestRules(() => SiegeRules.Difficulty = tourDifficulty);
            }
            else SiegeRules.Difficulty = tourDifficulty;
            Show(mode == "practice" ? "A3" : mode == "endless" ? "A4" : "R", $"launching {(mode.Length == 0 ? "a siege" : mode)}; wave countdown {(Plugin.ShowCountdown.Value ? "on" : "off")}, difficulty {SiegeRules.Difficulty}");
            return mode == "practice" ? SiegeLauncher.Practice : mode == "endless" ? SiegeLauncher.Endless : "";
        }

        // ---- in a siege or raid -----------------------------------------------------------------------------------------

        private static float rebuildNext;

        internal static void InRaid(Player me, bool host)
        {
            // Endless: F10 in the break after the second wave.
            if (host && !endlessLeft && SiegeLauncher.IsEndless && SiegeState.Phase == SiegePhase.Intermission && SiegeState.Wave >= 3 && SiegeDirector.Instance != null)
            {
                endlessLeft = true;
                Show("A4", $"F10 in the break after wave {SiegeState.Wave - 1}: leaving with what you've got");
                SiegeDirector.Instance.LeaveEndless();
            }
            // A defence they blew: rebuilt from its spot in a break.
            if (Showcase.On && SiegeState.Phase == SiegePhase.Intermission && Time.time >= rebuildNext)
            {
                rebuildNext = Time.time + 3f;
                var spot = UnityEngine.Object.FindObjectsOfType<SiegeRebuildSpot>().FirstOrDefault(s => s != null && s.gameObject.activeInHierarchy);
                var owner = me.GetComponent<GamePlayerOwner>();
                if (spot != null && owner != null)
                {
                    Showcase.Near(me, spot.transform.position, 1.8f, "a defence to rebuild");
                    var state = SiegeRebuild.ActionsFor(spot, owner);
                    var act = state?.Actions?.FirstOrDefault(a => !a.Disabled);
                    Show("G10", $"at a blown defence's spot: {(state?.Actions == null ? state?.Error ?? "nothing offered" : string.Join(", ", state.Actions.Select(a => a.Name + (a.Disabled ? " (disabled)" : ""))))}");
                    act?.Action();
                    rebuildNext = Time.time + 6f;
                }
            }
            // Out on a raid when they came: down 10 s after the radio loses its signal, so the raid ends.
            if (RaidDie && !raidDied && !SiegeLauncher.InSiege && signalLostAt > 0f && Time.realtimeSinceStartup - signalLostAt > 10f)
            {
                raidDied = true;
                // Ended as the siege's own exit does it (a kill doesn't take with the driver's god mode on in a raid).
                Show("J1", "leaving the raid to come home");
                var game = Singleton<AbstractGame>.Instance as BaseLocalGame<EftGamePlayerOwner>;
                if (game != null) game.Stop(me.ProfileId, ExitStatus.Runner, null);
                else DevDriver.Log.LogWarning("[show] J1: no game to leave.");
            }
        }

        // ---- the hideout, walking ---------------------------------------------------------------------------------------

        internal static IEnumerator HideoutWalk()
        {
            Busy = true;
            // Hideout Interiors' decor mode, on the Defences tab: on the overview, before walking about (it's the overview's).
            var interiors = AccessTools.TypeByName("HideoutInteriors.Interiors");
            var open = interiors == null ? null : AccessTools.Method(interiors, "OpenDecor");
            var shut = interiors == null ? null : AccessTools.Method(interiors, "CloseDecor");
            var tab = interiors == null ? null : AccessTools.Field(interiors, "tab");
            var fill = interiors == null ? null : AccessTools.Method(interiors, "FillTab");
            if (open != null && shut != null)
            {
                Show("C6", "decor mode");
                open.Invoke(null, null);
                yield return new WaitForSecondsRealtime(3f);
                try { tab?.SetValue(null, SiegeDecor.Tab); fill?.Invoke(null, null); Show("C6", "the Defences tab"); }
                catch (Exception e) { DevDriver.Log.LogWarning("[show] C6: " + e.Message); }
                yield return new WaitForSecondsRealtime(10f);
                shut.Invoke(null, null);
                Show("C6", "decor mode shut");
            }
            else Show("C6", "no Hideout Interiors decor mode");
            yield return new WaitForSecondsRealtime(2f);
            try { UnityEngine.Object.FindObjectOfType<EFT.Hideout.HideoutScreenOverlay>()?.EnterHideoutMode(); }
            catch (Exception e) { DevDriver.Log.LogWarning("[show] Couldn't walk about: " + e.Message); }
            Player me = null;
            float since = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - since < 40f)
            {
                me = Singleton<GameWorld>.Instance?.MainPlayer;
                if (me != null && me.Position.y > -100f) break;
                yield return new WaitForSecondsRealtime(1f);
            }
            if (me == null) { DevDriver.Log.LogWarning("[show] Nobody walking in the hideout."); Busy = false; yield break; }
            yield return new WaitForSecondsRealtime(4f);
            var owner = me.GetComponent<GamePlayerOwner>();

            // The sentry with its arc.
            var arc = UnityEngine.Object.FindObjectsOfType<SiegeSentryArc>().FirstOrDefault();
            if (arc != null)
            {
                Show("C8", $"the sentry and its arc at {arc.transform.position:F1}");
                yield return Watch(me, arc.transform.position, 4f, .6f, 7f);
            }
            else Show("C8", "no sentry placed");

            // A shutter's switch: down, then up.
            var sw = UnityEngine.Object.FindObjectsOfType<SiegeShutterSwitch>().OrderBy(s => (s.transform.position - SiegeBreach.Doorway).sqrMagnitude).FirstOrDefault();
            if (sw != null && owner != null)
            {
                Show("C4", $"a shutter's switch at {sw.transform.position:F1}");
                Stand(me, sw.transform.position, 2.4f, sw.Shutter != null ? sw.Shutter.position + Vector3.up * 1.2f : sw.transform.position);
                yield return new WaitForSecondsRealtime(2f);
                for (int i = 0; i < 2; i++)
                {
                    var acts = SiegeShutters.HideoutActions(sw, owner);
                    var act = acts?.Actions?.FirstOrDefault(a => !a.Disabled);
                    Show("C4", $"switch: {act?.Name ?? acts?.Error ?? "nothing offered"}");
                    act?.Action();
                    yield return new WaitForSecondsRealtime(5f);
                }
            }
            else Show("C4", "no shutter switch in the hideout");

            // A monitor, showing the cameras one after another.
            var monitors = AccessTools.Field(typeof(SiegeMonitors), "monitors")?.GetValue(null) as List<Transform>;
            var monitor = monitors?.FirstOrDefault(m => m != null);
            if (monitor != null)
            {
                Show("C5", $"a monitor at {monitor.position:F1}");
                Stand(me, monitor.position, 1.8f, monitor.position + Vector3.up * .9f, monitor.forward);
                for (int i = 0; i < 15; i++) { Showcase.Look(me, monitor.position + Vector3.up * .9f, .3f); yield return new WaitForSecondsRealtime(1f); }
            }
            else Show("C5", "no monitor placed");

            // The Security station: what it offers.
            var security = UnityEngine.Object.FindObjectsOfType<EFT.Hideout.HideoutArea>().FirstOrDefault(a => a.AreaTemplate != null && a.AreaTemplate.Type == EAreaType.Security);
            if (security != null)
            {
                Show("C7", "the Security station");
                yield return Watch(me, security.transform.position, 2.6f, 1.0f, 8f);
            }

            // The front door, blown last time: its repair.
            if (Stand(me, SiegeBreach.Doorway, 2.4f, SiegeBreach.Doorway + Vector3.up * 1.1f, -SiegeBreach.Outward))
            {
                Show("H3", "the front door, from inside");
                for (int i = 0; i < 8; i++) { Showcase.Look(me, SiegeBreach.Doorway + Vector3.up * 1.1f, .4f); yield return new WaitForSecondsRealtime(1f); }
            }

            yield return new WaitForSecondsRealtime(3f);
            DevDriver.Log.LogInfo("[show] Hideout walk done.");
            Busy = false;
        }

        // Stood about `range` from it, looking at it, for a while.
        private static IEnumerator Watch(Player me, Vector3 at, float range, float height, float seconds, Vector3? facing = null)
        {
            Stand(me, at, range, at + Vector3.up * height, facing);
            for (float t = 0f; t < seconds; t += .5f) { Showcase.Look(me, at + Vector3.up * height, .3f); yield return new WaitForSecondsRealtime(.5f); }
        }

        // Somewhere on the hideout's floor about `range` from `at` with room to stand and `look` in sight (in front of it, if
        // `facing` is given). The hideout has no navmesh, so it's found with the floor and walls' own colliders.
        internal static bool Stand(Player me, Vector3 at, float range, Vector3 look, Vector3? facing = null)
        {
            int mask = EFTHardSettings.Instance.MOVEMENT_MASK;
            int sight = LayerMask.GetMask("HighPolyCollider", "Terrain");
            Vector3 best = default;
            float bestScore = float.MaxValue;
            for (int i = 0; i < 24; i++)
            {
                float r = range * (i < 12 ? 1f : .7f);
                float a = i * 30f * Mathf.Deg2Rad;
                Vector3 way = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                Vector3 p = at + way * r;
                if (!Physics.Raycast(new Vector3(p.x, at.y + 1.6f, p.z), Vector3.down, out var floor, 4f, mask)) continue;
                Vector3 feet = floor.point;
                if (Physics.CheckCapsule(feet + Vector3.up * .45f, feet + Vector3.up * 1.6f, .25f, mask)) continue;
                if (sight != 0 && Physics.Linecast(feet + Vector3.up * 1.5f, look, sight)) continue;
                // In front of it if it has a front; else the nearest to where you are.
                float score = facing.HasValue ? -Vector3.Dot(way, facing.Value.normalized) : (feet - me.Position).sqrMagnitude * .01f;
                if (score < bestScore) { bestScore = score; best = feet; }
            }
            if (bestScore == float.MaxValue) { DevDriver.Log.LogInfo($"[show] Nowhere to stand near {at:F1}."); return false; }
            me.Teleport(best, true);
            Showcase.Look(me, look, 1f);
            return true;
        }
    }
}
