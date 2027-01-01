using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Comfort.Common;
using EFT;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using UnityEngine;

namespace HideoutSiege.Dev
{
    /// <summary>
    /// Plays practice sieges with nobody at the keyboard: launches one from the menu, hosts it through Fika, plays it out
    /// and goes back for the next. Everything it does is in the log as "[test]".
    ///   SIEGE_LOOPS=n     sieges in a row (1)          SIEGE_GOD        you take no damage
    ///   SIEGE_FAST        short prep, breaks and loot   SIEGE_AUTOKILL=s attackers on their way in die after s seconds
    ///   SIEGE_SHOTS=s     a screenshot every s seconds  SIEGE_MUTE       silent
    ///   SIEGE_QUIT        closes the game when done     SIEGE_STRESS=n   n asset unloads at the menu instead
    ///   SIEGE_LAST=a,b    each siege's last wave: a boss ("kaban"), "bd", or empty for the roll
    /// </summary>
    [BepInPlugin("jrs.hideoutsiege.dev", "Hideout Siege test driver", "0.0.2")]
    [BepInDependency("jrs.hideoutsiege")]
    public sealed class DevPlugin : BasePlugin
    {
        public override void Load()
        {
            Driver.Log = Log;
            Driver.Shots = Path.Combine(Path.GetDirectoryName(typeof(DevPlugin).Assembly.Location), "shots");
            Directory.CreateDirectory(Driver.Shots);
            if (Env("SIEGE_FAST") != null)
            {
                Action fast = () => { SiegeRules.Prepare = 15f; SiegeRules.BetweenWaves = 5f; SiegeRules.Loot = 10f; };
                fast();
                SiegeRules.Tested += fast;
            }
            AddComponent<Driver>();
            Log.LogInfo("[test] Driver running.");
        }

        internal static string Env(string name) => Environment.GetEnvironmentVariable(name);
    }

    public sealed class Driver : MonoBehaviour
    {
        public Driver(IntPtr pointer) : base(pointer) { }

        internal static ManualLogSource Log;
        internal static string Shots;

        private static readonly bool God = DevPlugin.Env("SIEGE_GOD") != null, Mute = DevPlugin.Env("SIEGE_MUTE") != null;
        private static readonly float AutoKill = float.TryParse(DevPlugin.Env("SIEGE_AUTOKILL"), out float k) ? k : -1f;
        private static readonly float ShotEvery = float.TryParse(DevPlugin.Env("SIEGE_SHOTS"), out float s) ? s : 20f;
        private int loops = int.TryParse(DevPlugin.Env("SIEGE_LOOPS"), out int n) ? n : 1;

        private enum Stage { Menu, Matchmaker, StartRaid, InRaid, Results, Done }
        private Stage stage;
        private float nextStep, stageSince, menuReadySince = -1f, nextShot, nextTelemetry, nextGod;
        private int launched, launchTries, shotIndex;
        private bool vtablesChecked, stressing;
        private static readonly string[] Last = DevPlugin.Env("SIEGE_LAST")?.Split(',') ?? new string[0];
        private static readonly int StressUnloads = int.TryParse(DevPlugin.Env("SIEGE_STRESS"), out int u) ? u : 0;
        private readonly Dictionary<BotOwner, float> seen = new Dictionary<BotOwner, float>();
        private readonly HashSet<string> phasesShot = new HashSet<string>();

        private void Update()
        {
            if (Mute) AudioListener.volume = 0f;
            if (stressing)
            {
                try { if (Stress.Step()) { stressing = false; Log.LogInfo("[test] All sieges done (stress)."); To(Stage.Done); } }
                catch (Exception e) { Log.LogError("[test] FAILED: stress: " + e); stressing = false; To(Stage.Done); }
                return;
            }
            try { Telemetry(); } catch (Exception e) { Log.LogWarning("[test] Telemetry: " + e.Message); }
            try { Pictures(); } catch (Exception e) { Log.LogWarning("[test] Pictures: " + e.Message); }
            if (Time.realtimeSinceStartup < nextStep) return;
            nextStep = Time.realtimeSinceStartup + 1f;
            try { Step(); }
            catch (Exception e) { Log.LogError("[test] " + e); nextStep = Time.realtimeSinceStartup + 5f; }
        }

        private void To(Stage next)
        {
            stage = next;
            stageSince = Time.realtimeSinceStartup;
        }

        private float InStage => Time.realtimeSinceStartup - stageSince;

        private void Step()
        {
            switch (stage)
            {
                case Stage.Menu:
                    if (!SiegeLauncher.MenuReady) { menuReadySince = -1f; return; }
                    if (!vtablesChecked)
                    {
                        vtablesChecked = true;
                        try { VTableCheck.Run(); } catch (Exception e) { Log.LogWarning("[test] vtable: " + e); }
                        if (StressUnloads > 0) { stressing = true; Stress.Begin(StressUnloads); return; }
                    }
                    if (SiegeDefeatScreen.Showing) { Log.LogInfo("[test] NEXT on the defeat screen."); SiegeDefeatScreen.Next(); return; }
                    if (menuReadySince < 0f) { menuReadySince = Time.realtimeSinceStartup; Shot("menu"); return; }
                    if (Time.realtimeSinceStartup - menuReadySince < 5f) return;
                    launched++;
                    Log.LogInfo($"[test] Launching practice siege {launched}.");
                    if (Last.Length > 0)
                    {
                        DefenceRating.ForceLast = Last[Mathf.Min(launched, Last.Length) - 1].Trim();
                        Log.LogInfo($"[test] This siege's last wave: {(DefenceRating.ForceLast.Length > 0 ? DefenceRating.ForceLast : "rolled")}.");
                    }
                    SiegeLauncher.Launch(SiegeLauncher.Practice);
                    launchTries = 0;
                    To(Stage.Matchmaker);
                    return;

                case Stage.Matchmaker:
                    if (PressFikaHost()) { Log.LogInfo("[test] Hosted through Fika."); To(Stage.StartRaid); return; }
                    // The menu can still be reloading the profile after a raid and drop the launch: again.
                    if (InStage > 30f && launchTries < 3)
                    {
                        launchTries++;
                        Log.LogInfo($"[test] The raid screen didn't open: launching again ({launchTries}).");
                        SiegeLauncher.Launch(SiegeLauncher.Practice);
                        stageSince = Time.realtimeSinceStartup;
                    }
                    else if (InStage > 30f) { Log.LogError("[test] FAILED: the Fika host screen never appeared."); To(Stage.Done); }
                    return;

                case Stage.StartRaid:
                    var start = GameObject.Find("FikaStartButton");
                    if (start != null)
                    {
                        start.GetComponent<EFT.UI.DefaultUIButton>().OnClick.Invoke();
                        Log.LogInfo("[test] Pressed Start Raid.");
                        To(Stage.InRaid);
                    }
                    else if (SiegeLauncher.InSiege) To(Stage.InRaid);
                    else if (InStage > 300f) { Log.LogError("[test] FAILED: never got to Start Raid."); To(Stage.Done); }
                    return;

                case Stage.InRaid:
                    if (Singleton<GameWorld>.Instantiated && Singleton<GameWorld>.Instance?.MainPlayer != null) return;
                    if (InStage < 20f) return;
                    Log.LogInfo($"[test] Siege {launched} over: through the results.");
                    To(Stage.Results);
                    return;

                case Stage.Results:
                    if (SiegeDefeatScreen.Showing) { Shot("defeat"); SiegeDefeatScreen.Next(); return; }
                    if (ClickMainMenu() || (SiegeLauncher.MenuReady && InStage > 10f))
                    {
                        loops--;
                        phasesShot.Clear();
                        seen.Clear();
                        menuReadySince = -1f;
                        if (loops > 0) { Log.LogInfo($"[test] Back to the menu for another siege ({loops} to go)."); To(Stage.Menu); }
                        else { Log.LogInfo($"[test] All sieges done ({launched})."); To(Stage.Done); }
                    }
                    else if (InStage > 180f) { Log.LogError("[test] FAILED: stuck on the results."); To(Stage.Done); }
                    return;

                case Stage.Done:
                    if (DevPlugin.Env("SIEGE_QUIT") != null && InStage > 10f) Application.Quit();
                    return;
            }
        }

        // Fika's matchmaker (its own injected UI): Host Raid, not on a headless.
        private bool PressFikaHost()
        {
            var script = AccessTools.TypeByName("Fika.Core.UI.Custom.MatchMakerUIScript");
            if (script == null || InStage < 4f) return false;
            var found = UnityEngine.Object.FindObjectOfType(Il2CppType.From(script));
            if (found == null) return false;
            var instance = typeof(Il2CppObjectBase).GetMethod(nameof(Il2CppObjectBase.TryCast)).MakeGenericMethod(script).Invoke(found, null);
            var ui = instance == null ? null : AccessTools.Field(script, "_fikaMatchMakerUi")?.GetValue(instance);
            if (ui == null) return false;
            var headless = Member(ui, "DedicatedToggle") as UnityEngine.UI.Toggle;
            if (headless != null) headless.isOn = false;
            if (!(Member(ui, "StartButton") is UnityEngine.UI.Button button)) return false;
            button.onClick.Invoke();
            return true;
        }

        private static object Member(object on, string name) =>
            AccessTools.Field(on.GetType(), name)?.GetValue(on) ?? AccessTools.Property(on.GetType(), name)?.GetValue(on);

        private bool ClickMainMenu()
        {
            var results = UnityEngine.Object.FindObjectOfType<EFT.UI.SessionEnd.SessionResultExitStatus>();
            if (results == null) return false;
            Shot("results");
            if (!(Member(results, "_mainMenuButton") is EFT.UI.DefaultUIButton button)) { Log.LogWarning("[test] No main menu button on the results."); return false; }
            button.OnClick.Invoke();
            Log.LogInfo("[test] Main menu from the results.");
            return true;
        }

        private void Telemetry()
        {
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            var me = world?.MainPlayer;
            if (me == null || !SiegeLauncher.InSiege) return;
            if (God && !SiegeCinematic.Active && Time.time >= nextGod)
            {
                nextGod = Time.time + .5f;
                try { me.ActiveHealthController?.SetDamageCoeff(0f); } catch (NullReferenceException) { }
            }
            if (Time.realtimeSinceStartup < nextTelemetry || !Singleton<IBotGame>.Instantiated) return;
            nextTelemetry = Time.realtimeSinceStartup + 10f;
            var bots = Singleton<IBotGame>.Instance.BotsController?.Bots?.BotOwners;
            int alive = 0, killed = 0;
            if (bots != null)
                foreach (var b in bots.ToList())
                {
                    if (b == null || b.IsDead) continue;
                    alive++;
                    if (!seen.ContainsKey(b)) seen[b] = Time.realtimeSinceStartup;
                    if (AutoKill >= 0f && SiegeState.Phase == SiegePhase.Fighting && !SiegeDirector.Waiting.Contains(b) && Time.realtimeSinceStartup - seen[b] > AutoKill)
                    {
                        try { b.GetPlayer.ActiveHealthController.Kill(EDamageType.Bullet); killed++; }
                        catch (Exception e) { Log.LogWarning("[test] Couldn't kill a " + b.Profile?.Info?.Settings?.Role + ": " + e.Message); }
                    }
                }
            float hp = me.ActiveHealthController?.GetBodyPartHealth(EBodyPart.Common).Current ?? -1f;
            Log.LogInfo($"[test] t phase={SiegeState.Phase} wave={SiegeState.Wave}/{SiegeState.TotalWaves} left={SiegeState.Remaining} bots={alive} killed={killed} fps={1f / Time.smoothDeltaTime:F0} hp={hp:F0} at={me.Position}");
        }

        private void Pictures()
        {
            if (!SiegeLauncher.InSiege) return;
            // Once at each phase (the camera, the prep, each wave), and every so often besides.
            string phase = $"{SiegeState.Phase}{(SiegeState.Phase == SiegePhase.Fighting ? SiegeState.Wave.ToString() : "")}";
            if (phasesShot.Add(phase)) { Shot(phase.ToLowerInvariant()); return; }
            if (Time.realtimeSinceStartup < nextShot) return;
            nextShot = Time.realtimeSinceStartup + (SiegeCinematic.Active ? 3f : ShotEvery);
            Shot(phase.ToLowerInvariant());
        }

        private void Shot(string what)
        {
            string file = Path.Combine(Shots, $"{DateTime.Now:HHmmss}_{shotIndex++:000}_{what}.png");
            ScreenCapture.CaptureScreenshot(file);
        }
    }
}
