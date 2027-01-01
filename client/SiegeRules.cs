using System;
using System.Collections;
using System.Threading.Tasks;
using System.Text.Json.Serialization;
using SPTushonka.Common.Http;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>
    /// How the siege plays: its difficulty, timings, which parts of it are on, its shutters, and whether the menu offers the
    /// Shared Hideout. The server's config.json sets all of it, the same for every siege on that server whoever hosts it (a
    /// Fika headless too). Each game asks as the raid starts, and the menu has it with each invasion status it's sent.
    /// Until the server's said, these are its defaults.
    /// </summary>
    internal static class SiegeRules
    {
        private const float AskGivesUp = 5f;

        internal static SiegeDifficulty Difficulty = SiegeDifficulty.Normal;
        internal static float Prepare = 60f, BetweenWaves = 180f, Loot = 600f, ShutterSeconds = 2f;
        internal static bool VaryPrep, SiegeEvents = true, Objectives = true, SmarterAttackers = true, Reinforcements = true,
            TeammatesHold = true, AlarmShutters = true, SharedButton, Practice = true, Endless = true;
        internal static int AttackersAtOnce = 5, MorePerPlayer = 50, ShutterCharges = 1, ChargesPerWave = 4;

        /// <summary>For the dev harness: run after each answer from the server, to put its test values back over the server's.</summary>
        internal static event Action Tested;

        // The Shared Hideout button's to be put up or taken down: done from the menu's own update (SharedHideout.Update),
        // as an answer can come in off Unity's thread.
        private static volatile bool sharedButtonChanged;

        /// <summary>Asks the server, waiting a few seconds at most: the last it said (or the defaults) if it doesn't answer.</summary>
        internal static IEnumerator Ask()
        {
            var asking = Task.Run(() => RequestHandler.PostJson(SiegeIds.RouteRules, "{}"));
            float giveUp = Time.time + AskGivesUp;
            while (!asking.IsCompleted && Time.time < giveUp) yield return null;
            try
            {
                if (!asking.IsCompleted) Plugin.Log.LogWarning("[siege] The server didn't say how the siege plays in time: going by the last it said.");
                else if (asking.IsFaulted) Plugin.Log.LogWarning("[siege] Couldn't ask the server how the siege plays: " + asking.Exception?.GetBaseException().Message);
                else Apply(Json.Read<SiegeRulesSaid>(asking.Result));
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] The server's answer on how the siege plays didn't make sense: " + e.Message); }
            Plugin.Log.LogInfo($"[siege] Server settings: {Difficulty}; {Prepare:F0} s to prepare{(VaryPrep ? " (varies)" : "")}, {BetweenWaves:F0} s between waves, "
                + $"{Loot:F0} s to loot after; {AttackersAtOnce} at once, +{MorePerPlayer}% a wave per extra player; events {SiegeEvents}, objectives {Objectives}, "
                + $"smarter attackers {SmarterAttackers}, reinforcements {Reinforcements}, teammates hold posts {TeammatesHold}; shutters take {ShutterCharges} "
                + $"charge(s), roll in {ShutterSeconds:0.#} s, drop on an alarm {AlarmShutters}; {ChargesPerWave} charges a wave; practice {Practice}, endless {Endless}.");
        }

        /// <summary>Takes what the server said. Anything it didn't say stays as it was.</summary>
        internal static void Apply(SiegeRulesSaid said)
        {
            if (said != null)
            {
                if (said.Difficulty is int d) Difficulty = (SiegeDifficulty)Mathf.Clamp(d, 0, 3);
                if (said.Prepare is float prepare) Prepare = Mathf.Clamp(prepare, 10f, 300f);
                if (said.VaryPrep is bool vary) VaryPrep = vary;
                if (said.BetweenWaves is float between) BetweenWaves = Mathf.Clamp(between, 0f, 600f);
                if (said.Loot is float loot) Loot = Mathf.Clamp(loot, 10f, 900f);
                if (said.AttackersAtOnce is int atOnce) AttackersAtOnce = Mathf.Clamp(atOnce, 1, 20);
                if (said.MorePerPlayer is int more) MorePerPlayer = Mathf.Clamp(more, 0, 200);
                if (said.SiegeEvents is bool events) SiegeEvents = events;
                if (said.Objectives is bool objectives) Objectives = objectives;
                if (said.SmarterAttackers is bool smarter) SmarterAttackers = smarter;
                if (said.Reinforcements is bool reinforcements) Reinforcements = reinforcements;
                if (said.TeammatesHold is bool hold) TeammatesHold = hold;
                if (said.ShutterCharges is int charges) ShutterCharges = Mathf.Clamp(charges, 1, 5);
                if (said.ChargesPerWave is int perWave) ChargesPerWave = Mathf.Clamp(perWave, 1, 20);
                if (said.ShutterSeconds is float roll) ShutterSeconds = Mathf.Clamp(roll, .5f, 8f);
                if (said.AlarmShutters is bool alarm) AlarmShutters = alarm;
                if (said.Practice is bool practice) Practice = practice;
                if (said.Endless is bool endless) Endless = endless;
                if (said.SharedButton is bool shared && shared != SharedButton)
                {
                    SharedButton = shared;
                    sharedButtonChanged = true;
                }
            }
            Tested?.Invoke();
        }

        /// <summary>Whether the Shared Hideout button's changed since this was last asked (from Unity's thread).</summary>
        internal static bool SharedButtonChanged()
        {
            if (!sharedButtonChanged) return false;
            sharedButtonChanged = false;
            return true;
        }
    }

    /// <summary>How the siege plays, as the server says it: every field there, or none from an older server mod.</summary>
    public sealed class SiegeRulesSaid
    {
        public int? Difficulty, AttackersAtOnce, MorePerPlayer, ShutterCharges, ChargesPerWave;
        public float? Prepare, BetweenWaves, Loot, ShutterSeconds;
        public bool? VaryPrep, SiegeEvents, Objectives, SmarterAttackers, Reinforcements, TeammatesHold, AlarmShutters, SharedButton, Practice, Endless;
    }
}
