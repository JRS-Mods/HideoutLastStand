using System.Linq;
using EFT;
using UnityEngine;

namespace HideoutSiege
{
    public enum SiegeDifficulty { Easy, Normal, Hard, Hardcore }

    /// <summary>
    /// How often your own hideout's invaded: as the server's set (Server), one of its presets, or the hours you set (Custom).
    /// The presets' hours are the server's own (server/SiegeRoutes.cs, Hours).
    /// </summary>
    public enum SiegeFrequency { Server, Casual, Normal, Hardcore, Custom }

    internal static class SiegeFrequencies
    {
        /// <summary>The hours between invasions to ask the server for: none to go by its own.</summary>
        internal static (double? Min, double? Max) Hours()
        {
            switch (Plugin.Frequency?.Value ?? SiegeFrequency.Server)
            {
                case SiegeFrequency.Casual: return (6, 12);
                case SiegeFrequency.Normal: return (3, 8);
                case SiegeFrequency.Hardcore: return (1, 3);
                case SiegeFrequency.Custom: return (Plugin.MinHours.Value, Plugin.MaxHours.Value);
                default: return (null, null);
            }
        }
    }

    /// <summary>
    /// The host's difficulty, and what it changes: how big the waves are, how good a shot they are, and (on the server) how
    /// much they take if they win. The other players go by the host's, as the host says it.
    /// </summary>
    internal static class SiegeModes
    {
        internal static SiegeDifficulty Current
        {
            get
            {
                if (Net.IsClient && int.TryParse(SiegeState.Get("difficulty"), out int said)) return (SiegeDifficulty)Mathf.Clamp(said, 0, 3);
                return Plugin.Difficulty.Value;
            }
        }

        /// <summary>On the host as the siege starts: everyone goes by this.</summary>
        internal static void Share() => SiegeState.Set("difficulty", ((int)Plugin.Difficulty.Value).ToString());

        internal static float WaveSize(SiegeDifficulty d) => d == SiegeDifficulty.Easy ? .7f : d == SiegeDifficulty.Hard ? 1.3f : d == SiegeDifficulty.Hardcore ? 1.6f : 1f;

        /// <summary>The waves at this difficulty: Easy's are smaller (never empty), Hard's and Hardcore's bigger.</summary>
        internal static WaveSpec[] Scale(WaveSpec[] waves)
        {
            float by = WaveSize(Plugin.Difficulty.Value);
            if (Mathf.Approximately(by, 1f)) return waves;
            return waves.Select(w => by > 1f ? w.Times(by) : new WaveSpec(w.Parts.Select(p => (p.Rung, p.Count == 0 ? 0 : Mathf.Max(1, Mathf.RoundToInt(p.Count * by)))).ToArray(), w.Boss)).ToArray();
        }

        /// <summary>How good they are. Bosses and their guards are as the game sends them, whatever the difficulty.</summary>
        internal static BotDifficulty Shots(BotDifficulty usual, bool bossOrGuard)
        {
            if (bossOrGuard) return usual;
            switch (Plugin.Difficulty.Value)
            {
                case SiegeDifficulty.Easy: return usual == BotDifficulty.hard ? BotDifficulty.normal : BotDifficulty.easy;
                case SiegeDifficulty.Hard: return BotDifficulty.hard;
                case SiegeDifficulty.Hardcore: return BotDifficulty.impossible;
                default: return usual;
            }
        }

        /// <summary>The time to prepare: the setting, or, with it varying, anywhere from half of it to all of it.</summary>
        internal static float PrepTime(int seed)
        {
            float set = Plugin.PrepTime.Value;
            if (!Plugin.VaryPrep.Value) return set;
            var random = new System.Random(seed ^ 0x5eed);
            return Mathf.Max(Mathf.Min(15f, set), set * (.5f + .5f * (float)random.NextDouble()));
        }

        // From the second wave, this often a wave gets reinforcements, once it's half down: a quarter of it again.
        private const float ReinforceChance = .3f;

        internal static int Reinforcing(int wave, int size)
        {
            if (!Plugin.Reinforcements.Value || wave < 1 || size < 2 || (!SiegeDirector.TestAlways && Random.value >= ReinforceChance)) return 0;
            return Mathf.Max(1, Mathf.RoundToInt(size * .25f));
        }
    }
}
