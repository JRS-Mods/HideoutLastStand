using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using HarmonyLib;
using UnityEngine;
using System.Reflection;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    /// <summary>
    /// How the siege went for you, kept as it goes and shown when it's over, held or lost: waves, kills (yours, the team's
    /// and the mounted gun's), shots fired, damage taken, how often they got in and what they blew up. Each player keeps
    /// their own. After a defeat it's added to Hideout Overrun; after a win it's a screen of its own.
    /// </summary>
    internal static class SiegeAfterAction
    {
        private static Player watching;
        private static float startedAt;
        internal static int Shots;
        private static float damage;
        private static int breaches, waves, totalWaves, kills, mine, turret, defencesLost, doorsBlown;
        private static SiegePhase ended;
        private static string mode = "";

        /// <summary>A finished siege's report, waiting to be shown.</summary>
        internal static SiegeDefeatShown Pending;
        // The last one, kept for the tablet's report page.
        internal static SiegeDefeatShown Last;

        internal static bool Watching(Player player) => player != null && player == watching;

        // The siege's GameWorld once its report's made: it stays the GameWorld about (through the end-of-raid screens, the
        // menu and the hideout) until another raid loads, so it's never taken for a new siege.
        private static GameWorld finishedWorld;

        internal static void Update()
        {
            var world = Singleton<GameWorld>.Instance;
            // Over once the game's stopping the raid. Going by the GameWorld alone, it never was: that stays the siege's until
            // the next raid, so the report was only made as the next siege began, which cleared it.
            var game = Singleton<AbstractGame>.Instance;
            bool stopped = game == null || game.Status == GameStatus.Stopping || game.Status == GameStatus.Stopped;
            bool inSiege = SiegeLauncher.InSiege && world?.MainPlayer != null && !stopped && !Interop.Same(world, finishedWorld);
            if (inSiege && watching == null)
            {
                watching = world.MainPlayer;
                startedAt = Time.time;
                Shots = breaches = waves = totalWaves = kills = mine = turret = defencesLost = doorsBlown = 0;
                damage = 0f;
                ended = SiegePhase.None;
                Pending = null;
                watching.OnDamageReceived += Hurt;
                Plugin.Log.LogInfo("[siege] After-action: following this siege for its report.");
                return;
            }
            if (watching != null && inSiege)
            {
                // As it stands, for when it's over. The ways in they've made, as the host counts them (not every marker shown).
                int.TryParse(SiegeState.Get("in"), out breaches);
                if (SiegeState.Wave > 0) waves = SiegeState.Wave;
                totalWaves = SiegeState.TotalWaves;
                kills = SiegeState.Kills;
                mine = SiegeTally.Mine();
                SiegeTally.ByPlayer().TryGetValue(SiegeTally.Turret, out turret);
                int.TryParse(SiegeState.Get("defencesLost"), out defencesLost);
                int.TryParse(SiegeState.Get("doorsBlown"), out doorsBlown);
                if (SiegeState.Phase == SiegePhase.Won || SiegeState.Phase == SiegePhase.Lost) ended = SiegeState.Phase;
                mode = SiegeLauncher.CurrentMode;
                return;
            }
            if (watching != null && !inSiege) { finishedWorld = world; Finish(); }
        }

        private static void Hurt(float amount, EBodyPart part, EDamageType type, float absorbed, EFT.Ballistics.MaterialType special) => damage += amount;

        private static void Finish()
        {
            try { watching.OnDamageReceived -= Hurt; } catch (Exception) { }
            bool dead = watching.HealthController != null && !watching.HealthController.IsAlive;
            watching = null;
            float minutes = (Time.time - startedAt) / 60f;
            // Left before they broke in: nothing happened to report (it said "Overrun" for a practice left in its countdown).
            if (SiegeExit.BackedOut)
            {
                Pending = null;
                Plugin.Log.LogInfo("[siege] After-action: left before they broke in, nothing to report.");
                return;
            }
            bool held = ended == SiegePhase.Won;
            // Endless is held as far as the last wave cleared.
            int cleared = mode == SiegeLauncher.Endless ? Mathf.Max(0, held ? waves - 1 : waves - 1) : held ? waves : Mathf.Max(0, waves - 1);
            string result = mode == SiegeLauncher.Practice ? (held ? Loc.T("report.heldPractice") : Loc.T("report.overrunPractice"))
                : mode == SiegeLauncher.Endless ? (dead ? Loc.T("report.wentDown") : Loc.T("report.leftStanding"))
                : held ? Loc.T("result.held") : dead ? Loc.T("result.lost") : Loc.T("report.left");
            Plugin.Log.LogInfo($"[siege] After-action report ready: {result}, {cleared} of {totalWaves} waves, {kills} killed ({mine} by you, {turret} by the sentries).");
            Last = Pending = new SiegeDefeatShown
            {
                Kind = "report",
                When = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                Extra = new List<(string, List<(string, string)>)>
                {
                    (Loc.T("report.siege"), new List<(string, string)>
                    {
                        (Loc.T("report.howItWent"), result),
                        (Loc.T("report.wavesHeld"), totalWaves > 0 ? Loc.T("report.of", cleared, totalWaves) : $"{cleared}"),
                        (Loc.T("report.howLong"), SiegeUi.Clock(minutes * 60f)),
                    }),
                    (Loc.T("report.combat"), new List<(string, string)>
                    {
                        (Loc.T("report.killed"), $"{kills}"),
                        (Loc.T("report.byYou"), $"{mine}"),
                        (Loc.T("report.byGun"), $"{turret}"),
                        (Loc.T("report.shots"), $"{Shots}"),
                        (Loc.T("report.damage"), $"{Mathf.RoundToInt(damage)}"),
                    }),
                    (Loc.T("defeat.defences"), new List<(string, string)>
                    {
                        (Loc.T("report.timesIn"), $"{breaches}"),
                        (Loc.T("report.doors"), $"{doorsBlown}"),
                        (Loc.T("report.defencesLost"), $"{defencesLost}"),
                        (Loc.T("defeat.taken"), held || mode != "" ? Loc.T("defeat.nothing") : Loc.T("report.seeOverrun")),
                    }),
                },
            };
            Plugin.Log.LogInfo($"[siege] After-action: {result}, {cleared} waves, {kills} killed ({mine} yours, {turret} the gun's), {Shots} shots, {damage:F0} damage taken, {breaches} times in.");
        }
    }

    // Every shot the player fires in the siege.
    internal sealed class CountShotsPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.InitiateShot));

        [PatchPostfix]
        private static void Postfix(Player.FirearmController __instance)
        {
            if (SiegeAfterAction.Watching(__instance._player)) SiegeAfterAction.Shots++;
        }
    }
}
