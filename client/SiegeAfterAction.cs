using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using HarmonyLib;
using UnityEngine;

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
        private static string lastBreach = "";
        internal static int Shots;
        private static float damage;
        private static int breaches, waves, totalWaves, kills, mine, turret, defencesLost, doorsBlown;
        private static SiegePhase ended;
        private static string mode = "";

        /// <summary>A finished siege's report, waiting to be shown.</summary>
        internal static SiegeDefeatShown Pending;

        internal static bool Watching(Player player) => player != null && player == watching;

        internal static void Update()
        {
            var world = Singleton<GameWorld>.Instance;
            bool inSiege = SiegeLauncher.InSiege && world?.MainPlayer != null;
            if (inSiege && watching == null)
            {
                watching = world.MainPlayer;
                startedAt = Time.time;
                Shots = breaches = waves = totalWaves = kills = mine = turret = defencesLost = doorsBlown = 0;
                damage = 0f;
                lastBreach = "";
                ended = SiegePhase.None;
                Pending = null;
                watching.OnDamageReceived += Hurt;
                return;
            }
            if (watching != null && inSiege)
            {
                // As it stands, for when it's over.
                string breach = SiegeState.Get("breach");
                if (breach != lastBreach) { if (breach.Length > 0) breaches++; lastBreach = breach; }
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
            if (watching != null && !inSiege) Finish();
        }

        private static void Hurt(float amount, EBodyPart part, EDamageType type, float absorbed, EFT.Ballistics.MaterialType special) => damage += amount;

        private static void Finish()
        {
            try { watching.OnDamageReceived -= Hurt; } catch (Exception) { }
            bool dead = watching.HealthController != null && !watching.HealthController.IsAlive;
            watching = null;
            float minutes = (Time.time - startedAt) / 60f;
            bool held = ended == SiegePhase.Won;
            // Endless is held as far as the last wave cleared.
            int cleared = mode == SiegeLauncher.Endless ? Mathf.Max(0, held ? waves - 1 : waves - 1) : held ? waves : Mathf.Max(0, waves - 1);
            string result = mode == SiegeLauncher.Practice ? (held ? "Held (practice)" : "Overrun (practice)")
                : mode == SiegeLauncher.Endless ? (dead ? "Went down" : "Left standing")
                : held ? "Held" : dead ? "Overrun" : "Left";
            Pending = new SiegeDefeatShown
            {
                Kind = "report",
                When = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                Extra = new List<(string, List<(string, string)>)>
                {
                    ("The siege", new List<(string, string)>
                    {
                        ("How it went", result),
                        ("Waves held", totalWaves > 0 ? $"{cleared} of {totalWaves}" : $"{cleared}"),
                        ("How long", SiegeUi.Clock(minutes * 60f)),
                    }),
                    ("Combat", new List<(string, string)>
                    {
                        ("Attackers killed", $"{kills}"),
                        ("By you", $"{mine}"),
                        ("By the mounted gun", $"{turret}"),
                        ("Shots you fired", $"{Shots}"),
                        ("Damage you took", $"{Mathf.RoundToInt(damage)}"),
                    }),
                    ("Your defences", new List<(string, string)>
                    {
                        ("Times they got in", $"{breaches}"),
                        ("Doors they blew", $"{doorsBlown}"),
                        ("Defences they blew up", $"{defencesLost}"),
                        ("Taken from your stash", held || mode != "" ? "Nothing" : "See Hideout Overrun"),
                    }),
                },
            };
            Plugin.Log.LogInfo($"[siege] After-action: {result}, {cleared} waves, {kills} killed ({mine} yours, {turret} the gun's), {Shots} shots, {damage:F0} damage taken, {breaches} times in.");
        }
    }

    // Every shot the player fires in the siege.
    [HarmonyPatch(typeof(Player.FirearmController), nameof(Player.FirearmController.InitiateShot))]
    internal static class CountShotsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Player.FirearmController __instance)
        {
            if (SiegeAfterAction.Watching(__instance._player)) SiegeAfterAction.Shots++;
        }
    }
}
