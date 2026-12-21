using System.Linq;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace HideoutSiege
{
    [BepInPlugin(Id, "Tushonka: Hideout Last Stand", Version)]
    [BepInDependency("com.fika.core", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("xyz.drakia.bigbrain", BepInDependency.DependencyFlags.SoftDependency)]
    // Required: the Defences (sandbags, steel, barbed wire, shields, cameras) are placed with it. Without it, BepInEx won't load this.
    [BepInDependency("jrs.hideoutinteriors", "1.2.0")]
    // Required: the siege's rooms (Surveillance, the Barracks), the tunnel, and the shared hideout's live layouts need it (1.5.0 has the hooks).
    [BepInDependency("jrs.hideoutextensions", "1.5.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Id = "jrs.hideoutsiege";
        public const string Version = "1.0.4";

        internal static ManualLogSource Log;
        internal static string Folder;
        internal static Plugin Instance;
        private static int mainThread = -1;

        /// <summary>Whether this is Unity's own thread (where Time and the scene can be asked).</summary>
        internal static bool OnMainThread => System.Threading.Thread.CurrentThread.ManagedThreadId == mainThread;
        internal static ConfigEntry<bool> Cinematic, Announcements;
        internal static ConfigEntry<float> Volume, PrepTime, WaveDelay, LootTime, ShutterSeconds;
        internal static ConfigEntry<int> MaxAlive, MorePerPlayer, ShutterCharges, ChargesPerWave;
        internal static ConfigEntry<KeyCode> LeaveKey, AllowKey, DeclineKey, CamModeKey, PreviewKey;
        internal static ConfigEntry<KeyboardShortcut> TabletKey;
        internal static ConfigEntry<bool> TriggerNow, SharedButton;
        internal static ConfigEntry<bool> ShowCountdown, KillCounter, BreachMarkers, CamBlips, CamBeep, CarrierMarker, AlarmShutters, VaryPrep, Reinforcements, SiegeEvents, SmarterAttackers, Objectives, TeammatesHold;
        internal static ConfigEntry<SiegeDifficulty> Difficulty;
        internal static ConfigEntry<SiegeFrequency> Frequency;
        internal static ConfigEntry<float> MinHours, MaxHours;
        internal static ConfigEntry<bool> LeanShadows, LeanBodies, LeanAnimators, LeanReflections;
        internal static ConfigEntry<SiegeLeanPreset> LeanPreset;
        internal static ConfigEntry<int> LeanLights;
        internal static ConfigEntry<float> LeanDistance, LeanDetail;
        private void Awake()
        {
            Instance = this;
            mainThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
            Log = Logger;
            // First, so the trace has everything from here on (see SiegeTrace).
            SiegeTrace.Start();
            // Nothing's laid out with GUILayout: OnGUI needn't be called the extra time a frame to lay it out.
            useGUILayout = false;
            Folder = Path.GetDirectoryName(Info.Location);
            Loc.Load();
            Cinematic = Config.Bind("Siege", "Opening cinematic", true, Describe("Siege", "openingCinematic"));
            Announcements = Config.Bind("Siege", "Announcements", true, Describe("Siege", "announcements"));
            Volume = Config.Bind("Siege", "Volume", .8f, Describe("Siege", "volume", new AcceptableValueRange<float>(0f, 1f)));
            PrepTime = Config.Bind("Siege", "Seconds to prepare", 60f, Describe("Siege", "secondsToPrepare", new AcceptableValueRange<float>(10f, 300f), advanced: true));
            WaveDelay = Config.Bind("Siege", "Seconds between waves", 25f, Describe("Siege", "secondsBetweenWaves", new AcceptableValueRange<float>(0f, 180f), advanced: true));
            MaxAlive = Config.Bind("Siege", "Attackers at once", 7, Describe("Siege", "attackersAtOnce", new AcceptableValueRange<int>(1, 20), advanced: true));
            MorePerPlayer = Config.Bind("Siege", "Bigger waves per extra player (%)", 50, Describe("Siege", "biggerWavesPerExtraPlayer", new AcceptableValueRange<int>(0, 200), advanced: true));
            LastWaveShares.Bind(Config);
            LootTime = Config.Bind("Siege", "Seconds to loot after winning", 60f, Describe("Siege", "secondsToLootAfterWinning", new AcceptableValueRange<float>(10f, 900f), advanced: true));
            Difficulty = Config.Bind("Siege", "Difficulty", SiegeDifficulty.Normal, Describe("Siege", "difficulty"));
            Frequency = Config.Bind("Siege", "Invasion frequency", SiegeFrequency.Server, Describe("Siege", "invasionFrequency"));
            MinHours = Config.Bind("Siege", "Custom frequency: fewest hours between", 1f, Describe("Siege", "customMinHours", new AcceptableValueRange<float>(.25f, 48f), advanced: true));
            MaxHours = Config.Bind("Siege", "Custom frequency: most hours between", 3f, Describe("Siege", "customMaxHours", new AcceptableValueRange<float>(.25f, 48f), advanced: true));
            Frequency.SettingChanged += (_, __) => SiegeBackend.FrequencyChanged();
            MinHours.SettingChanged += (_, __) => { if (Frequency.Value == SiegeFrequency.Custom) SiegeBackend.FrequencyChanged(); };
            MaxHours.SettingChanged += (_, __) => { if (Frequency.Value == SiegeFrequency.Custom) SiegeBackend.FrequencyChanged(); };
            VaryPrep = Config.Bind("Siege", "Preparation time varies", true, Describe("Siege", "preparationTimeVaries", null, advanced: true));
            SiegeEvents = Config.Bind("Siege", "Siege events", true, Describe("Siege", "siegeEvents", null, advanced: true));
            Objectives = Config.Bind("Siege", "Objectives", true, Describe("Siege", "objectives", null, advanced: true));
            SmarterAttackers = Config.Bind("Siege", "Smarter attackers", true, Describe("Siege", "smarterAttackers", null, advanced: true));
            TeammatesHold = Config.Bind("Siege", "Teammates hold posts", true, Describe("Siege", "teammatesHold", null, advanced: true));
            Reinforcements = Config.Bind("Siege", "Reinforcements", true, Describe("Siege", "reinforcements", null, advanced: true));
            ShutterCharges = Config.Bind("Siege", "Charges to blow a shutter", 2, Describe("Siege", "chargesToBlowAShutter", new AcceptableValueRange<int>(1, 5), advanced: true));
            ChargesPerWave = Config.Bind("Siege", "Breaching charges a wave", 4, Describe("Siege", "breachingChargesAWave", new AcceptableValueRange<int>(1, 20), advanced: true));
            ShutterSeconds = Config.Bind("Siege", "Seconds for a shutter to roll", 2f, Describe("Siege", "secondsForAShutterToRoll", new AcceptableValueRange<float>(.5f, 8f), advanced: true));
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
            KillCounter = Config.Bind("HUD", "Kill counter", true, Describe("HUD", "killCounter"));
            BreachMarkers = Config.Bind("HUD", "Breach markers", true, Describe("HUD", "breachMarkers"));
            CamBlips = Config.Bind("HUD", "Camera blips", true, Describe("HUD", "cameraBlips"));
            CamBeep = Config.Bind("HUD", "Camera blip beep", true, Describe("HUD", "cameraBlipBeep"));
            CarrierMarker = Config.Bind("HUD", "Stolen gun marker", true, Describe("HUD", "stolenGunMarker"));
            AlarmShutters = Config.Bind("Siege", "Shutters drop on an alarm", true, Describe("Siege", "shuttersDropOnAlarm", null, advanced: true));
            LeaveKey = Config.Bind("Siege", "Leave key", KeyCode.F10, Describe("Siege", "leaveKey"));
            AllowKey = Config.Bind("Siege", "Allow key", KeyCode.F7, Describe("Siege", "allowKey", null, advanced: true));
            DeclineKey = Config.Bind("Siege", "Decline key", KeyCode.F8, Describe("Siege", "declineKey", null, advanced: true));
            TabletKey = Config.Bind("Tablet", "Open tablet shortcut", new KeyboardShortcut(KeyCode.T, KeyCode.LeftControl), Describe("Tablet", "tabletKey"));
            CamModeKey = Config.Bind("Tablet", "Camera mode key", KeyCode.F5, Describe("Tablet", "cameraModeKey", null, advanced: true));
            PreviewKey = Config.Bind("Tablet", "Camera preview key", KeyCode.F6, Describe("Tablet", "cameraPreviewKey", null, advanced: true));
            SharedButton = Config.Bind("Siege", "Shared Hideout button", true, Describe("Siege", "sharedHideoutButton", null, advanced: true));
            SharedButton.SettingChanged += (_, __) => SharedHideout.OfferChanged();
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
            new Harmony(Id).PatchAll(typeof(Plugin).Assembly);
            SiegeDoorUpgrades.Patch(new Harmony(Id + ".door"));
            SiegeSentryLoad.Patch(new Harmony(Id + ".sentryload"));
            try { BackOutPatch.Apply(new Harmony(Id + ".backout")); }
            catch (System.Exception e) { Logger.LogWarning("[siege] Leaving before the breach: " + e.Message); }
            Logger.LogInfo("Hideout Last Stand loaded.");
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
        private void Start()
        {
            SiegeCompat.ApplyEarly();
            SharedLayouts.Patch();
            SharedLocks.Patch(new Harmony(Id + ".locks"));
            SharedRacks.Patch(new Harmony(Id + ".racks"));
            SiegeAreas.Hook();
            SiegeTrace.Gauge("crew", SiegeCrew.Gauge);
            SiegeTrace.Gauge("shared", SharedHideout.Gauge);
            SiegeTrace.Gauge("siege", SiegeDirector.Gauge);
        }

        private float nextSlow;

        private static Harmony barracksHarmony;

        private static readonly System.Collections.Generic.HashSet<string> updateErrors = new System.Collections.Generic.HashSet<string>();

        // Unity's own log doesn't reach LogOutput.log with some mod lists, so an exception here went unseen. Each part runs
        // on its own: one that throws (every frame, say) is logged once for each kind, and the rest still run (with all of
        // them in one try, every part after the one that threw stopped running).
        private System.Action[] parts, drawers;
        private string[] partNames, drawerNames;
        private static readonly double MsPerTick = 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        // A part's name for the trace: its class and method (a lambda by its place in the list).
        private static string[] Names(System.Action[] list) => list.Select((a, i) =>
            a.Method.Name.IndexOf('<') >= 0 ? "part " + i : a.Method.DeclaringType?.Name + "." + a.Method.Name).ToArray();

        private void Update()
        {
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

        private System.Action[] Parts() => new System.Action[]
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
            () => SiegeBarracks.PatchLater(barracksHarmony ?? (barracksHarmony = new Harmony(Id + ".barracks"))),
            () => SiegeAreas.PatchLater(barracksHarmony),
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
                else SiegeExit.Leave(ExitStatus.Survived);
            }
        }

        private void OnGUI()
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
}
