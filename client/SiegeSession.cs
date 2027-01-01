using System.Collections.Generic;
using System.Linq;
using EFT.InventoryLogic;
using System;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using HarmonyLib;
using System.Text.Json.Serialization;
using SPTushonka.Common.Http;
using UnityEngine;
using System.Reflection;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    /// <summary>Starts the siege's pieces when a siege raid begins, and clears them when it ends.</summary>
    internal sealed class GameStartPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(GameWorld), nameof(GameWorld.OnGameStarted));

        [PatchPostfix]
        private static void Postfix(GameWorld __instance)
        {
            if (!Interop.IsHideout(__instance)) SiegeRadio.RaidStarted(SiegeLauncher.IsSiege(__instance.LocationId));
            if (!SiegeLauncher.IsSiege(__instance.LocationId)) return;
            try
            {
                Plugin.Log.LogInfo("[siege] Raid started.");
                // Who killed you, for the log: a player's report of a teammate turning on them couldn't be told from it.
                var me = __instance.MainPlayer;
                if (me != null)
                    me.OnPlayerDead += (victim, killer, damage, part) =>
                    {
                        var by = killer as Player;
                        string who = by == null ? "nobody the game named" : by.IsAI
                            ? $"{by.Profile?.Nickname} ({by.Profile?.Info?.Settings?.Role}{(SiegeCompat.PitFollower(by) ? ", your PIT teammate" : "")}{(SiegeDirector.Instance != null && by.AIData?.BotOwner != null && SiegeDirector.Instance.IsAttacker(by.AIData.BotOwner) ? ", an attacker" : "")})"
                            : $"{by.Profile?.Nickname} (a player)";
                        Plugin.Log.LogInfo($"[siege] You were killed by {who}: {damage.DamageType}, {part}, from {(by != null ? Vector3.Distance(by.Position, victim.Position).ToString("F1") + " m" : "?")}.");
                    };
                SiegeBotCapPatch.Check();
                SiegeHud.Black = 1f;
                SiegeSounds.Hush(true);
                SiegeFov.RaidStarted();
                // How the siege plays, as the server has it: every game, as the host's director doesn't say it all.
                Plugin.Instance.StartCoroutine(SiegeRules.Ask());
                SiegeCharge.Load();
                SiegeDefences.Load();
                Plugin.Instance.StartCoroutine(StopWaitingInTheDark());
                SiegeCompat.Apply();
                // On another player's machine the walls wait until the host says which ones it has.
                if (Net.IsClient)
                {
                    SiegeMap.PrepareToWatch(HideoutCopy.HostLayout != null);
                    Plugin.Instance.StartCoroutine(SiegeCinematic.GetReadyWhenBuilt());
                }
                else
                {
                    // Normally in already, read on the loading screen; this is for when that didn't happen.
                    _ = HideoutCopy.InstallCustomization();
                    SiegeDirector.Begin();
                }
            }
            catch (Exception e) { Plugin.Log.LogError("[siege] " + e); }
        }

        // The screen stays dark until the cinematic starts, unless a host without this mod means it never will.
        private static System.Collections.IEnumerator StopWaitingInTheDark()
        {
            yield return new WaitForSeconds(30f);
            // Not where the siege is run from: placing the first wave can take longer than that, and the sound came back
            // before the camera. Its own end (or the raid's) brings the sound back.
            while (SiegeState.Phase == SiegePhase.None && SiegeDirector.Instance != null && SiegeLauncher.InSiege) yield return new WaitForSeconds(1f);
            if (SiegeState.Phase != SiegePhase.None) yield break;
            SiegeHud.Black = 0f;
            SiegeSounds.Hush(false);
        }
    }

    internal sealed class RackGearReportPatch : TargetedPatch
    {
        internal RackGearReportPatch(MethodBase target) : base(target) { }

        internal static IEnumerable<System.Reflection.MethodBase> Targets() => AccessTools.GetTypesFromAssembly(typeof(GameWorld).Assembly)
            .Where(t => !t.IsInterface && !t.IsAbstract && typeof(IEftSession).IsAssignableFrom(t))
            .Select(t => AccessTools.DeclaredMethod(t, "LocalRaidEnded"))
            .Where(m => m != null && m.GetMethodBody() != null).Cast<System.Reflection.MethodBase>();

        [PatchPrefix]
        private static void Prefix()
        {
            if (!SiegeLauncher.InSiege) return;
            SiegeGun.ReportUsed();
            SiegeBackend.ReportRackGear();
        }
    }

    /// <summary>
    /// Leaving before they've broken in isn't losing. The game counts Leave as a death (everything you have is gone, and the
    /// server took it as the hideout falling: your stash raided, a station wrecked, you hurt), and with your gear laid out on
    /// the racks you'd lose it without ever touching it. Before the front door first goes, Leave ends the raid as a way out
    /// instead: you keep what you have on you, what's on the racks goes back on them, your own gear lying about and what's in
    /// your stash box go to your stash, and nothing's taken. The invasion's still to come. After the breach it's as before.
    /// </summary>
    internal static class BackOutPatch
    {
        /// <summary>
        /// Put in by itself, not with the rest: it's on a generic class of the game's (and Fika's game), and if it couldn't go
        /// in, the others mustn't go without. Then leaving is losing, as it was.
        /// </summary>
        internal static void Apply()
        {
            int count = 0;
            foreach (var target in Targets())
            {
                try
                {
                    new BackOutPrefixPatch(target).Enable();
                    count++;
                }
                catch (Exception e) { Plugin.Log.LogWarning($"[siege] Couldn't watch {target.DeclaringType?.Name}.Stop for leaving before the breach: {e.Message}"); }
            }
            Plugin.Log.LogInfo(count > 0 ? $"[siege] Leaving before they break in is a way out ({count} games watched)."
                : "[siege] Couldn't watch the raid's end: leaving before they break in counts as losing, as it did.");
        }

        private static IEnumerable<System.Reflection.MethodBase> Targets()
        {
            var types = new List<Type> { typeof(BaseLocalGame<EftGamePlayerOwner>) };
            types.AddRange(AccessTools.GetTypesFromAssembly(typeof(GameWorld).Assembly).Where(t => !t.IsAbstract && typeof(BaseLocalGame<EftGamePlayerOwner>).IsAssignableFrom(t)));
            // Fika's co-op game is its own: patched too where it is (by name, as nothing else here needs Fika).
            var fika = AccessTools.TypeByName("Fika.Core.Main.GameMode.CoopGame") ?? AccessTools.TypeByName("Fika.Core.Coop.GameMode.CoopGame");
            if (fika != null) types.Add(fika);
            return types.Distinct()
                .Select(t => AccessTools.DeclaredMethod(t, "Stop", new[] { typeof(string), typeof(ExitStatus), typeof(string), typeof(float) }))
                .Where(m => m != null && m.GetMethodBody() != null).Cast<System.Reflection.MethodBase>().Distinct().ToList();
        }

        private sealed class BackOutPrefixPatch : TargetedPatch
        {
            internal BackOutPrefixPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static void Prefix(ref ExitStatus exitStatus, ref string exitName) => BackOutPatch.Prefix(ref exitStatus, ref exitName);
        }

        private static void Prefix(ref ExitStatus exitStatus, ref string exitName)
        {
            if (exitStatus != ExitStatus.Left || !SiegeLauncher.InSiege || !SiegeExit.BeforeTheBreach || SiegeOwner.OnHeadless) return;
            exitStatus = ExitStatus.Survived;
            exitName = Loc.T("exit.backedOut");
            if (SiegeExit.BackedOut) return;
            SiegeExit.BackedOut = true;
            Plugin.Log.LogInfo($"[siege] Left before they broke in ({SiegeState.Phase}): a way out, not a defeat. Your gear's kept and the invasion's still to come.");
        }
    }

    internal sealed class GameEndPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(GameWorld), nameof(GameWorld.Dispose));

        [PatchPrefix]
        private static void Prefix(GameWorld __instance)
        {
            MenuAlert.Refresh();
            SiegeRadio.RaidEnded();
            if (!SiegeLauncher.IsSiege(__instance.LocationId)) return;
            // The director first: stopped before anything it'd touch is cleared, so nothing of it runs after.
            SiegeDirector.End();
            SiegeCinematic.Active = false;
            SiegeFov.RaidEnded();
            BoarGuardsPatch.Reset();
            SiegeGun.ReportUsed();
            SiegeExit.Reset();
            HideoutCopy.HostLayout = null;
            SiegeOwner.Reset();
            SiegeState.Reset();
            SiegeHud.Black = SiegeHud.Static = 0f;
            SiegeHud.SecurityCam = false;
            SiegeBreach.Reset();
            SiegeEntries.Reset();
            SiegeNoGo.Reset();
            SiegeBodies.Reset();
            SiegeShotGuard.Reset();
            SiegeGear.Reset();
            SiegeDefences.Reset();
            SiegeSounds.Hush(false);
            SiegeSounds.Clear();
            SiegeLights.Clear();
            SiegeMap.Clear();
            SiegeLauncher.Restore();
            HideoutCopy.Release();
            MenuAlert.Refresh();
            // The server put everyone back in their own hideout when the siege was taken out of their profile.
            SharedHideout.AfterRaid();
        }
    }

    // Backing out of the raid screens to the main menu puts your raid settings back.
    internal sealed class BackToMenuPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(MainMenuShowOperation), nameof(MainMenuShowOperation.ScreenChangeHandler));

        [PatchPostfix]
        private static void Postfix(EFT.UI.Screens.EEftScreenType eftScreenType)
        {
            MenuAlert.Screen = eftScreenType;
            if (eftScreenType == EFT.UI.Screens.EEftScreenType.MainMenu) SiegeLauncher.Restore();
        }
    }

    internal static class SiegeExit
    {
        private static bool leaving;
        // Goes up each raid, so a check left waiting from the last one knows it's not its raid any more.
        private static int raid;

        // From the moment the game's told to end the raid: the controls are held from then on (see HoldCommandPatch).
        internal static bool Closing { get; private set; }

        /// <summary>Left before the front door first went (see BackOutPatch): nothing's lost, and the siege isn't over.</summary>
        internal static bool BackedOut { get; set; }

        /// <summary>They haven't broken in yet: the opening, or getting ready (an upgraded door that holds keeps it so).</summary>
        internal static bool BeforeTheBreach => SiegeState.Phase == SiegePhase.None || SiegeState.Phase == SiegePhase.Cinematic || SiegeState.Phase == SiegePhase.Prep;

        internal static void Reset()
        {
            leaving = Closing = BackedOut = false;
            raid++;
        }

        /// <summary>Which raid this is, counted: a wait begun in one knows when it's over.</summary>
        internal static int Raid => raid;

        // How long the game gets to take you out before it's taken to have got stuck partway.
        private const float StuckAfter = 40f;

        // Ends the raid. Fika won't let a host go before the people it's hosting, so the host waits for them to go first.
        internal static void Leave(ExitStatus status)
        {
            if (leaving) return;
            leaving = true;
            Plugin.Instance.StartCoroutine(LeaveWhenClear(status));
        }

        private static System.Collections.IEnumerator LeaveWhenClear(ExitStatus status)
        {
            // A Fika headless ends the raid itself once everyone's left, and has no player of its own to leave with.
            if (SiegeOwner.OnHeadless) { Plugin.Log.LogInfo($"[siege] The siege is over ({status}): the headless ends the raid once everyone's left."); yield break; }
            float giveUp = Time.time + 30f;
            while (Net.IsHost && Net.PeerCount > 0 && Time.time < giveUp) yield return new WaitForSeconds(.5f);
            if (Net.IsHost && Net.HadPeers) yield return new WaitForSeconds(5f);
            yield return PutThingsDown();
            int mine = raid;
            var world = Singleton<GameWorld>.Instance;
            string exitName = status == ExitStatus.Survived ? Loc.T("exit.defended") : null;
            var game = Singleton<AbstractGame>.Instance?.TryCast<BaseLocalGame<EftGamePlayerOwner>>();
            // Already on its way out: Fika's own extract key (F8 unless changed) ends the raid for someone it counts as dead
            // or downed, and with the leave key on the same key both went. Asking again tore at what Fika had begun
            // ("Could not find CoopHandler!").
            if (game != null && (game.Status == GameStatus.Stopping || game.Status == GameStatus.Stopped))
            {
                Plugin.Log.LogInfo($"[siege] The raid's already ending ({game.Status}): not asked again.");
                yield break;
            }
            try
            {
                if (game == null) { Plugin.Log.LogWarning("[siege] No game to leave."); yield break; }
                Plugin.Log.LogInfo($"[siege] Leaving the raid: {status}.");
                Closing = true;
                game.Stop(game.PlayerOwner.Player.ProfileId, status, exitName);
            }
            catch (Exception e) { Plugin.Log.LogError("[siege] Leaving failed: " + e); }

            // Leaving's a fade to black, then the game shutting things down. If that throws partway, it's left half gone:
            // marked as leaving, so it turns down being asked again, and nothing to finish it. Then it's finished from here.
            float until = Time.time + StuckAfter;
            while (Time.time < until)
            {
                if (raid != mine) yield break;
                yield return new WaitForSeconds(1f);
            }
            if (raid != mine || world == null || Singleton<GameWorld>.Instance != world || game == null || game.Status == GameStatus.Stopped) yield break;
            Plugin.Log.LogWarning($"[siege] Still in the raid {StuckAfter:0}s after leaving ({game.Status}): finishing it off.");
            try
            {
                var screens = EFT.UI.Screens.EftScreenManager.Instance;
                if (screens != null) screens.CloseAllScreensForced();
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Closing the screens: " + e.Message); }
            try
            {
                string profileId = game.PlayerOwner.Player.ProfileId;
                // It got as far as the fade: what's left is the end itself.
                if (game.Status == GameStatus.Stopping)
                    game.GameEnd(profileId, status, exitName, 0f).AsManaged().ContinueWith(t => Plugin.Log.LogError("[siege] Finishing the raid failed: " + t.Exception),
                        TaskContinuationOptions.OnlyOnFaulted);
                // It didn't get going at all: ask again.
                else game.Stop(profileId, status, exitName);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("[siege] Finishing the raid failed: " + e);
                // The way out by hand stays open, rather than leaving you there for good, and you've your controls back.
                leaving = Closing = false;
                SiegeState.Notify(Loc.T("notice.couldntLeave", Plugin.LeaveKey.Value), 15f);
            }
        }

        // Something held on the cursor in the inventory when the raid ends is what's left it stuck: the game tears the
        // inventory down mid-move. So it waits (a little) for you to let go, and then shuts the inventory first.
        private static System.Collections.IEnumerator PutThingsDown()
        {
            float until = Time.time + 5f;
            while (Time.time < until && Holding()) yield return null;
            if (Holding()) Plugin.Log.LogWarning("[siege] Leaving with something still held in the inventory.");
            var screens = EFT.UI.Screens.EftScreenManager.Instance;
            if (screens == null || !screens.CheckCurrentScreen(EFT.UI.Screens.EEftScreenType.Inventory)) yield break;
            try { screens.CloseAllScreensForced(); }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Closing the inventory: " + e.Message); }
            // A frame for it to go before the raid does.
            yield return null;
            yield return null;
        }

        private static bool Holding()
        {
            try
            {
                var ui = EFT.UI.ItemUiContext.Instance;
                return ui != null && ui._dragItemContext != null;
            }
            catch { return false; }
        }
    }

    public sealed class SiegeStatus
    {
        public bool Invaded;
        public long NextInvasion, Now;
        public int Wins, Losses, EndlessBest, NextSeed;
        // Shutters set (from the tablet) to come down if they come while you're out.
        public bool ShuttersDown;
        // Whether you've learned who leads the next attack, and the last sieges.
        public bool Known;
        public List<SiegeRecordShown> History = new List<SiegeRecordShown>();
        // A defeat the game hasn't shown yet: what they took.
        public SiegeDefeatShown Defeat;
        // The other hideout's next invasion: the shared one's (OtherShared) outside it, your own inside it. Null with no
        // shared hideout yet.
        public SiegeBrief Other;
        public bool OtherShared;
        // How the siege plays (the server's config.json).
        public SiegeRulesSaid Rules;
    }

    public sealed class SiegeBrief
    {
        public bool Invaded;
        public long NextInvasion;
    }

    public sealed class SiegeDefeatShown
    {
        public List<SiegeTakenItem> Taken = new List<SiegeTakenItem>();
        public List<SiegeWreckedPart> Wrecked = new List<SiegeWreckedPart>();
        public double Health, Energy, Hydration;
        public int Security, Medstation, Tier, MostTaken;
        // The server's set that losing takes nothing from the stash (StashSafe), or knocks nothing down a level (LevelsSafe).
        public bool StashSafe, LevelsSafe;
        // Empty for a lost siege; "declined" or "away" for a hideout nobody defended, and the share of its worth they took.
        public string Kind;
        public double Share;
        public bool Undefended => Kind == "declined" || Kind == "away";
        // How the siege went for you (the after-action report): a screen of its own after a win, added to a defeat's.
        public bool Report => Kind == "report";
        [JsonIgnore] public List<(string Caption, List<(string Label, string Value)> Rows)> Extra;
        public long When;

        // From before the server said: Security alone.
        public int Most => MostTaken > 0 ? MostTaken : Mathf.Max(1, 4 - Security);
    }

    public sealed class SiegeRecordShown
    {
        public long When;
        public string Result, Leader;
        public int Tier, Waves, Kills, Breaches;
        public List<string> Objectives = new List<string>();
    }

    public sealed class SiegeTakenItem
    {
        public string Name;
        public double Worth;
    }

    public sealed class SiegeWreckedPart
    {
        public string Name, Was, Now;
    }

    public sealed class SiegeResult
    {
        public bool Victory;
        public int Tier, Waves, Kills;
        // 0 Easy to 3 Hardcore: how much they take if they win.
        public int Difficulty = 1;
        public List<string> Objectives = new List<string>();
        public bool Theft;
        public string Leader;
        public int Breaches;
        public string Carrier;
    }

    /// <summary>The mod's conversation with its server half.</summary>
    internal static class SiegeBackend
    {
        /// <summary>What the game says of itself with each question: its language, so the server answers in it.</summary>
        internal static string Hello => Json.Write(new { Loc.Language });

        /// <summary>An invasion status, as the server sent it: with how the siege plays, which the game takes from it.</summary>
        internal static SiegeStatus ReadStatus(string json)
        {
            var status = string.IsNullOrEmpty(json) ? null : Json.Read<SiegeStatus>(json);
            if (status?.Rules != null) SiegeRules.Apply(status.Rules);
            return status;
        }

        internal static async Task<SiegeStatus> GetStatus()
        {
            try
            {
                string json = await Task.Run(() => RequestHandler.PostJson(SiegeIds.RouteState, SiegeBackend.Hello));
                return ReadStatus(json);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[siege] Couldn't reach the server half: " + e.Message);
                return null;
            }
        }

        internal static void Trigger() => Fire(SiegeIds.RouteTrigger, "{}");

        internal static void DefeatSeen() => Fire(SiegeIds.RouteDefeatSeen, "{}");

        internal static void Damage(List<SiegeDamagePart> broke) => Fire(SiegeIds.RouteDamage, Json.Write(new { Damage = broke }));

        internal static void Report(bool victory, int tier, int waves, int kills)
        {
            Fire(SiegeIds.RouteResult, Json.Write(new SiegeResult
            {
                Victory = victory, Tier = tier, Waves = waves, Kills = kills, Difficulty = (int)SiegeModes.Current,
                Objectives = SiegeState.Get("met").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).ToList(),
                Theft = SiegeState.Get("theft") == "1", Leader = SiegeState.Get("leader"),
                // The ways in they made (the front door, the gate, the walls), not every marker the HUD showed.
                Breaches = int.TryParse(SiegeState.Get("in"), out int b) ? b : 0,
                // How it went for the one with your stolen gun: "" never came, "alive", or "down" (see CheckCarrier).
                Carrier = SiegeState.Get("stolen"),
            }));
        }

        /// <summary>
        /// On the loading screen, before any bot is made: who the siege will send, by role and difficulty, so the server gives a
        /// stolen gun to one of them (the game's own spare bots are made in the same batch, and never come in). Said and
        /// waited for here: the bots are asked for straight after.
        /// </summary>
        internal static void ExpectAttackers(IEnumerable<CountTypeBotWave> waves)
        {
            try
            {
                var attackers = waves.Select(w => new { Role = w.Role.ToString(), Difficulty = w.Difficulty.ToString() }).Distinct().ToList();
                // And whether they're bringing gas this time (only then do they come with gas and masks), or smoke.
                RequestHandler.PostJson(SiegeIds.RouteStolenExpect, Json.Write(new { Attackers = attackers, Gas = SiegeGas.ThisSiege, Smoke = SiegeEvents.SmokeThisSiege }));
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't tell the server who's attacking (a stolen gun won't come back this time): " + e.Message); }
        }

        // Before the game's own end-of-raid message, so whatever it reloads after that is already right. Only the racks of
        // whoever's hideout it is came in; every player has a stash box.
        internal static void ReportRackGear()
        {
            var world = Comfort.Common.Singleton<GameWorld>.Instance;
            if (world == null || SiegeOwner.OnHeadless) return;
            // A practice is put back as it was on the server: nothing to say.
            if (SiegeLauncher.IsPractice) { Plugin.Log.LogInfo("[siege] A practice: nothing from the racks or stash box to keep."); return; }
            // Whose hideout it is: the host's, or on a Fika headless the player it's hosting for. Anyone else is helping.
            bool mine = SiegeOwner.IsMe;
            var untouched = new List<string>();
            // Loot put into something from your racks that's still lying about (a bag you filled and left): it's kept too.
            var added = new List<Item>();
            int lying = 0;
            if (mine)
                foreach (var loot in world.LootList.OfType<EFT.Interactive.LootItem>())
                    // Still the loot's, not moved on to someone (a mannequin's loadout is taken by moving it, not picking it up).
                    if (SiegeGear.IsRackGear(loot) && loot.Item != null && Interop.Same(loot.Item.Owner, loot.ItemOwner))
                    {
                        lying++;
                        foreach (var item in loot.Item.GetAllItems())
                        {
                            if (item.Id.ToString().StartsWith(SiegeIds.GearPrefix)) untouched.Add(item.Id);
                            else if (item.Parent?.Container?.ParentItem is Item holder && holder.Id.ToString().StartsWith(SiegeIds.GearPrefix)) added.Add(item);
                        }
                    }
            var deposited = new List<Item>();
            // The stash boxes are kept only if the hideout holds: overrun, the attackers have them. Said before it's
            // over (died and left early), the server waits for the result. Left before they broke in, nothing was at stake.
            bool backedOut = SiegeExit.BackedOut;
            bool held = SiegeState.Phase == SiegePhase.Won || backedOut;
            bool fell = !backedOut && (SiegeState.Phase == SiegePhase.Lost || (!held && !SiegeDirector.Defenders().Any()));
            if (!fell) SiegeStash.Split(mine, untouched, added, deposited);
            // Held out: your own things you left lying about (a bag you filled and dropped) are yours to keep too. So is what
            // you'd laid out and not picked up again, if you left before they broke in (anyone's, a friend helping too).
            var left = (mine && SiegeState.Phase == SiegePhase.Won) || backedOut ? SiegeGear.LeftLying(world.MainPlayer) : new List<Item>();
            if (!mine)
            {
                if (deposited.Count == 0 && left.Count == 0) return;
                Plugin.Log.LogInfo($"[siege] Telling the server what's in your stash box and what you left lying: {deposited.Count} and {left.Count} things to keep.");
            }
            else Plugin.Log.LogInfo($"[siege] Telling the server what's still on your racks: {lying} things ({untouched.Count} items, with what's in them); to keep, {added.Count} things you put in them, {deposited.Count} in your stash box and {left.Count} of your own left lying about.");
            try
            {
                var factory = Comfort.Common.Singleton<ItemFactory>.Instance;
                var body = new
                {
                    // Nothing at all from a friend helping: there's nothing of theirs on the racks to settle.
                    Untouched = mine ? untouched : null,
                    Pending = !held,
                    Deposited = deposited.Count > 0 ? factory.TreeToFlatItems(deposited.ToIl2CppList()).ToArray() : new JsonType.FlatItem[0],
                    Added = added.Count > 0 ? factory.TreeToFlatItems(added.ToIl2CppList()).ToArray() : new JsonType.FlatItem[0],
                    Left = left.Count > 0 ? factory.TreeToFlatItems(left.ToIl2CppList()).ToArray() : new JsonType.FlatItem[0],
                };
                RequestHandler.PostJson(SiegeIds.RouteGear, Json.Write(body));
            }
            catch (Exception e) { Plugin.Log.LogWarning($"[siege] Couldn't report your rack gear: {e.Message}"); }
        }

        private static void Fire(string route, string body)
        {
            Task.Run(() =>
            {
                try { RequestHandler.PostJson(route, body); }
                catch (Exception e) { Plugin.Log.LogWarning($"[siege] {route} failed: {e.Message}"); }
            });
        }
    }

    /// <summary>The "your hideout is being invaded" banner on the menus, and the countdown to the next invasion on the main menu.</summary>
    internal static class MenuAlert
    {
        private static SiegeStatus status;
        // Decline is pressed twice: the first asks if you're sure.
        private static float declineAsked = -10f;
        // When the next invasion's due here (realtimeSinceStartup), of the hideout the status is (own, or the shared one
        // inside it) and of the other; 0 if there isn't one coming (switched off, or it's being invaded now).
        private static float nextPoll, invasionAt, otherAt, shownAt = -1f;
        private static GUIStyle leftText, rightText, middleText;

        // The screen the menu last said it went to, and whether it's one of the raid-start (MatchMaker...) screens: worked out
        // as it changes, not by the name on every draw (several times a frame).
        private static EFT.UI.Screens.EEftScreenType screen;
        private static bool raidScreens;

        internal static EFT.UI.Screens.EEftScreenType Screen
        {
            get => screen;
            set
            {
                screen = value;
                raidScreens = value.ToString().StartsWith("MatchMaker", StringComparison.OrdinalIgnoreCase);
            }
        }

        internal static void Refresh()
        {
            nextPoll = 0f;
            shownAt = -1f;
        }

        private const float PollSeconds = 300f;

        internal static void Update()
        {
            // The siege's loading hushes the game: never left so at the menu, if that raid never got going.
            if (SiegeSounds.Hushed && !SiegeLauncher.InSiege && OnMainMenu) SiegeSounds.Hush(false);
            // A Fika headless sits at its menu all day with nobody to see the alert, so it never asks.
            if (Application.isBatchMode || Time.realtimeSinceStartup < nextPoll || !AtMenu()) return;
            // Not often: the server's said when the next one's due, and it's asked again the moment that comes (and after
            // every raid, and when "Invade my hideout now" is switched on).
            nextPoll = Time.realtimeSinceStartup + PollSeconds;
            Poll();
        }

        private static async void Poll()
        {
            status = await SiegeBackend.GetStatus();
            long now = status != null && status.Now > 0 ? status.Now : DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            // Counted against the server's clock, and checked again the moment either runs out.
            invasionAt = status == null || status.Invaded || status.NextInvasion <= 0 ? 0f : Time.realtimeSinceStartup + (status.NextInvasion - now);
            var other = status?.Other;
            otherAt = other == null || other.Invaded || other.NextInvasion <= 0 ? 0f : Time.realtimeSinceStartup + (other.NextInvasion - now);
            foreach (float at in new[] { invasionAt, otherAt })
                if (at > 0f) nextPoll = Mathf.Min(nextPoll, Mathf.Max(at + 1f, Time.realtimeSinceStartup + 3f));
        }

        // The main menu itself, as the game's screens have it now (back from a raid, the last screen change the menu told us
        // about can be one of the results screens).
        private static bool OnMainMenu
        {
            get
            {
                var screens = EFT.UI.Screens.EftScreenManager.Instance;
                return screens != null && screens.CheckCurrentScreen(EFT.UI.Screens.EEftScreenType.MainMenu);
            }
        }

        private static int askedOn = -1;
        private static bool atMenu;

        // Asked several times a frame by the drawing, so worked out once a frame.
        private static bool AtMenu()
        {
            if (askedOn == Time.frameCount) return atMenu;
            askedOn = Time.frameCount;
            atMenu = false;
            if (Singleton<GameWorld>.Instantiated && !Interop.IsHideout(Singleton<GameWorld>.Instance)) return false;
            var app = Singleton<ClientApplication<IEftSession>>.Instance as TarkovApplication;
            if (app?.Session?.Profile == null) return false;
            return atMenu = app._menuOperation != null;
        }

        internal static void Draw()
        {
            if (status == null || !AtMenu()) return;
            if (raidScreens) return;
            // The shared hideout's start is being chosen: nothing of ours under it to click by mistake.
            if (SharedStart.Open) return;
            SiegeUi.Prepare();
            if (leftText == null)
            {
                leftText = SiegeUi.Style(TextAnchor.MiddleLeft, true);
                rightText = SiegeUi.Style(TextAnchor.MiddleRight, true);
                middleText = SiegeUi.Style(TextAnchor.MiddleCenter, true);
            }
            float unit = UnityEngine.Screen.height / 1080f;
            // What they took has the screen to itself. Shown in the end-of-raid screens, unless those were skipped: then here.
            if (SiegeDefeatScreen.Showing) return;
            if (status.Defeat != null && !SiegeDefeatScreen.Handled(status.Defeat) && OnMainMenu && SiegeLauncher.MenuReady)
            {
                var shown = status;
                if (SiegeAfterAction.Pending != null) { status.Defeat.Extra = SiegeAfterAction.Pending.Extra; SiegeAfterAction.Pending = null; }
                SiegeDefeatScreen.Show(status.Defeat, () => shown.Defeat = null, null);
                return;
            }
            // How the siege went, if the end-of-raid screens were skipped.
            if (SiegeAfterAction.Pending != null && OnMainMenu && SiegeLauncher.MenuReady)
            {
                var report = SiegeAfterAction.Pending;
                SiegeAfterAction.Pending = null;
                SiegeDefeatScreen.Show(report, null, null);
                return;
            }
            // Not while the menu's still loading after a raid: Start the Defense then would leave it blank.
            if (SiegeThreatBoard.Open) { SiegeThreatBoard.Draw(status, unit); return; }
            // Walking about the hideout with it being invaded: what to press to defend it (the cursor's not free there).
            if (SiegeLauncher.HideoutWalking) { if (status.Invaded) DrawWalking(unit); }
            // The menu as it is now, not the last change of screen it told us about: starting the game, it shows the main
            // menu without telling anyone, and the countdown didn't appear until you'd been to another screen and back.
            else if (OnMainMenu && SiegeLauncher.MenuReady) DrawMenu(unit);
            GUI.color = Color.white;
        }

        // The top of the alert and the countdown: under the hideout screen's own ENTER there.
        private static float Top(float unit) => SharedHideout.HideoutPlayer != null ? 64f * unit : 40f * unit;

        private static Color Faded(Color c, float fade) => new Color(c.r, c.g, c.b, c.a * fade);

        // Dark see-through panels with a hairline edge, like the game's own menus.
        private static void Panel(Rect r, Color fill, Color edge, float unit)
        {
            SiegeUi.Fill(r, fill);
            float t = Mathf.Max(1f, Mathf.Round(unit));
            SiegeUi.Fill(new Rect(r.x, r.y, r.width, t), edge);
            SiegeUi.Fill(new Rect(r.x, r.yMax - t, r.width, t), edge);
            SiegeUi.Fill(new Rect(r.x, r.y, t, r.height), edge);
            SiegeUi.Fill(new Rect(r.xMax - t, r.y, t, r.height), edge);
        }

        // Walking about the hideout: the cursor's not free and the siege can't start from there. The alert, and what to press.
        private static void DrawWalking(float unit)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (shownAt < 0f) shownAt = Time.realtimeSinceStartup;
            float fade = Mathf.Clamp01((Time.realtimeSinceStartup - shownAt) / .3f);
            float screenWidth = UnityEngine.Screen.width;
            float w = Mathf.Min(790f * unit, screenWidth - 32f), h = 52f * unit;
            var box = new Rect((screenWidth - w) / 2f, Top(unit) - (1f - fade) * 8f * unit, w, h);
            bool shared = SharedHideout.In;
            Panel(box, new Color(.03f, .03f, .03f, .86f * fade), new Color(1f, 1f, 1f, .1f * fade), unit);
            SiegeUi.Fill(new Rect(box.x, box.y, 2f * unit, h), new Color(.75f, .17f, .11f, fade));
            float spot = 7f * unit, beat = .45f + .55f * Mathf.Abs(Mathf.Sin(Time.realtimeSinceStartup * 2.5f));
            SiegeUi.Fill(new Rect(box.x + 18f * unit, box.y + (h - spot) / 2f, spot, spot), new Color(.9f, .22f, .14f, beat * fade));
            string who = status.Known ? SiegeThreatBoard.Leader(status) : null;
            string title = shared ? (who != null ? Loc.T("shared.invadedBy", who) : Loc.T("shared.invaded")) : who != null ? Loc.T("menu.invadedBy", who) : Loc.T("menu.invaded");
            SiegeUi.Text(new Rect(box.x + 34f * unit, box.y, w * .55f, h), title, leftText, 18f * unit, Faded(SiegeUi.Ink, fade));
            SiegeUi.Text(new Rect(box.x, box.y, w - 16f * unit, h), Loc.T("menu.walking"), rightText, 13f * unit, Faded(SiegeUi.Dim, fade));
        }

        // Practice or endless pressed: its panel's open until START or CANCEL. Which hideout it's of (the shared one or your
        // own) starts as the one you're in; the list of the two is open or not.
        private static string picking;
        private static bool pickShared, pickList;
        private static GUIStyle wrapText;

        private static int pickDrawn;

        // The menu card gone (into the hideout, a raid, the board) and back: the panel's shut.
        private static void PickStillOpen()
        {
            if (picking != null && Time.frameCount - pickDrawn > 2) { picking = null; pickList = false; }
            pickDrawn = Time.frameCount;
        }

        private static void Pick(string mode, bool inShared)
        {
            if (picking == mode) { picking = null; return; }
            picking = mode;
            pickShared = inShared;
            pickList = false;
        }

        // The panel under the card: what this siege is, HIDEOUT with the one picked (a list of the two when pressed), a line
        // on what that means, and CANCEL and START. Returns the panel's foot, or the list's if it hangs below it.
        private static float DrawPick(float x, float y, float w, float unit, float fade, Vector2 mouse, bool repaint, bool inShared, string sharedNot)
        {
            if (sharedNot != null) pickShared = false;
            float pad = 10f * unit, gap = 6f * unit, hair = Mathf.Max(1f, Mathf.Round(unit)), radius = 6f * unit, titleH = 24f * unit, rowH = 30f * unit;
            bool practice = picking == SiegeLauncher.Practice;
            string why = Loc.T(practice ? "menu.practiceWhy" : "menu.endlessWhy");
            string note = pickShared ? Loc.T(practice ? "menu.pickSharedPractice" : "menu.pickSharedEndless") : Loc.T("menu.pickOwn");
            if (pickShared && !inShared) note += " " + Loc.T("menu.pickGoShared");
            else if (!pickShared && inShared) note += " " + Loc.T("menu.pickGoOwn");
            if (wrapText == null) { wrapText = SiegeUi.Style(TextAnchor.UpperLeft, false); wrapText.wordWrap = true; wrapText.clipping = TextClipping.Clip; }
            wrapText.fontSize = Mathf.Max(8, Mathf.RoundToInt(10.5f * unit));
            float textW = w - 2f * pad;
            float whyH = wrapText.CalcHeight(new GUIContent(why), textW), noteH = wrapText.CalcHeight(new GUIContent(note), textW);
            float ty = y + pad * .5f, ry = ty + titleH + whyH + gap, ny = ry + rowH + gap;
            var panel = new Rect(x, y, w, ny + noteH + pad - y);
            float labelW = 74f * unit;
            var start = new Rect(x + w - pad - 110f * unit, ry, 110f * unit, rowH);
            var cancel = new Rect(start.x - gap - 90f * unit, ry, 90f * unit, rowH);
            var drop = new Rect(x + pad + labelW, ry, cancel.x - gap - (x + pad + labelW), rowH);
            // As wide as from the box to the panel's edge: room for why the shared one can't be picked.
            var list = new Rect(drop.x, drop.yMax + 2f * unit, start.xMax - drop.x, 2f * rowH);
            Color Ink(float a = 1f) => Faded(SiegeUi.Ink, a * fade);
            Color Dim(float a = 1f) => Faded(SiegeUi.Dim, a * fade);
            Color red = new Color(.86f, .24f, .16f);
            float hs = Hover("pickStart", start.Contains(mouse)), hc = Hover("pickCancel", cancel.Contains(mouse)), hd = Hover("pickDrop", drop.Contains(mouse) || pickList);

            if (repaint)
            {
                SiegeUi.Round(new Rect(panel.x, panel.y + 2f * unit, panel.width, panel.height), new Color(0f, 0f, 0f, .35f * fade), radius);
                SiegeUi.Round(panel, new Color(.045f, .047f, .05f, .92f * fade), radius);
                SiegeUi.Round(panel, new Color(1f, 1f, 1f, .1f * fade), radius, hair);
                SiegeUi.Round(new Rect(x + pad, ty + (titleH - 7f * unit) / 2f, 7f * unit, 7f * unit), Faded(red, fade), 1.5f * unit);
                SiegeUi.Text(new Rect(x + pad + 14f * unit, ty, w * .6f, titleH), Loc.T(practice ? "menu.practice" : "hud.endless"), leftText, 11.5f * unit, Ink(.9f));
                SiegeUi.Text(new Rect(x + pad, ty + titleH, textW, whyH), why, wrapText, 10.5f * unit, Dim(.9f));
                SiegeUi.Text(new Rect(x + pad, ry, labelW, rowH), Loc.T("menu.pickHideout"), leftText, 10.5f * unit, Dim());
                // The one picked, in a box with a caret: pressed, the list of the two under it.
                SiegeUi.Round(drop, new Color(1f, 1f, 1f, (.05f + .07f * hd) * fade), 4f * unit);
                SiegeUi.Round(drop, new Color(1f, 1f, 1f, (.16f + .24f * hd) * fade), 4f * unit, hair);
                SiegeUi.Text(new Rect(drop.x + 10f * unit, drop.y, drop.width - 30f * unit, rowH), Loc.T(pickShared ? "menu.sharedLine" : "menu.ownLine"), leftText, 11.5f * unit, Ink());
                Caret(new Vector2(drop.xMax - 15f * unit, drop.center.y), unit, Ink(.8f), pickList);
                // CANCEL an outline that fills in; START solid red, brighter under the mouse.
                SiegeUi.Round(cancel, new Color(1f, 1f, 1f, (.05f + .1f * hc) * fade), 4f * unit);
                SiegeUi.Round(cancel, new Color(1f, 1f, 1f, (.18f + .3f * hc) * fade), 4f * unit, hair);
                SiegeUi.Text(cancel, Loc.T("menu.pickCancel"), middleText, 11f * unit, hc > .5f ? Ink() : Dim());
                SiegeUi.Round(start, Color.Lerp(new Color(.55f, .13f, .09f, .95f * fade), new Color(.75f, .2f, .13f, fade), hs), 4f * unit);
                SiegeUi.Round(start, new Color(1f, .55f, .45f, (.25f + .35f * hs) * fade), 4f * unit, hair);
                SiegeUi.Text(start, Loc.T("menu.pickStart"), middleText, 12f * unit, Ink());
                SiegeUi.Text(new Rect(x + pad, ny, textW, noteH), note, wrapText, 10.5f * unit, Dim(.85f));
            }
            SiegeUiShield.Cover("pick", panel);
            // The list first: it's over whatever's under it. Its buttons are always there (nowhere, while it's shut), so the
            // ones after keep their place in the GUI's count: a list shut between a press and its release lost START's click.
            bool listOpen = pickList;
            if (listOpen)
            {
                SiegeUiShield.Cover("pickList", list);
                // A press anywhere else just closes it.
                if (Event.current.type == EventType.MouseDown && !list.Contains(mouse) && !drop.Contains(mouse)) pickList = false;
            }
            for (int i = 0; i < 2; i++)
            {
                bool shared = i == 1, can = listOpen && (!shared || sharedNot == null);
                var row = can ? new Rect(list.x, list.y + i * rowH, list.width, rowH) : new Rect(-10f, -10f, 0f, 0f);
                if (GUI.Button(row, GUIContent.none, GUIStyle.none) && can) { pickShared = shared; pickList = false; }
            }
            if (GUI.Button(drop, GUIContent.none, GUIStyle.none)) pickList = !pickList;
            else if (GUI.Button(cancel, GUIContent.none, GUIStyle.none)) { picking = null; pickList = false; }
            else if (GUI.Button(start, GUIContent.none, GUIStyle.none))
            {
                string mode = picking;
                bool shared = pickShared && sharedNot == null;
                picking = null;
                pickList = false;
                Plugin.Log.LogInfo($"[siege] {mode} picked, of {(shared ? "the shared hideout" : "your own hideout")}.");
                SiegeLauncher.Launch(mode, shared);
            }
            if (!pickList || !repaint) return panel.yMax;
            // Drawn last, over the panel's foot and whatever's below it.
            SiegeUi.Round(new Rect(list.x, list.y + 2f * unit, list.width, list.height), new Color(0f, 0f, 0f, .4f * fade), 4f * unit);
            SiegeUi.Round(list, new Color(.06f, .062f, .066f, .97f * fade), 4f * unit);
            SiegeUi.Round(list, new Color(1f, 1f, 1f, .16f * fade), 4f * unit, hair);
            for (int i = 0; i < 2; i++)
            {
                bool shared = i == 1, can = !shared || sharedNot == null;
                var row = new Rect(list.x, list.y + i * rowH, list.width, rowH);
                float ho = Hover("pickOption" + i, can && row.Contains(mouse));
                if (ho > 0f) SiegeUi.Round(new Rect(row.x + hair, row.y + hair, row.width - 2f * hair, row.height - 2f * hair), new Color(1f, 1f, 1f, .08f * ho * fade), 3f * unit);
                if (shared == pickShared) SiegeUi.Round(new Rect(row.x + 4f * unit, row.y + 8f * unit, 3f * unit, rowH - 16f * unit), Faded(red, fade), 1.5f * unit);
                SiegeUi.Text(new Rect(row.x + 12f * unit, row.y, row.width - 20f * unit, rowH), Loc.T(shared ? "menu.sharedLine" : "menu.ownLine"), leftText, 11.5f * unit, can ? Ink() : Dim(.5f));
                if (!can) SiegeUi.Text(new Rect(row.x, row.y, row.width - 10f * unit, rowH), sharedNot, rightText, 9.5f * unit, Dim(.6f));
            }
            return Mathf.Max(panel.yMax, list.yMax);
        }

        // A small triangle, down (or up, with the list open), out of stacked strips.
        private static void Caret(Vector2 at, float unit, Color colour, bool up)
        {
            float step = Mathf.Max(1f, Mathf.Round(1.5f * unit));
            for (int i = 0; i < 4; i++)
            {
                float width = (8f - i * 2f) * unit;
                float row = up ? at.y + (1.5f - i) * step : at.y + (i - 1.5f) * step;
                SiegeUi.Fill(new Rect(at.x - width / 2f, row - step / 2f, width, step), colour);
            }
        }

        // One hideout's line on the menu: its next invasion, or that it's being invaded now.
        private struct Line
        {
            public bool Shared, Invaded;
            public float At;
            public string Leader;
        }

        // How long the mouse has been over each of the menu's buttons, eased, for their hover glow.
        private static readonly Dictionary<string, float> hovered = new Dictionary<string, float>();
        private static float menuShownAt = -1f;

        private static float Hover(string key, bool over)
        {
            hovered.TryGetValue(key, out float h);
            h = Mathf.MoveTowards(h, over ? 1f : 0f, Time.unscaledDeltaTime * 8f);
            hovered[key] = h;
            return h;
        }

        // At the top of the main menu, one card: its title and your record, a row for each hideout (the shared one, if there is
        // one, and your own) with the time to its next invasion, or, being invaded, DEFEND (and DECLINE, for your own): either
        // started from here, without going into it first. Along its foot your own sieges, whenever you like (practice, endless),
        // and the threat board.
        private static void DrawMenu(float unit)
        {
            // Never smaller than this: at a low resolution (832 x 624, say) its writing was too small to read.
            unit = Mathf.Max(unit, Mathf.Min(.8f, UnityEngine.Screen.width / 700f));
            PickStillOpen();
            var lines = new List<Line>();
            bool inShared = SharedHideout.In;
            var here = new Line { Shared = inShared, Invaded = status.Invaded, At = invasionAt, Leader = status.Known ? SiegeThreatBoard.Leader(status) : null };
            var other = status.Other == null ? (Line?)null : new Line { Shared = status.OtherShared, Invaded = status.Other.Invaded, At = otherAt };
            // The shared hideout's only where it can be gone into.
            if (other.HasValue && other.Value.Shared && !SharedHideout.Offered) other = null;
            // The shared hideout's first, then your own.
            lines.Add(here);
            if (other.HasValue) lines.Insert(other.Value.Shared ? 0 : 1, other.Value);

            bool away = SiegeCompat.AwayFromHideout;
            bool sure = Time.realtimeSinceStartup - declineAsked < 4f;
            float now = Time.realtimeSinceStartup;
            if (menuShownAt < 0f || now - menuShownAt > 3600f) menuShownAt = now;
            // In from above as the menu shows, over a quarter of a second.
            float fade = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((now - menuShownAt) / .25f));
            float w = Mathf.Min(520f * unit, UnityEngine.Screen.width - 32f), pad = 10f * unit, head = 28f * unit, rowH = 50f * unit, foot = 32f * unit, gap = 6f * unit;
            float cardH = head + lines.Count * rowH + (away ? 0f : foot + pad) + pad * .5f;
            float x = (UnityEngine.Screen.width - w) / 2f, y = Top(unit) - (1f - fade) * 10f * unit;
            var card = new Rect(x, y, w, cardH);
            Vector2 mouse = Event.current.mousePosition;
            bool repaint = Event.current.type == EventType.Repaint;
            string hint = null;
            float pulse = .5f + .5f * Mathf.Sin(now * 3f);
            float radius = 6f * unit, hair = Mathf.Max(1f, Mathf.Round(unit));
            Color Ink(float a = 1f) => Faded(SiegeUi.Ink, a * fade);
            Color Dim(float a = 1f) => Faded(SiegeUi.Dim, a * fade);
            Color red = new Color(.86f, .24f, .16f), amber = new Color(.93f, .62f, .24f);

            if (repaint)
            {
                // The card: dark glass, a hairline edge, a faint lighter band under the title.
                SiegeUi.Round(new Rect(card.x, card.y + 2f * unit, card.width, card.height), new Color(0f, 0f, 0f, .35f * fade), radius);
                SiegeUi.Round(card, new Color(.045f, .047f, .05f, .9f * fade), radius);
                SiegeUi.Round(new Rect(card.x, card.y, card.width, head), new Color(1f, 1f, 1f, .035f * fade), radius);
                SiegeUi.Round(card, new Color(1f, 1f, 1f, .1f * fade), radius, hair);
                // Its title, and your record.
                SiegeUi.Round(new Rect(x + pad, y + (head - 7f * unit) / 2f, 7f * unit, 7f * unit), Faded(red, fade), 1.5f * unit);
                SiegeUi.Text(new Rect(x + pad + 14f * unit, y, w * .6f, head), Loc.T("menu.title"), leftText, 11.5f * unit, Ink(.9f));
                if (status.Wins + status.Losses > 0)
                    SiegeUi.Text(new Rect(x, y, w - pad, head), Loc.T("menu.record", status.Wins, status.Losses), rightText, 10.5f * unit, Dim(.9f));
                SiegeUi.Fill(new Rect(x + hair, y + head - hair, w - 2f * hair, hair), new Color(1f, 1f, 1f, .07f * fade));
            }

            float ry = y + head;
            for (int index = 0; index < lines.Count; index++)
            {
                var line = lines[index];
                var row = new Rect(x, ry, w, rowH);
                ry += rowH;
                string key = line.Shared ? "shared" : "own";
                // Its buttons, from the right: DECLINE (your own, from outside the shared hideout: inside it, declining
                // would be the shared one's), then DEFEND.
                bool canDecline = line.Invaded && !line.Shared && !inShared;
                float bh = 30f * unit, by = row.y + (rowH - bh) / 2f;
                var decline = canDecline ? new Rect(row.xMax - pad - 92f * unit, by, 92f * unit, bh) : new Rect(row.xMax - pad, by, 0f, bh);
                var defend = line.Invaded ? new Rect(decline.x - (canDecline ? gap : 0f) - 116f * unit, by, 116f * unit, bh) : new Rect(decline.x, by, 0f, 0f);
                bool overDefend = line.Invaded && defend.Contains(mouse), overDecline = canDecline && decline.Contains(mouse);
                float hd = Hover(key + "defend", overDefend), hx = Hover(key + "decline", overDecline);
                float left = line.At > 0f ? line.At - now : 0f;
                bool soon = !line.Invaded && line.At > 0f && left <= 300f;
                if (repaint)
                {
                    if (index > 0) SiegeUi.Fill(new Rect(x + pad, row.y, w - 2f * pad, hair), new Color(1f, 1f, 1f, .06f * fade));
                    // Being invaded: a red glow from the left that breathes; otherwise only the accent bar.
                    if (line.Invaded) SiegeUi.Glow(new Rect(row.x + hair, row.y + hair, w * .55f, rowH - 2f * hair), new Color(red.r, red.g, red.b, (.12f + .08f * pulse) * fade));
                    Color accent = line.Invaded ? Faded(red, (.75f + .25f * pulse) * fade) : soon ? Faded(amber, fade) : new Color(1f, 1f, 1f, .18f * fade);
                    SiegeUi.Round(new Rect(row.x + pad, row.y + 11f * unit, 3f * unit, rowH - 22f * unit), accent, 1.5f * unit);
                    float tx = row.x + pad + 13f * unit;
                    SiegeUi.Text(new Rect(tx, row.y + 7f * unit, w * .5f, 20f * unit), Loc.T(line.Shared ? "menu.sharedLine" : "menu.ownLine"), leftText, 13f * unit, Ink());
                    string under = line.Invaded ? (line.Leader != null ? Loc.T("menu.invadedLineBy", line.Leader) : Loc.T("menu.invadedLine"))
                        : line.At > 0f ? Loc.T("menu.nextIn") : Loc.T("menu.noInvasion");
                    SiegeUi.Text(new Rect(tx, row.y + 25f * unit, (line.Invaded ? defend.x : row.xMax) - tx - gap, 18f * unit), under, leftText, 10.5f * unit,
                        line.Invaded ? Faded(new Color(1f, .5f, .4f), fade) : Dim(.85f));
                    if (line.Invaded)
                    {
                        // DEFEND: solid red, brighter under the mouse; DECLINE: an outline that fills in.
                        bool off = away && !line.Shared;
                        Color fill = off ? new Color(.18f, .18f, .18f, .9f * fade) : Color.Lerp(new Color(.55f, .13f, .09f, .95f * fade), new Color(.75f, .2f, .13f, fade), hd);
                        SiegeUi.Round(defend, fill, 4f * unit);
                        SiegeUi.Round(defend, new Color(1f, .55f, .45f, (.25f + .35f * hd) * fade), 4f * unit, hair);
                        SiegeUi.Text(defend, off ? Loc.T("menu.away") : Loc.T("menu.defend"), middleText, 12f * unit, off ? Dim() : Ink());
                        if (canDecline)
                        {
                            float on = Mathf.Max(hx, sure ? 1f : 0f);
                            SiegeUi.Round(decline, new Color(1f, 1f, 1f, .06f + .1f * on) * new Color(1f, 1f, 1f, fade), 4f * unit);
                            SiegeUi.Round(decline, new Color(1f, 1f, 1f, (.18f + .3f * on) * fade), 4f * unit, hair);
                            SiegeUi.Text(decline, SiegeDecline.Busy ? "..." : sure ? Loc.T("menu.declineSure") : Loc.T("menu.decline"), middleText, 11f * unit, on > .5f ? Ink() : Dim());
                        }
                    }
                    else
                    {
                        // The countdown, large; and under the last hour a bar filling up to it (amber, red in the last five minutes).
                        string clock = line.At > 0f ? SiegeUi.Clock(left) : "--:--";
                        Color tint = soon ? Faded(Color.Lerp(amber, red, pulse * .6f), fade) : line.At > 0f ? Ink() : Dim(.6f);
                        SiegeUi.Text(new Rect(row.x, row.y + 4f * unit, w - pad - 4f * unit, rowH - 14f * unit), clock, rightText, 22f * unit, tint);
                        if (line.At > 0f && left < 3600f)
                        {
                            var track = new Rect(row.xMax - pad - 120f * unit, row.yMax - 11f * unit, 116f * unit, 2f * unit);
                            SiegeUi.Round(track, new Color(1f, 1f, 1f, .08f * fade), unit);
                            float full = Mathf.Clamp01(1f - left / 3600f);
                            SiegeUi.Round(new Rect(track.x + track.width * (1f - full), track.y, track.width * full, track.height), soon ? Faded(red, fade) : Faded(amber, .8f * fade), unit);
                        }
                    }
                }
                if (overDecline || (canDecline && sure)) hint = Loc.T("menu.declineWhy");
                else if (overDefend && away && !line.Shared) hint = Loc.T("menu.awayWhy");
                SiegeUiShield.Cover(line.Shared ? "sharedLine" : "ownLine", row);
                if (!line.Invaded || SiegeDecline.Busy) continue;
                if (canDecline && GUI.Button(decline, GUIContent.none, GUIStyle.none))
                {
                    if (!sure) declineAsked = Time.realtimeSinceStartup;
                    else
                    {
                        declineAsked = -10f;
                        SiegeDecline.Start(() => { if (status != null) status.Invaded = false; Refresh(); });
                    }
                }
                if (GUI.Button(defend, GUIContent.none, GUIStyle.none))
                {
                    if (!line.Shared) { if (!away) SiegeLauncher.Launch(""); }
                    // The shared hideout's from outside it: in first (as its own button does), then the defence.
                    else if (inShared) SiegeLauncher.Launch(SiegeLauncher.Shared);
                    else SharedHideout.Press(null, () => SiegeLauncher.Launch(SiegeLauncher.Shared));
                }
            }

            // Your own sieges and the board: practice, endless (your best), the threat board.
            if (!away)
            {
                if (repaint) SiegeUi.Fill(new Rect(x + hair, ry, w - 2f * hair, hair), new Color(1f, 1f, 1f, .07f * fade));
                // Practice and endless only if the server has them on: the cards there are share the row. One the server's
                // just switched off has its panel shut. The hidden ones' buttons are still made (nowhere), so the ones after
                // keep their place in the GUI's count.
                bool canPractice = SiegeRules.Practice, canEndless = SiegeRules.Endless;
                if ((picking == SiegeLauncher.Practice && !canPractice) || (picking == SiegeLauncher.Endless && !canEndless)) { picking = null; pickList = false; }
                int cards = 1 + (canPractice ? 1 : 0) + (canEndless ? 1 : 0);
                float fy = ry + pad * .75f, each = (w - 2f * pad - (cards - 1) * gap) / cards, ownH = foot - 4f * unit, cx = x + pad;
                Rect Card(bool on)
                {
                    if (!on) return new Rect(-10f, -10f, 0f, 0f);
                    var r = new Rect(cx, fy, each, ownH);
                    cx += each + gap;
                    return r;
                }
                var practice = Card(canPractice);
                var endless = Card(canEndless);
                var board = Card(true);
                string best = status.EndlessBest > 0 ? Loc.T("menu.endlessBest", status.EndlessBest) : Loc.T("hud.endless");
                // The board's of the hideout the status is: your own outside the shared hideout.
                string intel = !inShared && status.Known ? SiegeThreatBoard.Leader(status) : null;
                foreach (var (rect, text, id) in new[] { (practice, Loc.T("menu.practice"), "practice"), (endless, best, "endless"), (board, intel != null ? Loc.T("menu.boardWho", intel) : Loc.T("board.title"), "board") })
                {
                    if (rect.width <= 0f) continue;
                    // The one whose hideout's being picked stays lit.
                    float h = Hover(id, rect.Contains(mouse) || picking == id);
                    if (!repaint) continue;
                    SiegeUi.Round(rect, new Color(1f, 1f, 1f, (.035f + .09f * h) * fade), 4f * unit);
                    SiegeUi.Round(rect, new Color(1f, 1f, 1f, (.12f + .28f * h) * fade), 4f * unit, hair);
                    SiegeUi.Text(rect, text, middleText, 10.5f * unit, Color.Lerp(Dim(), Ink(), h));
                }
                if (picking != null) { }
                else if (practice.Contains(mouse)) hint = Loc.T("menu.practiceWhy");
                else if (endless.Contains(mouse)) hint = Loc.T("menu.endlessWhy");
                SiegeUiShield.Cover("practice", practice);
                SiegeUiShield.Cover("endless", endless);
                SiegeUiShield.Cover("board", board);
                // Practice and endless: which hideout first (your own, or the shared one), in a panel under the card, then START.
                // Asked again as it opens: polled every few minutes, it showed the last siege only after a trip into the shared
                // hideout and back (a player's report).
                if (GUI.Button(board, GUIContent.none, GUIStyle.none)) { SiegeThreatBoard.Open = true; picking = null; nextPoll = 0f; }
                else if (GUI.Button(practice, GUIContent.none, GUIStyle.none) && canPractice) Pick(SiegeLauncher.Practice, inShared);
                else if (GUI.Button(endless, GUIContent.none, GUIStyle.none) && canEndless) Pick(SiegeLauncher.Endless, inShared);
            }
            else picking = null;
            SiegeUiShield.Cover("card", card);
            float below = card.yMax + 6f * unit;
            if (picking != null)
            {
                // The shared hideout's there to pick if you're in it, or it's on the menu (it's been started, and the button's on).
                bool sharedThere = inShared || (other.HasValue && other.Value.Shared);
                string sharedNot = sharedThere ? null : SharedHideout.Offered ? Loc.T("menu.pickNoShared") : Loc.T("menu.pickOff");
                below = DrawPick(x, below, w, unit, fade, mouse, repaint, inShared, sharedNot) + 6f * unit;
            }
            if (hint != null && repaint)
            {
                // The hint in a pill under the card.
                var size = new Vector2(Mathf.Min(w, 14f * unit + hint.Length * 6.2f * unit), 22f * unit);
                var pill = new Rect((UnityEngine.Screen.width - size.x) / 2f, below, size.x, size.y);
                SiegeUi.Round(pill, new Color(.045f, .047f, .05f, .88f * fade), 11f * unit);
                SiegeUi.Text(pill, hint, middleText, 10.5f * unit, Dim());
            }
        }
    }
}
