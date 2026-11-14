using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.Hideout;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>
    /// What makes one siege unlike the last: one or two of these each invasion, picked by its roll, each in a wave of its
    /// own. Smoke fills part of the hideout until someone restores the ventilation; a power surge trips the breaker; a small
    /// group gets in during a break with no warning but your sensors; or the tunnel wall gives way with no charge and no
    /// warning. The host runs them; what everyone needs to see goes out with the rest of the siege's state.
    /// </summary>
    internal static class SiegeEvents
    {
        internal enum Kind { Smoke, Surge, Silent, Collapse }

        // Each event and the wave (0 the first) it comes in.
        private static readonly Dictionary<Kind, int> planned = new Dictionary<Kind, int>();
        internal static bool CollapseThisWave;

        internal static void Reset()
        {
            planned.Clear();
            CollapseThisWave = false;
            SiegeSmoke.Stop();
        }

        /// <summary>On the host as the siege starts: what this one has, and when.</summary>
        internal static void Plan(int waves, int seed)
        {
            planned.Clear();
            if (!Plugin.SiegeEvents.Value || waves < 2) return;
            var random = new System.Random(seed ^ 0x3e7e);
            var pool = new List<Kind> { Kind.Smoke, Kind.Silent };
            if (SiegeGenerator.Built) pool.Add(Kind.Surge);
            if (SiegeEntries.TunnelUsable) pool.Add(Kind.Collapse);
            int count = random.NextDouble() < .35 ? 2 : 1;
            var waveFor = Enumerable.Range(1, waves - 1).OrderBy(_ => random.Next()).ToList();
            for (int i = 0; i < count && pool.Count > 0; i++)
            {
                var kind = pool[random.Next(pool.Count)];
                pool.Remove(kind);
                // The surge before the last wave (Black Division would cut the power anyway); the collapse once the tunnel's
                // in use (from the second wave).
                int wave = waveFor[i % waveFor.Count];
                if (kind == Kind.Surge) wave = Mathf.Min(wave, waves - 2 < 1 ? 1 : waves - 2);
                planned[kind] = Mathf.Max(1, wave);
            }
            SiegeState.Set("events", string.Join(",", planned.Keys));
            Plugin.Log.LogInfo("[siege] This siege's events: " + (planned.Count == 0 ? "none" : string.Join(", ", planned.Select(p => $"{p.Key} in wave {p.Value + 1}"))));
        }

        private static bool In(Kind kind, int wave) => planned.TryGetValue(kind, out int w) && w == wave;

        /// <summary>On the host, a break before wave <paramref name="wave"/> starting. True: some of it gets in quietly now.</summary>
        internal static bool SilentNow(int wave) => In(Kind.Silent, wave);

        /// <summary>On the host, wave <paramref name="wave"/> starting.</summary>
        internal static void WaveStarted(int wave)
        {
            CollapseThisWave = In(Kind.Collapse, wave);
            if (In(Kind.Smoke, wave)) SiegeSmoke.Start();
            if (In(Kind.Surge, wave) && !SiegeGenerator.Cut) SiegeGenerator.Trip();
        }

        /// <summary>On the host: what a player did (here or in another player's game).</summary>
        internal static void Do(string action)
        {
            if (action != null && SiegeConsole.Do(action)) return;
            switch (action)
            {
                case "vents": SiegeSmoke.Clear(); break;
                case "breaker": SiegeGenerator.ResetBreaker(); break;
                default:
                    if (action != null && action.StartsWith("rebuild:")) SiegeRebuild.Asked(action.Substring(8));
                    break;
            }
        }
    }

    /// <summary>
    /// Smoke from the damaged ventilation, thickening round the Vents (or somewhere well inside, without them) until
    /// someone restores it there, or it thins by itself after two minutes. Nobody sees far in it, them included.
    /// </summary>
    internal static class SiegeSmoke
    {
        internal const float Radius = 7f, SightInIt = 5f, Lasts = 120f;
        private static GameObject cloud;
        private static string shown = "";
        private static float clearsAt;

        internal static Vector3 Where { get; private set; }
        internal static bool Active => cloud != null;

        // On the host.
        internal static void Start()
        {
            Vector3 at;
            var vents = Object.FindObjectsOfType<HideoutArea>().FirstOrDefault(a => a.AreaTemplate != null && a.AreaTemplate.Type == EAreaType.Vents);
            if (vents != null) at = vents.transform.position;
            else
            {
                var inside = SiegeMap.Walkable.Where(p => (p - SiegeBreach.Doorway).sqrMagnitude > 10f * 10f).ToList();
                if (inside.Count == 0) return;
                at = inside[Random.Range(0, inside.Count)];
            }
            clearsAt = Time.time + Lasts;
            SiegeState.Set("smoke", $"{at.x:F1}|{at.y:F1}|{at.z:F1}");
            SiegeState.Announce("THE VENTILATION'S DAMAGED", 4f);
            SiegeState.Notify(vents != null ? "Restore it at the Vents to clear the smoke" : "The smoke will take a while to clear", 6f);
            Net.Broadcast();
            Plugin.Log.LogInfo($"[siege] Smoke at {at:F1}.");
        }

        internal static void Clear()
        {
            if (string.IsNullOrEmpty(SiegeState.Get("smoke"))) return;
            SiegeState.Set("smoke", "");
            SiegeState.Announce("VENTILATION RESTORED", 3f);
            Net.Broadcast();
            Plugin.Log.LogInfo("[siege] The smoke's cleared.");
        }

        internal static void Stop()
        {
            if (cloud != null) Object.Destroy(cloud);
            cloud = null;
            shown = "";
        }

        /// <summary>Every frame in every game: the cloud as the host says, and on the host, thinning when it's time.</summary>
        internal static void Update()
        {
            if (!SiegeLauncher.InSiege) { if (cloud != null) Stop(); return; }
            if (!Net.IsClient && Active && Time.time > clearsAt) Clear();
            string now = SiegeState.Get("smoke");
            if (now == shown) return;
            Stop();
            shown = now;
            var p = now.Split('|');
            if (p.Length < 3 || !float.TryParse(p[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float x)
                || !float.TryParse(p[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float y)
                || !float.TryParse(p[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float z)) return;
            Where = new Vector3(x, y, z);
            cloud = SiegeBlastLook.Haze(Where, Radius);
            // Everyone looks again now, not in up to ten seconds.
            foreach (var bot in Object.FindObjectsOfType<BotOwner>()) if (bot?.LookSensor != null) bot.LookSensor._nextUpdateVisibleDist = 0f;
        }

        internal static bool In(Vector3 at) => Active && (at - Where).sqrMagnitude < Radius * Radius;
    }

    // In the smoke, nobody sees far: a bot in it, or looking from beside it.
    [HarmonyLib.HarmonyPatch(typeof(LookSensor), nameof(LookSensor.CalcVisibleDistance))]
    internal static class SmokeSightPatch
    {
        [HarmonyLib.HarmonyPostfix]
        private static void Postfix(LookSensor __instance)
        {
            if (!SiegeSmoke.Active || __instance._botOwner == null || !SiegeSmoke.In(__instance._botOwner.Position)) return;
            if (__instance.VisibleDist > SiegeSmoke.SightInIt) __instance.VisibleDist = SiegeSmoke.SightInIt;
            __instance._nextUpdateVisibleDist = Mathf.Min(__instance._nextUpdateVisibleDist, Time.time + 1f);
        }
    }
}
