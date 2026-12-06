using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;

namespace HideoutSiege
{
    /// <summary>
    /// What Intelligence tells you of the next siege, once it's learned its roll: whether they're bringing gas, which events
    /// it has and when (the ventilation wrecked and the hideout full of smoke, the power cut, some of them slipping in
    /// quietly), and when a saboteur goes for your generator or cameras. All of it comes from the siege's roll, the same
    /// one the siege itself goes by, so what you're told is what comes. Shown on the threat board, said by the radio on a
    /// raid, and given again as the siege starts.
    /// </summary>
    internal static class SiegeIntel
    {
        /// <summary>Whether a saboteur goes for your power or cameras in this wave (0 the first; never before the third).</summary>
        internal static bool Saboteur(int seed, int wave) => wave >= 2 && new System.Random(seed ^ 0x5AB0 ^ (wave * 7919)).NextDouble() < .5;

        /// <summary>What's coming, a line each, for a siege on this roll at this tier.</summary>
        internal static List<string> Lines(int seed, int tier)
        {
            var lines = new List<string>();
            try
            {
                int waves = DefenceRating.Waves(tier, seed).Length;
                if (SiegeGas.Planned(seed, tier)) lines.Add(Loc.T("intel.gas"));
                if (Plugin.SiegeEvents.Value)
                    foreach (var e in SiegeEvents.Roll(waves, seed).OrderBy(e => e.Value))
                    {
                        switch (e.Key)
                        {
                            case SiegeEvents.Kind.Smoke: lines.Add(Loc.T("intel.smoke", e.Value + 1)); break;
                            case SiegeEvents.Kind.Surge: if (SiegeGenerator.Built) lines.Add(Loc.T("intel.surge", e.Value + 1)); break;
                            case SiegeEvents.Kind.Silent: lines.Add(Loc.T("intel.silent", e.Value + 1)); break;
                        }
                    }
                if (Plugin.SmarterAttackers.Value)
                    for (int w = 2; w < waves; w++)
                        if (Saboteur(seed, w)) { lines.Add(Loc.T("intel.saboteur", w + 1)); break; }
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("[siege] Intel: " + e.Message); }
            return lines;
        }

        /// <summary>For the next siege as the server has it, if Intelligence has learned it; empty otherwise.</summary>
        internal static List<string> Next(SiegeStatus status)
        {
            if (status == null || !status.Known || status.NextSeed <= 0) return new List<string>();
            if (status.NextSeed == keptSeed && keptLanguage == Loc.Language && UnityEngine.Time.realtimeSinceStartup < keptUntil) return kept;
            kept = Lines(status.NextSeed, DefenceRating.Tier(DefenceRating.Percent(HideoutCopy.Levels())));
            keptSeed = status.NextSeed;
            keptLanguage = Loc.Language;
            keptUntil = UnityEngine.Time.realtimeSinceStartup + 5f;
            return kept;
        }

        private static List<string> kept = new List<string>();
        private static string keptLanguage;
        private static int keptSeed;
        private static float keptUntil;

        private static bool briefed;

        /// <summary>Each frame: as a siege Intelligence knew of starts, what it said, again, with whether your mask's on.</summary>
        internal static void Update()
        {
            if (!SiegeLauncher.InSiege) { briefed = false; return; }
            if (briefed || SiegeState.Phase != SiegePhase.Prep && SiegeState.Phase != SiegePhase.Intermission && SiegeState.Phase != SiegePhase.Fighting) return;
            briefed = true;
            if (SiegeState.Get("intel") != "1" || HideoutCopy.Seed == null) return;
            var lines = Lines(HideoutCopy.Seed.Value, SiegeState.Tier > 0 ? SiegeState.Tier : DefenceRating.Tier(DefenceRating.Percent(HideoutCopy.Levels())));
            if (lines.Count == 0) return;
            if (SiegeState.Get("gasplan") == "1")
            {
                var me = Singleton<GameWorld>.Instance?.MainPlayer;
                if (me != null && !SiegeGas.Masked(me)) lines[0] = Loc.T(SiegeGas.CarriesMask(me) ? "notice.gasMaskCarried" : "notice.gasMaskNone");
            }
            SiegeState.Notify(Loc.T("intel.briefing") + "  " + string.Join("  ·  ", lines), 10f);
            Plugin.Log.LogInfo("[siege] Intelligence's briefing: " + string.Join(" | ", lines));
        }
    }
}
