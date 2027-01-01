using System;
using System.Linq;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using BepInEx.Unity.IL2CPP.Configuration;
using EFT;
using UnityEngine;

namespace HideoutSiege
{
    [BepInPlugin("jrs.hideoutsiege", "Tushonka: Hideout Last Stand", "3.0.0")]
    [BepInDependency("com.fika.core", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("xyz.drakia.bigbrain", BepInDependency.DependencyFlags.SoftDependency)]
    // Required: the Defences (sandbags, steel, barbed wire, shields, cameras) are placed with it. Without it, BepInEx won't load this.
    // BepInEx 6 reads a bare version as that version exactly: these are minimums. 2.0.0 is its SPT 5 port.
    [BepInDependency("jrs.hideoutinteriors", ">=2.0.0")]
    // Required: the siege's rooms (Surveillance, the Barracks), the tunnel, and the shared hideout's live layouts need it (1.5.0 has the hooks).
    [BepInDependency("jrs.hideoutextensions", ">=2.0.0")]
    public sealed class Plugin : BasePlugin
    {
        // The csproj's <Version>: the trace's header, and what co-op players compare.
        internal static readonly string Version = typeof(Plugin).Assembly.GetName().Version.ToString(3);

        internal static new SiegeLog Log;
        internal static string Folder;
        // Where coroutines run, and Unity's Update and OnGUI reach the mod: the plugin itself isn't a MonoBehaviour.
        internal static PluginRunner Instance;
        private static int mainThread = -1;

        /// <summary>Whether this is Unity's own thread (where Time and the scene can be asked).</summary>
        internal static bool OnMainThread => System.Threading.Thread.CurrentThread.ManagedThreadId == mainThread;
        internal static ConfigEntry<bool> Cinematic, Announcements;
        internal static ConfigEntry<float> Volume;
        internal static ConfigEntry<KeyCode> LeaveKey, AllowKey, DeclineKey, CamModeKey, PreviewKey;
        internal static ConfigEntry<KeyboardShortcut> TabletKey;
        internal static ConfigEntry<bool> TriggerNow;
        internal static ConfigEntry<bool> ShowCountdown, KillCounter, HostilesLeft, BreachMarkers, CamBlips, CamBeep, CarrierMarker;
        internal static ConfigEntry<bool> LeanShadows, LeanBodies, LeanAnimators, LeanReflections;
        internal static ConfigEntry<SiegeLeanPreset> LeanPreset;
        internal static ConfigEntry<int> LeanLights;
        internal static ConfigEntry<float> LeanDistance, LeanDetail;
        public override void Load()
        {
            mainThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
            Log = new SiegeLog(base.Log);
            // First, so the trace has everything from here on (see SiegeTrace).
            SiegeTrace.Start();
            Folder = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
            Loc.Load();
            Cinematic = Config.Bind("Siege", "Opening cinematic", true, Describe("Siege", "openingCinematic"));
            Announcements = Config.Bind("Siege", "Announcements", true, Describe("Siege", "announcements"));
            Volume = Config.Bind("Siege", "Volume", .8f, Describe("Siege", "volume", new AcceptableValueRange<float>(0f, 1f)));
            LastWaveShares.Bind(Config);
            var presetShown = Describe("Performance", "leanPreset");
            if (presetShown.Tags != null && presetShown.Tags.Length > 0 && presetShown.Tags[0] is ConfigurationManagerAttributes first) first.Order = 10;
            LeanPreset = Config.Bind("Performance", "Preset", SiegeLeanPreset.Balanced, presetShown);
            LeanShadows = Config.Bind("Performance", "Small things cast no shadow", true, Describe("Performance", "leanShadows", null, advanced: true));
            LeanLights = Config.Bind("Performance", "Lights casting shadows", 4, Describe("Performance", "leanLights", new AcceptableValueRange<int>(0, 16), advanced: true));
            LeanDistance = Config.Bind("Performance", "Small things drawn within (m)", 25f, Describe("Performance", "leanDistance", new AcceptableValueRange<float>(0f, 100f), advanced: true));
            LeanBodies = Config.Bind("Performance", "Bodies out of sight not drawn", true, Describe("Performance", "leanBodies", null, advanced: true));
            LeanDetail = Config.Bind("Performance", "Detail at a distance (LOD bias cap)", 0f, Describe("Performance", "leanDetail", new AcceptableValueRange<float>(0f, 4f), advanced: true));
            LeanAnimators = Config.Bind("Performance", "Props out of sight stay still", true, Describe("Performance", "leanAnimators", null, advanced: true));
            LeanReflections = Config.Bind("Performance", "Reflections drawn once", true, Describe("Performance", "leanReflections", null, advanced: true));
            SiegeLean.BindPresets();
            ShowCountdown = Config.Bind("HUD", "Wave countdown", true, Describe("HUD", "waveCountdown"));
            KillCounter = Config.Bind("HUD", "Kill counter", false, Describe("HUD", "killCounter"));
            HostilesLeft = Config.Bind("HUD", "Hostiles left", false, Describe("HUD", "hostilesLeft"));
            BreachMarkers = Config.Bind("HUD", "Breach markers", true, Describe("HUD", "breachMarkers"));
            CamBlips = Config.Bind("HUD", "Camera blips", true, Describe("HUD", "cameraBlips"));
            CamBeep = Config.Bind("HUD", "Camera blip beep", true, Describe("HUD", "cameraBlipBeep"));
            CarrierMarker = Config.Bind("HUD", "Stolen gun marker", true, Describe("HUD", "stolenGunMarker"));
            LeaveKey = Config.Bind("Siege", "Leave key", KeyCode.F8, Describe("Siege", "leaveKey"));
            AllowKey = Config.Bind("Siege", "Allow key", KeyCode.F2, Describe("Siege", "allowKey", null, advanced: true));
            DeclineKey = Config.Bind("Siege", "Decline key", KeyCode.F3, Describe("Siege", "declineKey", null, advanced: true));
            TabletKey = Config.Bind("Tablet", "Open tablet shortcut", new KeyboardShortcut(KeyCode.T, KeyCode.LeftControl), Describe("Tablet", "tabletKey"));
            CamModeKey = Config.Bind("Tablet", "Camera mode key", KeyCode.F5, Describe("Tablet", "cameraModeKey", null, advanced: true));
            PreviewKey = Config.Bind("Tablet", "Camera preview key", KeyCode.F6, Describe("Tablet", "cameraPreviewKey", null, advanced: true));
            TriggerNow = Config.Bind("Testing", "Invade my hideout now", false, Describe("Testing", "invadeMyHideoutNow", null, advanced: true));
            TriggerNow.SettingChanged += (_, __) =>
            {
                if (!TriggerNow.Value) return;
                TriggerNow.Value = false;
                SiegeBackend.Trigger();
                MenuAlert.Refresh();
            };
            SiegeSounds.Load();
            Net.Load();
            SiegePush.Load();
            SiegeSandbags.OfferAsDecor();
            SiegeSteel.Offer();
            SiegeBarbedWire.Offer();
            SiegeShield.Offer();
            SiegeCctv.Offer();
            SiegeMonitors.Offer();
            Patches.EnableAll();
            UnloadFreeze.Load();
            SiegeDoorUpgrades.Patch();
            SiegeSentryLoad.Patch();
            try { BackOutPatch.Apply(); }
            catch (System.Exception e) { Log.LogWarning("[siege] Leaving before the breach: " + e.Message); }
            Instance = AddComponent<PluginRunner>();
            // Nothing's laid out with GUILayout: OnGUI needn't be called the extra time a frame to lay it out.
            Instance.useGUILayout = false;
            Log.LogInfo("Hideout Last Stand loaded.");
        }

        /// <summary>
        /// A setting's name, section and description in the game's language, as the F12 panel shows them. The names in the
        /// settings file stay as they are, so a change of language never loses anyone's settings.
        /// </summary>
        internal static ConfigDescription Describe(string section, string id, AcceptableValueBase range = null, bool advanced = false)
        {
            var shown = new ConfigurationManagerAttributes { IsAdvanced = advanced ? true : (bool?)null };
            void Name()
            {
                shown.DispName = Loc.T("cfg." + id);
                shown.Category = Loc.T("cfg.section." + section.ToLowerInvariant().Replace(' ', '_'));
            }
            Name();
            // The names follow a change of language; the descriptions are fixed once bound, and follow at the next start.
            Loc.Changed += Name;
            return new ConfigDescription(Loc.T("cfg." + id + ".desc"), range, shown);
        }

        // Every plugin has loaded by now, so other mods' types can be found by name.
        internal static void Start()
        {
            SiegeCompat.ApplyEarly();
            SharedLayouts.Patch();
            SharedLocks.Patch();
            SharedRacks.Patch();
            SiegeAreas.Hook();
            SiegeTrace.Gauge("crew", SiegeCrew.Gauge);
            SiegeTrace.Gauge("shared", SharedHideout.Gauge);
            SiegeTrace.Gauge("siege", SiegeDirector.Gauge);
        }

        private static float nextSlow;

        private static readonly System.Collections.Generic.HashSet<string> updateErrors = new System.Collections.Generic.HashSet<string>();

        // Unity's own log doesn't reach LogOutput.log with some mod lists, so an exception here went unseen. Each part runs
        // on its own: one that throws (every frame, say) is logged once for each kind, and the rest still run (with all of
        // them in one try, every part after the one that threw stopped running).
        private static System.Action[] parts, drawers;
        private static string[] partNames, drawerNames;
        private static readonly double MsPerTick = 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        // A part's name for the trace: its class and method (a lambda by its place in the list).
        private static string[] Names(System.Action[] list) => list.Select((a, i) =>
            a.Method.Name.IndexOf('<') >= 0 ? "part " + i : a.Method.DeclaringType?.Name + "." + a.Method.Name).ToArray();

        internal static void Update()
        {
            UnloadFreeze.Release();
            if (parts == null) { parts = Parts(); partNames = Names(parts); }
            bool timed = SiegeTrace.On;
            for (int i = 0; i < parts.Length; i++)
            {
                long started = timed ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                try { parts[i](); }
                catch (System.Exception e) { Report("the update", e); }
                if (timed) SiegeTrace.Cost(partNames[i], (float)((System.Diagnostics.Stopwatch.GetTimestamp() - started) * MsPerTick));
            }
        }

        private static void Report(string where, System.Exception e)
        {
            string key = where + e.GetType().Name + (e.StackTrace ?? "").Split('\n')[0];
            if (updateErrors.Add(key)) Log.LogError("[siege] In " + where + ": " + e);
        }

        private static System.Action[] Parts() => new System.Action[]
        {
            SiegeTrace.Tick,
            // The UI's font and textures made while the game's still loading (a third of a second, which froze the menu as it appeared).
            () => { if (Time.frameCount == 20) SiegeUi.Prepare(); },
            () => Loc.Tick(Time.unscaledTime),
            SiegeUiShield.Update,
            MenuAlert.Update,
            SiegeBreach.Update,
            SiegeNoGo.Update,
            SiegeBodies.Update,
            SiegeDoorUpgrades.Update,
            SiegeAreas.Update,
            SiegeCrew.Update,
            SiegeHideoutSounds.Update,
            SiegeShutters.HideoutTick,
            SiegeSentryArc.HideoutTick,
            SiegeSentryLoad.Update,
            SiegeSentryPlacers.Tick,
            SiegeBarracks.PatchLater,
            SiegeAreas.PatchLater,
            SiegeDefeatScreen.Update,
            // None of these needs to be the frame something changes: once a second does.
            () =>
            {
                if (Time.unscaledTime < nextSlow) return;
                nextSlow = Time.unscaledTime + 1f;
                SiegeGun.OfferAsDecor();
                SiegeMannequins.Remember();
                SiegeTextures.Tick();
            },
            LeaveKeys,
            SiegeAsk.Update,
            SiegeAfterAction.Update,
            SiegeSmoke.Update,
            SiegeFlashes.Update,
            SiegeGas.Update,
            SiegeGear.SearchWorn,
            SiegeStuckItems.Update,
            SiegeLean.Update,
            SiegeIntel.Update,
            SiegeGiveWay.Update,
            SiegeRebuild.Update,
            SiegeCctv.Update,
            SiegeCctvView.Update,
            SiegeRadio.Update,
            SiegeMonitors.Update,
            SiegeCameraPreview.Update,
            SiegeShutters.Update,
            SiegePower.Update,
            SharedHideout.Update,
        };

        private static void LeaveKeys()
        {
            if (SiegeState.Phase == SiegePhase.Won && Input.GetKeyDown(LeaveKey.Value)) SiegeExit.Leave(ExitStatus.Survived);
            // Endless: leave in a break, with what you've got.
            else if (SiegeState.Phase == SiegePhase.Intermission && SiegeLauncher.IsEndless && Input.GetKeyDown(LeaveKey.Value))
            {
                if (SiegeDirector.Instance != null) SiegeDirector.Instance.LeaveEndless();
                // A headless's siege: nobody's at the headless to end it, so the one who started it does, for everyone.
                else if (Net.IsClient && SiegeOwner.IsMe) Net.Act("leaveEndless");
                else SiegeExit.Leave(ExitStatus.Survived);
            }
        }

        internal static void OnGUI()
        {
            if (drawers == null)
                drawers = new System.Action[]
                {
                    MenuAlert.Draw, SiegeCctvView.Draw, SiegeCameraPreview.Draw, SiegeHud.Draw, SiegeRadio.Draw, SiegeDefeatScreen.Draw,
                    SharedHideout.Draw, SharedPuppets.Draw,
                };
            if (drawerNames == null) drawerNames = Names(drawers).Select(n => "draw " + n).ToArray();
            bool timed = SiegeTrace.On;
            for (int i = 0; i < drawers.Length; i++)
            {
                long started = timed ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                try { drawers[i](); if (timed) SiegeTrace.Cost(drawerNames[i], (float)((System.Diagnostics.Stopwatch.GetTimestamp() - started) * MsPerTick)); }
                catch (System.Exception e)
                {
                    // What it had set, put back for the next one.
                    GUI.color = Color.white;
                    GUI.matrix = Matrix4x4.identity;
                    GUI.enabled = true;
                    Report("drawing", e);
                }
            }
        }
    }

    /// <summary>Unity's calls into the mod: Start once every plugin's loaded, then Update and OnGUI each frame.</summary>
    public sealed class PluginRunner : MonoBehaviour
    {
        public PluginRunner(IntPtr pointer) : base(pointer) { }

        private void Start() => Plugin.Start();
        private void Update() => Plugin.Update();
        private void OnGUI() => Plugin.OnGUI();
    }
}
