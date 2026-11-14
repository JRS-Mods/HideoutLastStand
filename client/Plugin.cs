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
    // Required: the Defences (sandbags, steel, barbed wire, mounted gun) are placed with it. Without it, BepInEx won't load this.
    [BepInDependency("jrs.hideoutinteriors", "0.2.0")]
    [BepInDependency("jrs.hideoutextensions", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Id = "jrs.hideoutsiege";
        public const string Version = "1.0.0";

        internal static ManualLogSource Log;
        internal static string Folder;
        internal static Plugin Instance;
        internal static ConfigEntry<bool> Cinematic, Announcements;
        internal static ConfigEntry<float> Volume, PrepTime, WaveDelay, LootTime;
        internal static ConfigEntry<int> MaxAlive, MorePerPlayer;
        internal static ConfigEntry<KeyCode> LeaveKey, AllowKey, DeclineKey;
        internal static ConfigEntry<bool> TriggerNow;
        internal static ConfigEntry<bool> ShowCountdown, KillCounter, BreachMarkers, VaryPrep, Reinforcements, SiegeEvents, SmarterAttackers, Objectives;
        internal static ConfigEntry<SiegeDifficulty> Difficulty;
        private void Awake()
        {
            Instance = this;
            Log = Logger;
            Folder = Path.GetDirectoryName(Info.Location);
            Cinematic = Config.Bind("Siege", "Opening cinematic", true, "Play the opening cinematic. Space skips it.");
            Announcements = Config.Bind("Siege", "Announcements", true, "Show the big messages across the screen, like THEY'RE BREACHING and BREACH. The wave counter and timers stay either way.");
            Volume = Config.Bind("Siege", "Volume", .8f, new ConfigDescription("How loud the siren and stingers are.", new AcceptableValueRange<float>(0f, 1f)));
            PrepTime = Config.Bind("Siege", "Seconds to prepare", 60f, new ConfigDescription("From waking up to the door blowing.", new AcceptableValueRange<float>(10f, 300f)));
            WaveDelay = Config.Bind("Siege", "Seconds between waves", 25f, new ConfigDescription("Time to heal, reload and loot.", new AcceptableValueRange<float>(0f, 180f)));
            MaxAlive = Config.Bind("Siege", "Attackers at once", 7, new ConfigDescription("The hideout is small, and more than this gets crowded. The rest wait their turn.", new AcceptableValueRange<int>(1, 20)));
            MorePerPlayer = Config.Bind("Siege", "Bigger waves per extra player (%)", 50, new ConfigDescription("In co-op, each wave is this much bigger for every player after the first: at 50, four of you face waves two and a half times the size, and one more attacker at a time for each extra player (up to 10). 0 turns it off. The host's setting counts.", new AcceptableValueRange<int>(0, 200)));
            LastWaveShares.Bind(Config);
            LootTime = Config.Bind("Siege", "Seconds to loot after winning", 60f, new ConfigDescription("You leave as survived when this runs out. What you've put in your stash, or in bags from your racks, is kept.", new AcceptableValueRange<float>(10f, 900f)));
            Difficulty = Config.Bind("Siege", "Difficulty", SiegeDifficulty.Normal, "Easy: smaller waves of steadier shots, and they take a little less if they win. Hard: bigger waves of better shots, and they take more. Hardcore: bigger still, their best, and more taken again. The host's setting counts.");
            VaryPrep = Config.Bind("Siege", "Preparation time varies", true, "Some invasions catch you less ready: the time to prepare is anywhere from half the setting to all of it (never under 15 seconds).");
            SiegeEvents = Config.Bind("Siege", "Siege events", true, "One or two of these each invasion: smoke from the damaged ventilation, a power surge that trips the breaker, a few of them getting in with no warning, or the tunnel wall caving in. The host's setting counts.");
            Objectives = Config.Bind("Siege", "Objectives", true, "Things worth doing beyond holding out, paid by message if you hold: keep the generator running, keep them out of the Intelligence Center, stop the thief, take a prisoner, and get a stolen gun back. The host's setting counts.");
            SmarterAttackers = Config.Bind("Siege", "Smarter attackers", true, "Flashbangs through what they blow, both ways in at once, a scout who tells them which way you're weaker, a saboteur for the generator, and falling back to regroup. The host's setting counts.");
            Reinforcements = Config.Bind("Siege", "Reinforcements", true, "From the second wave, now and then more of them turn up once a wave's half down.");
            ShowCountdown = Config.Bind("HUD", "Wave countdown", true, "Show how long until the door blows and until the next wave. Off, you only see that one's coming.");
            KillCounter = Config.Bind("HUD", "Kill counter", true, "Show how many they've lost, and how many of those were yours.");
            BreachMarkers = Config.Bind("HUD", "Breach markers", true, "Mark on screen where they're getting in, for a few seconds: the place, and how far it is.");
            LeaveKey = Config.Bind("Siege", "Leave key", KeyCode.F10, "Leave right away after winning.");
            AllowKey = Config.Bind("Siege", "Allow key", KeyCode.F7, "In co-op, when another player asks to take your gear from the racks or a mannequin: yes.");
            DeclineKey = Config.Bind("Siege", "Decline key", KeyCode.F8, "In co-op, when another player asks to take your gear from the racks or a mannequin: no.");
            TriggerNow = Config.Bind("Testing", "Invade my hideout now", false, "Turn on at the main menu to get the invasion alert straight away.");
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
            SiegeSensors.Offer();
            SiegeShutters.Offer();
            new Harmony(Id).PatchAll(typeof(Plugin).Assembly);
            SiegeDoorUpgrades.Patch(new Harmony(Id + ".door"));
            Logger.LogInfo("Hideout Last Stand loaded.");
        }

        // Every plugin has loaded by now, so other mods' types can be found by name.
        private void Start() => SiegeCompat.ApplyEarly();

        private float nextSlow;

        private void Update()
        {
            MenuAlert.Update();
            SiegeBreach.Update();
            SiegeNoGo.Update();
            SiegeDoorUpgrades.Update();
            SiegeDefeatScreen.Update();
            // Neither needs to be the frame something changes: once a second does.
            if (Time.unscaledTime >= nextSlow)
            {
                nextSlow = Time.unscaledTime + 1f;
                SiegeGun.OfferAsDecor();
                SiegeMannequins.Remember();
                SiegeTextures.Tick();
            }
            if (SiegeState.Phase == SiegePhase.Won && Input.GetKeyDown(LeaveKey.Value)) SiegeExit.Leave(ExitStatus.Survived);
            // Endless: leave in a break, with what you've got.
            else if (SiegeState.Phase == SiegePhase.Intermission && SiegeLauncher.IsEndless && Input.GetKeyDown(LeaveKey.Value))
            {
                if (SiegeDirector.Instance != null) SiegeDirector.Instance.LeaveEndless();
                else SiegeExit.Leave(ExitStatus.Survived);
            }
            SiegeAsk.Update();
            SiegeAfterAction.Update();
            SiegeSmoke.Update();
            SiegeFlashes.Update();
            SiegeRebuild.Update();
            SiegeCctv.Update();
            SiegeCctvView.Update();
            SiegeShutters.Update();
            SiegePower.Update();
        }

        private void OnGUI()
        {
            MenuAlert.Draw();
            SiegeCctvView.Draw();
            SiegeHud.Draw();
            SiegeDefeatScreen.Draw();
        }
    }
}
