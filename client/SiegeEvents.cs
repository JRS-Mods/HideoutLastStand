using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.Hideout;
using EFT.InventoryLogic;
using UnityEngine;
using System.Reflection;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    /// <summary>
    /// What makes one siege unlike the last: one or two of these each invasion, picked by its roll, each in a wave of its
    /// own. They cut the ventilation and throw smoke in until someone restores it; a power surge trips the breaker; a small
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

        // For the test driver: these events and only these ("Smoke" or "Smoke,Surge,Silent,Collapse"), one a wave from the second.
        internal static string TestForce;

        /// <summary>On the host as the siege starts: what this one has, and when.</summary>
        internal static void Plan(int waves, int seed)
        {
            planned.Clear();
            if (TestForce != null)
            {
                int next = 1;
                foreach (string name in TestForce.Split(','))
                    if (System.Enum.TryParse(name.Trim(), true, out Kind forced) && !planned.ContainsKey(forced)) planned[forced] = Mathf.Min(next++, Mathf.Max(1, waves - 1));
                if (planned.Count > 0)
                {
                    SiegeState.Set("events", string.Join(",", planned.Keys));
                    Plugin.Log.LogInfo("[siege] This siege's events (for a test): " + string.Join(", ", planned.Select(p => $"{p.Key} in wave {p.Value + 1}")));
                    return;
                }
            }
            if (!SiegeRules.SiegeEvents || waves < 2) return;
            // Rolled from the siege's own roll alone, so Intelligence can tell you ahead what it'll bring; one that can't
            // happen here (a surge with no generator, a cave-in with no tunnel) just doesn't.
            foreach (var e in Roll(waves, seed))
            {
                if (e.Key == Kind.Surge && !SiegeGenerator.Built) continue;
                if (e.Key == Kind.Collapse && !SiegeEntries.TunnelUsable) continue;
                planned[e.Key] = e.Value;
            }
            SiegeState.Set("events", string.Join(",", planned.Keys));
            Plugin.Log.LogInfo("[siege] This siege's events: " + (planned.Count == 0 ? "none" : string.Join(", ", planned.Select(p => $"{p.Key} in wave {p.Value + 1}"))));
        }

        /// <summary>
        /// The events a siege with this roll has, and the wave (0 the first) each comes in, before what the hideout has is
        /// taken into account: one or two of them, never in the first wave.
        /// </summary>
        internal static Dictionary<Kind, int> Roll(int waves, int seed)
        {
            var events = new Dictionary<Kind, int>();
            if (waves < 2) return events;
            var random = new System.Random(seed ^ 0x3e7e);
            var kinds = new List<Kind> { Kind.Smoke, Kind.Silent, Kind.Surge, Kind.Collapse };
            int count = random.NextDouble() < .35 ? 2 : 1;
            var order = kinds.OrderBy(_ => random.Next()).Take(count).ToList();
            var waveFor = Enumerable.Range(1, waves - 1).OrderBy(_ => random.Next()).ToList();
            for (int i = 0; i < order.Count; i++)
            {
                int wave = waveFor[i % waveFor.Count];
                // The surge before the last wave (Black Division would cut the power anyway).
                if (order[i] == Kind.Surge) wave = Mathf.Min(wave, waves - 2 < 1 ? 1 : waves - 2);
                events[order[i]] = Mathf.Max(1, wave);
            }
            return events;
        }

        /// <summary>
        /// Whether this siege will bring smoke, worked out as the siege works it out (for the server, so the attackers come
        /// with smoke grenades): before it starts, from its roll and the hideout.
        /// </summary>
        internal static bool SmokeThisSiege
        {
            get
            {
                if (TestForce != null && TestForce.Split(',').Any(n => n.Trim().Equals(nameof(Kind.Smoke), System.StringComparison.OrdinalIgnoreCase))) return true;
                if (!SiegeRules.SiegeEvents) return false;
                int tier = DefenceRating.Tier(DefenceRating.Percent(HideoutCopy.Levels()));
                int waves = SiegeModes.Scale(DefenceRating.Waves(tier, HideoutCopy.Seed)).Length;
                return Roll(waves, HideoutCopy.Seed ?? 0).ContainsKey(Kind.Smoke);
            }
        }

        private static bool In(Kind kind, int wave) => planned.TryGetValue(kind, out int w) && w == wave;

        /// <summary>On the host, a break before wave <paramref name="wave"/> starting. True: some of it gets in quietly now.</summary>
        internal static bool SilentNow(int wave) => In(Kind.Silent, wave);

        /// <summary>On the host, wave <paramref name="wave"/> starting.</summary>
        internal static void WaveStarted(int wave)
        {
            // The tunnel wall can only cave in while it's standing: the first wave they use the tunnel, they blow it if it hasn't
            // gone. So a cave-in comes then, whichever wave it was planned for (a later one never came).
            CollapseThisWave = planned.TryGetValue(Kind.Collapse, out int collapse) && (collapse == wave || (!SiegeEntries.TunnelOpen && collapse > wave));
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
                case "leaveEndless": SiegeDirector.Instance?.LeaveEndless(); break;
                default:
                    if (action != null && action.StartsWith("rebuild:")) SiegeRebuild.Asked(action.Substring(8));
                    break;
            }
        }
    }

    /// <summary>
    /// The ventilation cut: with it off, they smoke the hideout out. Those of them with smoke grenades (the server gave them
    /// some, as it does gas) throw them at you now and then (SiegeDirector.SmokeIn), and the game makes the smoke, as for any
    /// smoke grenade: every game sees it, and the bots know of it. It goes on until someone restores the Vents, or for two
    /// minutes without them; restoring them stops the clouds there are too. Nobody sees far in any smoke in a siege, yours
    /// included: a laser's about the only thing that shows.
    /// </summary>
    internal static class SiegeSmoke
    {
        internal const float SightInIt = 4f, Lasts = 120f, Reach = 5f;
        // The game's smoke grenades (RDG-2B, M18): what they bring for it.
        private static readonly HashSet<string> Grenades = new HashSet<string> { "5a2a57cfc4a2826c6e06d44a", "617aa4dd8166f034d57de9c5" };
        private static string shown = "";
        private static float clearsAt;

        // Every smoke grenade gone off in this siege, anyone's, while it lasts.
        private sealed class Cloud
        {
            internal SmokeGrenade Grenade;
            internal Vector3 At;
            internal float Until;
        }

        private static readonly List<Cloud> clouds = new List<Cloud>();

        /// <summary>Whether the ventilation's cut (the host says, every game knows).</summary>
        internal static bool Active => !string.IsNullOrEmpty(SiegeState.Get("smoke"));

        /// <summary>Whether there's any smoke about: the sight patch's quick way out.</summary>
        internal static bool Any => clouds.Count > 0;

        // On the host, as its wave starts.
        internal static void Start()
        {
            var vents = Object.FindObjectsOfType<HideoutArea>().FirstOrDefault(a => a.AreaTemplate != null && a.AreaTemplate.Type == EAreaType.Vents);
            clearsAt = Time.time + Lasts;
            SiegeState.Set("smoke", "1");
            SiegeState.Announce(Loc.K("banner.ventsDamaged"), 4f);
            SiegeState.Notify(vents != null ? Loc.K("notice.restoreVents") : Loc.K("notice.smokeClears"), 6f);
            Net.Broadcast();
            Plugin.Log.LogInfo($"[siege] The ventilation's cut: they'll smoke the hideout{(vents != null ? " until the Vents are restored" : "")}.");
        }

        // On the host: the Vents restored, or its time's up.
        internal static void Clear()
        {
            if (!Active) return;
            SiegeState.Set("smoke", "");
            SiegeState.Announce(Loc.K("banner.ventsRestored"), 3f);
            Net.Broadcast();
            Plugin.Log.LogInfo("[siege] The ventilation's back: no more smoke, and what's there thins.");
        }

        internal static void Stop()
        {
            clouds.Clear();
            shown = "";
        }

        /// <summary>A smoke grenade of his to throw, or null.</summary>
        internal static ThrowWeap On(BotOwner bot)
        {
            try { return bot?.GetPlayer?.Inventory?.Equipment?.GetAllItems().OfType<ThrowWeap>().FirstOrDefault(g => Grenades.Contains(g.TemplateId.ToString())); }
            catch (System.Exception) { return null; }
        }

        /// <summary>A smoke grenade's gone off (any of them, in every game): noted while it lasts, for who can see whom.</summary>
        internal static void Exploded(SmokeGrenade grenade)
        {
            if (grenade == null || !SiegeLauncher.InSiege) return;
            clouds.Add(new Cloud { Grenade = grenade, At = grenade.transform.position, Until = Time.time + grenade.EmitTime + 20f });
            Plugin.Log.LogInfo($"[siege] Smoke went off at {grenade.transform.position:F1} ({clouds.Count} clouds).");
            // Everyone looks again now there's smoke somewhere new, not in up to ten seconds.
            var owners = Singleton<IBotGame>.Instantiated ? Singleton<IBotGame>.Instance.BotsController?.Bots?.BotOwners : null;
            if (owners != null) foreach (var bot in owners) if (bot?.LookSensor != null) bot.LookSensor._nextUpdateVisibleDist = 0f;
        }

        /// <summary>Every frame in every game: the ventilation as the host says, the clouds kept up to date; on the host, its time.</summary>
        internal static void Update()
        {
            if (!SiegeLauncher.InSiege) { if (clouds.Count > 0 || shown != "") Stop(); return; }
            if (!Net.IsClient && Active && Time.time > clearsAt) Clear();
            string now = SiegeState.Get("smoke");
            if (now != shown)
            {
                // Back on: the clouds there are stop pouring out, and thin.
                if (string.IsNullOrEmpty(now) && shown != "") Thin();
                shown = now;
            }
            for (int i = clouds.Count - 1; i >= 0; i--)
            {
                var c = clouds[i];
                if (c.Grenade == null || Time.time > c.Until) { clouds.RemoveAt(i); continue; }
                c.At = c.Grenade.transform.position;
            }
        }

        // The ventilation back on: every cloud stops making smoke, and what's out fades as it would.
        private static void Thin()
        {
            foreach (var c in clouds)
            {
                if (c.Grenade == null) continue;
                foreach (var system in c.Grenade.GetComponentsInChildren<ParticleSystem>(true)) system.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                c.Until = Mathf.Min(c.Until, Time.time + 10f);
            }
        }

        /// <summary>Somewhere in smoke.</summary>
        internal static bool In(Vector3 at)
        {
            for (int i = 0; i < clouds.Count; i++)
                if ((clouds[i].At - at).sqrMagnitude < Reach * Reach) return true;
            return false;
        }
    }

    // Each smoke grenade as it goes off.
    internal sealed class SmokeExplodedPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(SmokeGrenade), nameof(SmokeGrenade.OnExplosion));

        [PatchPostfix]
        private static void Postfix(SmokeGrenade __instance)
        {
            try { SiegeSmoke.Exploded(__instance); SiegeGas.Exploded(__instance); }
            catch (System.Exception e) { Plugin.Log.LogWarning("[siege] Smoke: " + e.Message); }
        }
    }

    // In the smoke, nobody sees far: a bot in it, or looking from beside it.
    internal sealed class SmokeSightPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LookSensor), nameof(LookSensor.CalcVisibleDistance));

        [PatchPostfix]
        private static void Postfix(LookSensor __instance)
        {
            if (!SiegeSmoke.Any || __instance._botOwner == null || !SiegeSmoke.In(__instance._botOwner.Position)) return;
            if (__instance.VisibleDist > SiegeSmoke.SightInIt) __instance.VisibleDist = SiegeSmoke.SightInIt;
            __instance._nextUpdateVisibleDist = Mathf.Min(__instance._nextUpdateVisibleDist, Time.time + 1f);
        }
    }
}
