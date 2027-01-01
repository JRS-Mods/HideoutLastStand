using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.Bots;
using HarmonyLib;
using JsonType;

namespace HideoutSiege
{
    /// <summary>Takes you from the menu to the normal raid-start screen with the siege selected, so Fika hosting still works.</summary>
    internal static class SiegeLauncher
    {
        internal static bool IsSiege(string locationId) => locationId == SiegeIds.LocationId;

        internal static bool InSiege => Singleton<GameWorld>.Instantiated && IsSiege(Singleton<GameWorld>.Instance.LocationId);

        // True from the moment a siege raid is selected and loading, before a GameWorld exists.
        internal static bool Selected
        {
            get
            {
                var app = Singleton<ClientApplication<IEftSession>>.Instance as TarkovApplication;
                return app != null && IsSiege(app.CurrentRaidSettings?.LocationId);
            }
        }

        /// <summary>
        /// Whether the menu's raid screens are there to go to. Back from a raid (longer after a death) the menu is rebuilt for a
        /// while; going to the raid screen then finds it missing and leaves a menu with no buttons on it.
        /// </summary>
        internal static bool MenuReady
        {
            get
            {
                var screens = EFT.UI.Screens.EftScreenManager.Instance;
                if (screens == null || !screens.TryGetScreen(EFT.UI.Screens.EEftScreenType.MatchMakerAccept, out var accept) || accept == null) return false;
                // On the main menu or in the hideout: not on a results screen, nor with the menu still loading behind its spinner.
                return screens.CheckCurrentScreen(EFT.UI.Screens.EEftScreenType.MainMenu) || screens.CheckCurrentScreen(EFT.UI.Screens.EEftScreenType.Hideout);
            }
        }

        /// <summary>
        /// Walking about the hideout in first person: the game's on its walking screen then, not the hideout's, so the menu isn't
        /// "ready" and a launch from there wouldn't go. The alert says to go back to the overview (Esc), where it can be started.
        /// </summary>
        internal static bool HideoutWalking
        {
            get
            {
                var screens = EFT.UI.Screens.EftScreenManager.Instance;
                return screens != null && Interop.IsHideout(Singleton<GameWorld>.Instance) && screens.CheckCurrentScreen(EFT.UI.Screens.EEftScreenType.BattleUI);
            }
        }

        /// <summary>From walking about the hideout back to its overview, as Esc does (twice if you're at the shooting range).</summary>
        internal static void ToOverview()
        {
            try
            {
                var owner = UnityEngine.Object.FindObjectOfType<HideoutPlayerOwner>();
                for (int i = 0; i < 2 && owner != null && HideoutWalking; i++) owner.TranslateExitScreenInput(EFT.InputSystem.ECommand.Escape);
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("[siege] Couldn't go back to the hideout's overview: " + e.Message); }
        }

        /// <summary>The siege being started: "" for the invasion, "practice" or "endless" for one of your own.</summary>
        internal static string Mode = "";
        internal const string Practice = "practice", Endless = "endless", Shared = "shared";

        /// <summary>The mode of the siege you're in: the host's, as it says, or your own.</summary>
        internal static string CurrentMode => Net.IsClient ? SiegeState.Get("mode") : Mode;
        internal static bool IsPractice => CurrentMode == Practice;
        internal static bool IsEndless => CurrentMode == Endless;

        /// <summary>Whether the server lets players start this siege of their own (the invasion's always on).</summary>
        internal static bool OwnSiegeOn(string mode) => mode == Practice ? SiegeRules.Practice : mode != Endless || SiegeRules.Endless;

        /// <summary>Which hideout a practice or endless is of: "shared" for the shared hideout, "" for your own.</summary>
        internal static string Place = "";

        /// <summary>The siege you're in is of the shared hideout: its invasion, or a practice or endless of it.</summary>
        internal static bool InSharedHideout => CurrentMode == Shared || (Net.IsClient ? SiegeState.Get("place") : Place) == Shared;

        /// <summary>
        /// The other players' things on the shared hideout's racks and stands came into this siege: in its invasion, and a
        /// practice of it (which puts everything back). Not an endless of it: what's lost there is the one playing's own.
        /// </summary>
        internal static bool OthersKitIn => CurrentMode == Shared || (InSharedHideout && IsPractice);

        /// <param name="inShared">A practice or endless of the shared hideout rather than your own: gone into first if you're not in it.</param>
        internal static bool Launch(string mode = "", bool inShared = false)
        {
            if (!OwnSiegeOn(mode)) { Plugin.Log.LogWarning($"[siege] The server has {mode} sieges switched off."); return false; }
            inShared &= mode == Practice || mode == Endless;
            // Your own siege, or the invasion of your own hideout, from inside the shared hideout: your own's put back first.
            if (SharedHideout.In && mode != Shared && !inShared)
            {
                SharedHideout.LeaveThen(null, () => Launch(mode));
                return true;
            }
            // A practice or endless of the shared hideout from outside it: in first, then the siege.
            if (inShared && !SharedHideout.In)
            {
                SharedHideout.Press(null, () => { if (SharedHideout.In) Launch(mode, true); });
                return true;
            }
            var app = Singleton<ClientApplication<IEftSession>>.Instance as TarkovApplication;
            var menu = app?._menuOperation;
            if (menu == null) { Plugin.Log.LogWarning("Not at the main menu yet."); return false; }
            if (!MenuReady) { Plugin.Log.LogInfo($"The menu's still loading: the siege waits until it's ready (on {EFT.UI.Screens.EftScreenManager.Instance?.CurrentScreenController?.ScreenType.ToString() ?? "no screen"})."); return false; }

            var location = app.Session.LocationSettings.locations.Values.FirstOrDefault(l => IsSiege(l.Id));
            if (location == null) { Plugin.Log.LogError("The server has no siege location: is HideoutSiege.Server installed?"); return false; }

            var matchmaker = menu.Matchmaker;
            if (matchmaker == null) { Plugin.Log.LogWarning("The menu has no matchmaker yet."); return false; }
            // Every copy the raid screens might read: the application's, the menu's, and the matchmaker's own and offline ones.
            var copies = Copies(app.CurrentRaidSettings, menu._raidSettings, matchmaker._raidSettings, matchmaker._offlineRaidSettings);
            if (saved == null) saved = new Saved(copies);
            foreach (var copy in copies) Prepare(copy, location);
            // Before the hideout's read: a siege of your own doesn't use up the invasion's roll.
            Mode = mode ?? "";
            Place = inShared ? Shared : "";
            // In case a Fika headless hosts it: it needs to know what your hideout looks like.
            SiegeOwner.Tell();
            try
            {
                string said = SPTushonka.Common.Http.RequestHandler.PostJson(SiegeIds.RouteMode, Json.Write(new { Mode, InShared = inShared }));
                // The server's switched this practice or endless off since the menu last asked: its button goes.
                if (said != null && said.Contains("\"Off\""))
                {
                    Mode = "";
                    Place = "";
                    Restore();
                    if (mode == Practice) SiegeRules.Practice = false; else SiegeRules.Endless = false;
                    Plugin.Log.LogWarning($"[siege] The server refused the {mode}: it's switched off there.");
                    return false;
                }
                // The server doesn't have you in the shared hideout (it was restarted, or put you out): nothing to defend there.
                if ((mode == Shared || inShared) && said != null && said.Contains("Refused"))
                {
                    Mode = "";
                    Place = "";
                    Restore();
                    SharedHideout.NotInAnyMore();
                    return false;
                }
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("[siege] Couldn't tell the server which siege this is: " + e.Message); }
            matchmaker.ShowMatchmakerAcceptScreen();
            return true;
        }

        private static List<RaidSettings> Copies(params RaidSettings[] all)
        {
            var copies = new List<RaidSettings>();
            foreach (var s in all) if (s != null && !copies.Exists(c => Interop.Same(c, s))) copies.Add(s);
            return copies;
        }

        // A siege borrows the raid settings. Put them back afterwards so your next normal raid isn't affected.
        private sealed class Saved
        {
            private readonly List<(RaidSettings Settings, LocationSettings.Location Location, bool Bosses, ESideType Side)> was = new();

            internal Saved(List<RaidSettings> copies)
            {
                foreach (var s in copies) was.Add((s, s.SelectedLocation, s.WavesSettings.IsBosses, s.Side));
            }

            internal void Apply()
            {
                foreach (var (s, location, bosses, side) in was)
                {
                    s.SelectedLocation = location;
                    var waves = s.WavesSettings;
                    waves.IsBosses = bosses;
                    s.WavesSettings = waves;
                    s.Side = side;
                }
            }
        }

        private static Saved saved;

        internal static void Restore()
        {
            if (saved == null) return;
            saved.Apply();
            saved = null;
        }

        private static void Prepare(RaidSettings settings, LocationSettings.Location location)
        {
            settings.Side = ESideType.Pmc;
            settings.SelectedLocation = location;
            settings.SelectedDateTime = EDateTime.CURR;
            settings.RaidMode = ERaidMode.Local;
            settings.IsPveOffline = true;
            var waves = settings.WavesSettings;
            waves.IsBosses = false;
            waves.BotAmount = EBotAmount.AsOnline;
            settings.WavesSettings = waves;
            settings.BotSettings.BotAmount = EBotAmount.AsOnline;
        }
    }
}
