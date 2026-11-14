using System.Collections;
using System.Collections.Generic;
using System.Linq;
using EFT;
using EFT.Hideout;
using UnityEngine;
using UnityEngine.AI;

namespace HideoutSiege
{
    /// <summary>
    /// How the attackers fight smarter: flashbangs through a breach, both ways in at once, a scout sent ahead to see where
    /// you're weakest, a saboteur for the generator, and falling back to regroup with reinforcements when a wave's going
    /// badly.
    /// </summary>
    internal sealed partial class SiegeDirector
    {
        // ---- flashbangs -----------------------------------------------------------------------------------------

        private int flashes;

        // Raiders and better throw one in through what they've just blown, a moment after, towards the nearest of you.
        private void FlashThrough(Vector3 breach, int wave)
        {
            if (!Plugin.SmarterAttackers.Value || wave < 0 || wave >= waves.Length) return;
            if (!waves[wave].Parts.Any(p => p.Count > 0 && p.Rung >= Rung.Raiders) && waves[wave].Boss == null) return;
            StartCoroutine(Flash(breach));
        }

        private IEnumerator Flash(Vector3 breach)
        {
            yield return new WaitForSeconds(1.2f);
            var defenders = Defenders().ToList();
            if (finished || defenders.Count == 0) yield break;
            var nearest = defenders.OrderBy(d => (d.Position - breach).sqrMagnitude).First();
            Vector3 way = nearest.Position - breach;
            way.y = 0f;
            Vector3 spot = breach + way.normalized * Mathf.Min(4f, way.magnitude * .6f);
            spot = NavMesh.SamplePosition(spot, out var hit, 2f, NavMesh.AllAreas) ? hit.position + Vector3.up * .3f : breach;
            flashes++;
            SiegeState.Set("flash", $"{flashes}|{spot.x:F2}|{spot.y:F2}|{spot.z:F2}");
            Net.Broadcast();
            Plugin.Log.LogInfo($"[siege] A flashbang through the breach at {spot:F1}.");
        }

        // ---- a scout, and where they come in ---------------------------------------------------------------------

        // What their last scout saw: how many of your defences guard each way in. Null if none came back.
        private (int Front, int Second)? intel;

        // In a break, one of them slips in through the front door, looks round for a few seconds and goes back to tell the
        // rest. Kill him and they come in blind.
        private IEnumerator Scout(WaveSpec wave)
        {
            if (!Plugin.SmarterAttackers.Value || second == Second.None) yield break;
            yield return new WaitForSeconds(2f);
            if (finished) yield break;
            scoutPending = true;
            SpawnOne(WildSpawnType.assault);
            float giveUp = Time.time + 10f;
            while (scout == null && Time.time < giveUp) yield return null;
            var bot = scout;
            scout = null;
            if (bot == null) { scoutPending = false; yield break; }
            Plugin.Log.LogInfo("[siege] A scout's come in to look round.");
            if (HideoutCopy.Unlocked(SiegeUnlocks.Detection)) SiegeMarkers.Breach(SiegeBreach.Doorway, "A SCOUT");
            Vector3 look = NavMesh.SamplePosition(SiegeBreach.Doorway - SiegeBreach.Outward * 3f, out var hit, 2f, NavMesh.AllAreas) ? hit.position : SiegeBreach.Doorway;
            yield return RushTo(bot, look);
            float watching = Time.time + 4f;
            while (Time.time < watching && bot != null && !bot.IsDead && !finished) yield return null;
            if (bot == null || bot.IsDead || finished) { intel = null; Plugin.Log.LogInfo("[siege] The scout didn't come back: they come in blind."); yield break; }
            // Seen enough: back the way he came, and gone.
            Vector3 back = SiegeEntries.GateHolding.Count > 0 ? SiegeEntries.GateHolding[0] : SiegeBreach.Doorway + SiegeBreach.Outward * 5f;
            yield return RushTo(bot, back);
            if (bot == null || bot.IsDead || finished) { intel = null; yield break; }
            intel = (DefencesNear(SiegeBreach.Doorway - SiegeBreach.Outward * 2f), DefencesNear(SecondInside()));
            Plugin.Log.LogInfo($"[siege] The scout's back: {intel.Value.Front} defences at the front door, {intel.Value.Second} the other way.");
            try { attackers.Remove(bot); bot.LeaveData.RemoveFromMap(); }
            catch (System.Exception e) { Plugin.Log.LogWarning("[siege] The scout didn't leave: " + e.Message); }
        }

        private bool scoutPending;
        private BotOwner scout;

        private static int DefencesNear(Vector3 at) => SiegeDecor.Standing().Count(d => (d.position - at).sqrMagnitude < 10f * 10f);

        private Vector3 SecondInside() => second == Second.Tunnel ? SiegeEntries.TunnelInside : emergencyCentre;

        /// <summary>
        /// How many of the wave come the second way. Without a scout's word, half. With it, two thirds by whichever way had
        /// fewer of your defences guarding it, a third by the other.
        /// </summary>
        private int SecondShare(int coming)
        {
            int half = Mathf.Max(1, coming / SecondEntryShare);
            if (intel == null || !Plugin.SmarterAttackers.Value) return half;
            var (front, other) = intel.Value;
            if (front == other) return half;
            int share = other < front ? Mathf.CeilToInt(coming * 2f / 3f) : Mathf.Max(1, coming / 3);
            Plugin.Log.LogInfo($"[siege] Going by their scout: {share} of {coming} come the second way.");
            return Mathf.Clamp(share, 1, Mathf.Max(1, coming - 1));
        }

        // ---- both ways at once -----------------------------------------------------------------------------------

        // With a second way in, those at the front door wait for the others' charge, so they come at you from both sides together.
        private float TogetherAfter()
        {
            if (!Plugin.SmarterAttackers.Value || second == Second.None || SecondGroup().Count == 0) return 0f;
            bool charge = second == Second.Tunnel ? !SiegeEntries.TunnelOpen && !SiegeEvents.CollapseThisWave : SiegeBreach.EmergencyDoor() != null && SiegeBreach.IsShut(SiegeBreach.EmergencyDoor());
            SiegeState.Announce("THEY'RE COMING FROM TWO SIDES", 3f);
            return charge ? InnerFuse : 0f;
        }

        // ---- sabotage ----------------------------------------------------------------------------------------------

        // From the third wave, now and then one of them goes for the generator: get there and stay a few seconds, and the
        // breaker's tripped, lights and mounted gun out until someone resets it.
        private IEnumerator Saboteur(int wave)
        {
            if (!Plugin.SmarterAttackers.Value || wave < 2 || UnityEngine.Random.value > .5f) yield break;
            // Your cameras, if you've some working: half the time he goes for one of those.
            var camera = SiegeCctv.Cameras.Where(c => c != null && c.gameObject.activeInHierarchy).OrderBy(_ => UnityEngine.Random.value).FirstOrDefault();
            if (camera != null && (UnityEngine.Random.value < .5f || !SiegeGenerator.Built || SiegeGenerator.Cut))
            {
                yield return new WaitForSeconds(3f);
                var wrecker = attackers.Where(b => b != null && !b.IsDead && !Waiting.Contains(b) && !Breachers.Contains(b) && !BossOrGuard(b.Profile.Info.Settings.Role)).OrderBy(_ => UnityEngine.Random.value).FirstOrDefault();
                if (wrecker == null || finished) yield break;
                Vector3 under = NavMesh.SamplePosition(camera.position, out var floor, 3f, NavMesh.AllAreas) ? floor.position : camera.position;
                if (HideoutCopy.Unlocked(SiegeUnlocks.Detection)) SiegeMarkers.Breach(under, "SABOTEUR: CAMERA");
                yield return RushTo(wrecker, under);
                if (wrecker == null || wrecker.IsDead || finished || (wrecker.Position - under).sqrMagnitude > 2.5f * 2.5f) yield break;
                yield return new WaitForSeconds(2f);
                if (wrecker == null || wrecker.IsDead || finished) yield break;
                SiegeCctv.Wrecked(camera);
                SiegeState.Notify("They've put out one of your cameras", 3f);
                yield break;
            }
            if (!SiegeGenerator.Built || SiegeGenerator.Cut) yield break;
            var generator = Object.FindObjectsOfType<HideoutArea>().FirstOrDefault(a => a.AreaTemplate != null && a.AreaTemplate.Type == EAreaType.Generator);
            if (generator == null) yield break;
            yield return new WaitForSeconds(3f);
            var bot = attackers.Where(b => b != null && !b.IsDead && !Waiting.Contains(b) && !Breachers.Contains(b) && !BossOrGuard(b.Profile.Info.Settings.Role)).OrderBy(_ => UnityEngine.Random.value).FirstOrDefault();
            if (bot == null || finished) yield break;
            Vector3 at = NavMesh.SamplePosition(generator.transform.position, out var hit, 3f, NavMesh.AllAreas) ? hit.position : generator.transform.position;
            Plugin.Log.LogInfo($"[siege] A {bot.Profile.Info.Settings.Role} is going for the generator at {at:F1}.");
            if (HideoutCopy.Unlocked(SiegeUnlocks.Detection)) SiegeMarkers.Breach(at, "SABOTEUR: GENERATOR");
            // There, past whoever's in the way: he only fights if one of you is close.
            yield return RushTo(bot, at);
            if (bot == null || bot.IsDead || finished || (bot.Position - at).sqrMagnitude > 2.5f * 2.5f) yield break;
            float done = Time.time + 3f;
            while (Time.time < done && bot != null && !bot.IsDead && !finished) yield return null;
            if (bot == null || bot.IsDead || finished || SiegeGenerator.Cut || SiegeGenerator.Off) yield break;
            SiegeGenerator.Trip();
            GeneratorLost();
            SiegeState.Announce("THEY'VE SABOTAGED THE GENERATOR", 3f);
            Net.Broadcast();
        }

        // ---- suppressing fire ----------------------------------------------------------------------------------------

        // A wave of Raiders and better: once they're in, a couple of those who can't see you hold where they are and fire
        // at where you are for a while, keeping your head down while the rest come on.
        private IEnumerator Suppression(int wave)
        {
            if (!Plugin.SmarterAttackers.Value || wave < 1 || !waves[wave].Parts.Any(p => p.Count > 0 && p.Rung >= Rung.Raiders)) yield break;
            yield return new WaitForSeconds(6f);
            var defenders = Defenders().ToList();
            if (finished || defenders.Count == 0) yield break;
            var picked = attackers.Where(b => b != null && !b.IsDead && !Waiting.Contains(b) && !Breachers.Contains(b) && b != thief && b != carrier && b != prisoner && !SiegePush.Sees(b)
                    && (b.Position - SiegeBreach.Doorway).sqrMagnitude < 12f * 12f)
                .OrderBy(_ => UnityEngine.Random.value).Take(2).ToList();
            if (picked.Count == 0) yield break;
            var target = defenders.OrderBy(d => (d.Position - picked[0].Position).sqrMagnitude).First();
            foreach (var bot in picked) SiegePush.Suppress(bot, target.Position + Vector3.up * 1.2f, 8f);
            SiegeState.Notify("They're putting down covering fire", 3f);
            Plugin.Log.LogInfo($"[siege] {picked.Count} of them are suppressing {target.Position:F1}.");
        }

        /// <summary>A defence they blew is rebuilt: it's not broken after the siege.</summary>
        internal void Rebuilt(Vector3 at) => broke.RemoveAll(b => b.Kind == "defence" && (new Vector3(b.X, b.Y, b.Z) - at).sqrMagnitude < .6f * .6f);

        // ---- falling back --------------------------------------------------------------------------------------------

        // Once a wave's down to a few, sometimes the rest pull back up the stairs, and come again a little later with more.
        private const float RegroupChance = .35f, RegroupAfter = 12f;

        private bool Regroups(int wave) => Plugin.SmarterAttackers.Value && wave >= 1 && UnityEngine.Random.value < RegroupChance;

        private void FallBack()
        {
            SiegeState.Announce("THEY'RE FALLING BACK", 3f);
            Net.Broadcast();
            Vector3 back = SiegeEntries.GateHolding.Count > 0 ? SiegeEntries.GateHolding[0] : SiegeBreach.Doorway + SiegeBreach.Outward * 5f;
            foreach (var bot in attackers.Where(b => b != null && !b.IsDead && !Breachers.Contains(b) && !Waiting.Contains(b)).ToList())
                StartCoroutine(RushTo(bot, back));
            Plugin.Log.LogInfo("[siege] They're falling back to regroup.");
        }
    }

    /// <summary>Flashbangs, as the host says where: each new one goes off in every game.</summary>
    internal static class SiegeFlashes
    {
        private static string shown = "";

        internal static void Update()
        {
            if (!SiegeLauncher.InSiege) { shown = ""; return; }
            string now = SiegeState.Get("flash");
            if (now == shown) return;
            shown = now;
            var p = now.Split('|');
            var c = System.Globalization.CultureInfo.InvariantCulture;
            if (p.Length < 4 || !float.TryParse(p[1], System.Globalization.NumberStyles.Float, c, out float x) || !float.TryParse(p[2], System.Globalization.NumberStyles.Float, c, out float y)
                || !float.TryParse(p[3], System.Globalization.NumberStyles.Float, c, out float z)) return;
            SiegeBreach.Flashbang(new Vector3(x, y, z));
        }
    }
}
