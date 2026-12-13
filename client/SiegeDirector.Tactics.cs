using System.Collections;
using System.Collections.Generic;
using System.Linq;
using EFT;
using EFT.Hideout;
using EFT.InventoryLogic;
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

        // Through what they've just blown, a moment after, towards the nearest of you: one of them near it throws his own
        // flashbang in (the game's, seen and heard in every game). With nobody to throw one, Raiders and better have the
        // bang go off anyway, as before. Then those near it rush in while you're blind, and one covers the way in with smoke
        // if any of you can see it.
        private void FlashThrough(Vector3 breach, int wave)
        {
            if (!Plugin.SmarterAttackers.Value || wave < 0 || wave >= waves.Length) return;
            bool hard = waves[wave].Parts.Any(p => p.Count > 0 && p.Rung >= Rung.Raiders) || waves[wave].Boss != null;
            StartCoroutine(Flash(breach, hard));
            StartCoroutine(SmokeEntry(breach, wave));
        }

        /// <summary>A flashbang of his to throw (or a stun grenade), or null.</summary>
        private static ThrowWeap FlashOn(BotOwner bot)
        {
            try { return bot?.GetPlayer?.Inventory?.Equipment?.GetAllItems().OfType<ThrowWeap>().FirstOrDefault(g => g.ThrowType == ThrowWeapType.flash_grenade || g.ThrowType == ThrowWeapType.stun_grenade); }
            catch (System.Exception) { return null; }
        }

        // Free to throw something: not holding outside, not on a job, not already throwing, not in a fight his own AI has,
        // and with something in his hands (one with empty hands didn't throw: the 2026-12-05 benchmark).
        private bool FreeToThrow(BotOwner b) => b != null && !b.IsDead && !Waiting.Contains(b) && !Breachers.Contains(b) && !SiegeGas.Throwing(b)
            && b != thief && b != carrier && b != prisoner && !InFight(b) && !EmptyHanded(b);

        private static bool EmptyHanded(BotOwner b)
        {
            try { return b.GetPlayer?.HandsController == null || b.GetPlayer.HandsController.GetType().Name == "EmptyHandsController"; }
            catch (System.Exception) { return true; }
        }

        private IEnumerator Flash(Vector3 breach, bool hard)
        {
            yield return new WaitForSeconds(1f);
            var defenders = Defenders().ToList();
            if (finished || defenders.Count == 0) yield break;
            var nearest = defenders.OrderBy(d => (d.Position - breach).sqrMagnitude).First();
            Vector3 way = nearest.Position - breach;
            way.y = 0f;
            Vector3 spot = breach + way.normalized * Mathf.Min(4f, way.magnitude * .6f);
            spot = NavMesh.SamplePosition(spot, out var hit, 2f, NavMesh.AllAreas) ? hit.position + Vector3.up * .3f : breach;
            // One of them with a flashbang, close by the breach, throws it.
            string why;
            float away = (nearest.Position - breach).magnitude;
            if (away < 25f)
            {
                var near = attackers.Where(b => FreeToThrow(b) && (b.Position - breach).sqrMagnitude < 15f * 15f).OrderBy(b => (b.Position - breach).sqrMagnitude).Take(3).ToList();
                why = near.Count == 0 ? "none of them free to throw near it" : near.Any(b => FlashOn(b) != null) ? "none of them could aim one" : "none of them near it had one";
                foreach (var bot in near)
                {
                    var flash = FlashOn(bot);
                    if (flash == null) continue;
                    if (!SiegeGas.Aim(bot, spot, out var at, out var data) && !SiegeGas.Aim(bot, breach, out at, out data)) continue;
                    bool thrown = false;
                    yield return SiegeGas.Throw(bot, flash, data, at, ok => thrown = ok, isGas: false, what: "a flashbang through the breach");
                    if (thrown) { flashThisWave++; SiegePush.PushIn(at, 7f); yield break; }
                    why = "his throw didn't happen";
                    break;
                }
            }
            else why = $"the nearest of you {away:F0} m from it";
            Plugin.Log.LogInfo($"[siege] No flashbang thrown through the breach at {breach:F1}: {why}" + (hard ? "; it goes off anyway (a hard wave)." : "."));
            if (!hard || finished) yield break;
            flashes++;
            SiegeState.Set("flash", System.FormattableString.Invariant($"{flashes}|{spot.x:F2}|{spot.y:F2}|{spot.z:F2}"));
            Net.Broadcast();
            Plugin.Log.LogInfo($"[siege] A flashbang through the breach at {spot:F1}.");
        }

        // ---- smoke on the way in --------------------------------------------------------------------------------

        private int entrySmokes, entrySmokeWave = -1;

        // A smoke screen that creeps in (the user's call, 2026-12-13): the first just inside the breach, thrown from out
        // there (the top of the stairs, for the front door); once it's up, one of them who's come up into it throws the next
        // a few metres deeper toward you, and the rest come up behind; and so on until it's on you or they've no more
        // smoke. Never into gas, nor where it's smoky already (that one's passed over, the next goes beyond it).
        private IEnumerator SmokeEntry(Vector3 breach, int wave)
        {
            // Only while the ventilation's cut (the user, 2026-12-13): smoke and gas are that event's, not every breach's.
            if (!SiegeSmoke.Active) yield break;
            yield return new WaitForSeconds(3f);
            if (entrySmokeWave != wave) { entrySmokeWave = wave; entrySmokes = 0; }
            int most = Mathf.Min(SmokeScreenMost, 2 + wave);
            float deep = SmokeFirstIn;
            Vector3 from = breach;
            int missed = 0;
            while (!finished && SiegeState.Phase == SiegePhase.Fighting && SiegeSmoke.Active && entrySmokes < most && missed < 3)
            {
                var defenders = Defenders().Where(d => d != null && (d.Position - breach).sqrMagnitude < SmokeScreenReach * SmokeScreenReach).ToList();
                if (defenders.Count == 0) yield break;
                var nearest = defenders.OrderBy(d => (d.Position - breach).sqrMagnitude).First();
                if (!AlongTheWay(breach, nearest.Position, deep, out Vector3 spot, out float left)) yield break;
                // Up to you: this one's the last.
                bool last = left < SmokeStep;
                if (SiegeSmoke.In(spot) || SiegeGas.Near(spot, 0f))
                {
                    if (last) yield break;
                    deep += SmokeStep;
                    continue;
                }
                // Whoever's nearest the last smoke (or the breach, for the first): those come up into it.
                BotOwner thrower = null;
                ThrowWeap grenade = null;
                Vector3 at = spot;
                AIGreanageThrowData data = null;
                foreach (var bot in attackers.Where(b => FreeToSmoke(b) && (b.Position - from).sqrMagnitude < 18f * 18f).OrderBy(b => (b.Position - from).sqrMagnitude).Take(4))
                {
                    var smoke = SiegeSmoke.On(bot);
                    if (smoke == null || !SiegeGas.Aim(bot, spot, out at, out data)) continue;
                    thrower = bot;
                    grenade = smoke;
                    break;
                }
                if (thrower == null)
                {
                    missed++;
                    if (missed == 1) Plugin.Log.LogInfo($"[siege] Smoke screen: none of them by {from:F1} with smoke and a throw to {spot:F1} ({entrySmokes} thrown): {WhoCouldSmoke(from)}.");
                    yield return new WaitForSeconds(2f);
                    continue;
                }
                missed = 0;
                bool thrown = false;
                entrySmokes++;
                yield return SiegeGas.Throw(thrower, grenade, data, at, ok => thrown = ok, isGas: false, what: entrySmokes == 1 ? "smoke over the way in" : $"smoke {deep:F0} m in, the screen creeping toward you");
                if (!thrown) { entrySmokes--; missed++; yield return new WaitForSeconds(1.5f); continue; }
                SiegePush.PushIn(at, SmokeBuilds + 3f);
                if (last) yield break;
                from = at;
                deep = Flat(at - breach).magnitude + SmokeStep;
                // The cloud takes a few seconds to fill; then on from inside it.
                yield return new WaitForSeconds(SmokeBuilds);
            }
        }

        private const float SmokeFirstIn = 2.5f, SmokeStep = 4.5f, SmokeBuilds = 6f, SmokeScreenReach = 40f;

        // Free to throw a smoke for the screen: as for anything else, or one still held outside (up on the stairs, the very
        // one to throw it from the top: his hands are his own, and the throw's worked by the siege). Not one in a fight his
        // own AI has: it takes his hands back from the grenade. Three seconds after the breach, everyone near it was one or
        // the other, and the screen never started (2026-12-13).
        private bool FreeToSmoke(BotOwner b) => b != null && !b.IsDead && !Breachers.Contains(b) && !SiegeGas.Throwing(b)
            && b != thief && b != carrier && b != prisoner && !EmptyHanded(b) && (Waiting.Contains(b) || !InFight(b));

        // For the log: why nobody near there threw.
        private string WhoCouldSmoke(Vector3 from)
        {
            int near = 0, smoke = 0, free = 0, fighting = 0, busy = 0;
            foreach (var b in attackers)
            {
                if (b == null || b.IsDead || (b.Position - from).sqrMagnitude >= 18f * 18f) continue;
                near++;
                if (SiegeSmoke.On(b) == null) continue;
                smoke++;
                if (FreeToSmoke(b)) free++;
                else if (InFight(b)) fighting++;
                else busy++;
            }
            return $"{near} near, {smoke} with smoke, {free} free (no throw from where they are), {fighting} fighting, {busy} busy";
        }
        private const int SmokeScreenMost = 5;

        // This far along the walk from there toward here (a point on the floor), and how much further the walk goes.
        private static bool AlongTheWay(Vector3 from, Vector3 to, float far, out Vector3 point, out float left)
        {
            point = from;
            left = 0f;
            if (!NavMesh.SamplePosition(from, out var a, 2f, NavMesh.AllAreas) || !NavMesh.SamplePosition(to, out var b, 2f, NavMesh.AllAreas)) return false;
            var path = new NavMeshPath();
            if (!NavMesh.CalculatePath(a.position, b.position, NavMesh.AllAreas, path) || path.corners.Length < 2) return false;
            float walked = 0f, total = 0f;
            for (int i = 1; i < path.corners.Length; i++) total += Vector3.Distance(path.corners[i - 1], path.corners[i]);
            point = path.corners[path.corners.Length - 1];
            for (int i = 1; i < path.corners.Length; i++)
            {
                float leg = Vector3.Distance(path.corners[i - 1], path.corners[i]);
                if (walked + leg >= far)
                {
                    point = Vector3.Lerp(path.corners[i - 1], path.corners[i], (far - walked) / Mathf.Max(leg, .01f));
                    break;
                }
                walked += leg;
            }
            left = Mathf.Max(0f, total - far);
            return true;
        }

        // ---- clearing rooms ------------------------------------------------------------------------------------

        private int flashThisWave, flashWave = -1;

        // Holed up where none of them can see you, with one of them coming who has a flashbang: in it goes, and those near
        // it come in after it. A few a wave (more as the waves go on), never two in quick succession.
        private IEnumerator ClearRooms(int wave)
        {
            if (!Plugin.SmarterAttackers.Value) yield break;
            for (float until = Time.time + 30f; SiegeState.Phase != SiegePhase.Fighting && Time.time < until && !finished; ) yield return new WaitForSeconds(1f);
            int now = SiegeState.Wave;
            if (flashWave != wave) { flashWave = wave; flashThisWave = 0; }
            int most = 2 + Mathf.Min(4, wave);
            float next = Time.time + 6f;
            var hidden = new Dictionary<Player, float>();
            while (!finished && SiegeState.Wave == now && SiegeState.Phase == SiegePhase.Fighting && flashThisWave < most)
            {
                yield return new WaitForSeconds(1.5f);
                var live = Defenders();
                foreach (var d in live)
                {
                    if (d == null) continue;
                    if (attackers.Any(b => b != null && !b.IsDead && SawYouOf(b, d))) { hidden.Remove(d); continue; }
                    if (!hidden.ContainsKey(d)) hidden[d] = Time.time;
                }
                // Whoever's dead or gone since isn't holed up anywhere (a flashbang went to where one had died).
                foreach (var gone in hidden.Keys.Where(d => d == null || !live.Contains(d)).ToList()) hidden.Remove(gone);
                if (Time.time < next) continue;
                var holed = hidden.Where(h => Time.time - h.Value >= ClearAfter).OrderBy(h => h.Value).Select(h => h.Key).ToList();
                foreach (var d in holed)
                {
                    var bot = attackers.Where(b => FreeToThrow(b) && (b.Position - d.Position).sqrMagnitude > 4f * 4f && (b.Position - d.Position).sqrMagnitude < 18f * 18f)
                        .OrderBy(b => (b.Position - d.Position).sqrMagnitude).FirstOrDefault(b => FlashOn(b) != null);
                    if (bot == null) continue;
                    if (!SiegeGas.Aim(bot, d.Position, out var spot, out var data)) continue;
                    hidden[d] = Time.time;
                    next = Time.time + 12f;
                    bool thrown = false;
                    yield return SiegeGas.Throw(bot, FlashOn(bot), data, spot, ok => thrown = ok, isGas: false, what: "a flashbang into the room you're in");
                    if (thrown) { flashThisWave++; SiegePush.PushIn(spot, 7f); }
                    else next = Time.time + 4f;
                    break;
                }
            }
        }

        // Out of sight this long, they flash you out.
        private const float ClearAfter = 5f;

        // ---- smoke (the ventilation cut) ------------------------------------------------------------------------------

        // Smoke thrown this wave, and when the next may go.
        private int smokeThisWave, smokeWave = -1;
        private float nextSmoke;

        // With the ventilation cut, the one of them nearest you with a smoke grenade (they came with them, from the server)
        // throws it your way, now and then: a few a wave, never where it's smoky already. The game makes the smoke, as for
        // any smoke grenade, and every game sees it. Restoring the Vents stops it.
        private void SmokeIn(int wave)
        {
            if (!SiegeSmoke.Active || finished || Time.time < nextSmoke) return;
            if (smokeWave != wave) { smokeWave = wave; smokeThisWave = 0; }
            var defenders = Defenders().ToList();
            if (defenders.Count == 0 || smokeThisWave >= 2 + Mathf.Min(3, defenders.Count)) return;
            nextSmoke = Time.time + 5f;
            BotOwner thrower = null;
            ThrowWeap grenade = null;
            float nearest = float.MaxValue;
            int alive = 0, busy = 0, carrying = 0, far = 0, seeing = 0;
            foreach (var b in attackers)
            {
                if (b == null || b.IsDead) continue;
                alive++;
                var held = SiegeSmoke.On(b);
                if (held == null) continue;
                carrying++;
                // Those held waiting (at the top of the stairs, in the tunnel) throw too: from where they wait, so the smoke
                // starts on the stairs and comes on in as they do (the user, 2026-12-13). Before, they were busy and none went.
                if (Breachers.Contains(b) || SiegeGas.Throwing(b) || b == thief || b == carrier || b == prisoner || EmptyHanded(b)) { busy++; continue; }
                float d = defenders.Min(p => (p.Position - b.Position).sqrMagnitude);
                if (d > 45f * 45f) { far++; continue; }
                // From cover, as the gas goes: one in a fight with you has his own AI's gun in his hands, and never throws.
                // SAIN's fight takes his hands back as soon as he's handed the grenade: only one out of it throws.
                if (!Waiting.Contains(b) && (SiegePush.Sees(b) || InFight(b))) { seeing++; continue; }
                if (d >= nearest) continue;
                nearest = d;
                thrower = b;
                grenade = held;
            }
            if (thrower == null) { NoSmoke($"{alive} of them, {carrying} with smoke: {busy} busy, {far} over 45 m off, {seeing} in a fight"); return; }
            Player target = defenders.OrderBy(p => (p.Position - thrower.Position).sqrMagnitude).First();
            if (SiegeSmoke.In(target.Position)) return;
            if (!SmokeAim(thrower, target.Position, out var spot, out var data)) { NoSmoke($"no throw from {thrower.Position:F1} along the way to you"); return; }
            StartCoroutine(SmokeThrow(thrower, grenade, spot, data));
        }

        private float nextNoSmokeNote;

        private static bool InFight(BotOwner bot)
        {
            try { return bot.Brain?.ActiveLayerName()?.IndexOf("Combat", System.StringComparison.OrdinalIgnoreCase) >= 0; }
            catch (System.Exception) { return false; }
        }

        private void NoSmoke(string why)
        {
            if (Time.time < nextNoSmokeNote) return;
            nextNoSmokeNote = Time.time + 20f;
            Plugin.Log.LogInfo("[siege] No smoke thrown yet: " + why + ".");
        }

        // Smoke goes on the way in, not at your feet: along his walk to you, the furthest point he can get it to (a clear
        // throw, under the ceiling), as near you as it gets. Round a corner that's the corner, and they come on through it.
        private static bool SmokeAim(BotOwner bot, Vector3 at, out Vector3 spot, out AIGreanageThrowData data)
        {
            spot = at;
            data = null;
            if (!NavMesh.SamplePosition(at, out var there, 1.5f, NavMesh.AllAreas) || !NavMesh.SamplePosition(bot.Position, out var here, 1.5f, NavMesh.AllAreas)) return false;
            var path = new NavMeshPath();
            if (!NavMesh.CalculatePath(here.position, there.position, NavMesh.AllAreas, path) || path.corners.Length < 2) return false;
            // Points every 2 m along the walk, from your end back toward him; the first he can throw to is it.
            var points = new List<Vector3>();
            for (int i = path.corners.Length - 1; i > 0; i--)
            {
                Vector3 a = path.corners[i], b = path.corners[i - 1];
                float length = Vector3.Distance(a, b);
                for (float d = 0f; d < length; d += 2f) points.Add(Vector3.Lerp(a, b, d / Mathf.Max(length, .01f)));
            }
            int tried = 0;
            foreach (var p in points)
            {
                float far = Flat(p - bot.Position).magnitude;
                if (far > 22f) continue;
                if (far < 4f) break;
                if (++tried > 12) break;
                data = SiegeGas.Arc(bot, p + Vector3.up * .2f);
                if (data != null) { spot = p; return true; }
            }
            data = null;
            return false;
        }

        private IEnumerator SmokeThrow(BotOwner bot, ThrowWeap grenade, Vector3 spot, AIGreanageThrowData data)
        {
            smokeThisWave++;
            nextSmoke = Time.time + (TestAlways ? 8f : 15f);
            bool thrown = false;
            yield return SiegeGas.Throw(bot, grenade, data, spot, ok => thrown = ok, isGas: false);
            if (!thrown) { smokeThisWave--; nextSmoke = Time.time + 4f; }
        }

        // ---- gas (Manimal's CS Gas) -----------------------------------------------------------------------------------

        // Gas thrown this wave, and when the next may go: a wave gets a few, not a grenade every few seconds.
        private int gasThisWave, gasWave = -1;
        private float nextGas;

        private int GasAllowed(int wave)
        {
            if (wave < 0 || wave >= waves.Length) return 0;
            bool hard = waves[wave].Parts.Any(p => p.Count > 0 && p.Rung >= Rung.Raiders) || waves[wave].Boss != null;
            return 1 + wave / 2 + (hard ? 1 : 0);
        }

        // Whether this siege is one they brought gas to (rolled with the siege; their masks came with it from the server).
        private bool gasSiege;

        private bool MayGas(int wave)
        {
            // Gas only while the ventilation's cut, as smoke.
            if (!gasSiege || !Plugin.SmarterAttackers.Value || !SiegeGas.Installed || finished || !SiegeSmoke.Active) return false;
            if (gasWave != wave) { gasWave = wave; gasThisWave = 0; }
            return gasThisWave < GasAllowed(wave) && Time.time >= nextGas;
        }

        // As a door or wall goes, one of them with gas throws it in, after the flashbang, at the nearest of you.
        private void GasThrough(Vector3 breach, int wave)
        {
            if (MayGas(wave)) StartCoroutine(GasIn(breach, wave));
        }

        private IEnumerator GasIn(Vector3 breach, int wave)
        {
            yield return new WaitForSeconds(2.5f);
            if (!MayGas(wave)) yield break;
            var defenders = Defenders().Where(d => (d.Position - breach).sqrMagnitude < 18f * 18f).ToList();
            if (defenders.Count == 0) yield break;
            var target = defenders.OrderBy(d => (d.Position - breach).sqrMagnitude).First();
            // Already gassed there: no point in another.
            if (SiegeGas.In(target.Position + Vector3.up * 1.5f)) yield break;
            var thrower = attackers.Where(b => b != null && !b.IsDead && !Breachers.Contains(b) && !SiegeGas.Throwing(b) && (b.Position - breach).sqrMagnitude < 15f * 15f && SiegeGas.GasOn(b) != null)
                .OrderBy(b => (b.Position - breach).sqrMagnitude).FirstOrDefault();
            if (thrower == null) yield break;
            // Through the breach: the gas lands inside, as near whoever's there as he can get it.
            Vector3 inside = target.Position;
            if (!SiegeGas.Aim(thrower, inside, out var spot, out var data) && !SiegeGas.Aim(thrower, breach + (target.Position - breach).normalized * 3f, out spot, out data)) yield break;
            yield return GasThrow(thrower, spot, data, wave);
        }

        // Through a wave: anyone of you holed up where none of them can see, with one of them who has gas close enough to
        // throw it, gets it thrown at them, to bring them out or blind them for the rest coming on through it in masks.
        private IEnumerator GasHoldouts(int wave)
        {
            if (!gasSiege || !Plugin.SmarterAttackers.Value || !SiegeGas.Installed) yield break;
            for (float until = Time.time + 30f; SiegeState.Phase != SiegePhase.Fighting && Time.time < until && !finished; ) yield return new WaitForSeconds(1f);
            int now = SiegeState.Wave;
            nextGas = Mathf.Max(nextGas, Time.time + (TestAlways ? 5f : 15f));
            var hidden = new Dictionary<Player, float>();
            while (!finished && SiegeState.Wave == now && SiegeState.Phase == SiegePhase.Fighting)
            {
                yield return new WaitForSeconds(2f);
                if (!MayGas(wave)) continue;
                var gassers = attackers.Where(b => b != null && !b.IsDead && !Waiting.Contains(b) && !Breachers.Contains(b) && !SiegeGas.Throwing(b) && SiegeGas.GasOn(b) != null).ToList();
                var live = Defenders();
                foreach (var d in live)
                {
                    if (d == null) continue;
                    bool seen = attackers.Any(b => b != null && !b.IsDead && SawYouOf(b, d));
                    if (seen) { hidden.Remove(d); continue; }
                    if (!hidden.ContainsKey(d)) hidden[d] = Time.time;
                }
                // Whoever's dead or gone since isn't holed up anywhere, as for the flashbangs: gas went where one had died.
                foreach (var gone in hidden.Keys.Where(d => d == null || !live.Contains(d)).ToList()) hidden.Remove(gone);
                Player holed = hidden.Where(h => h.Key != null && Time.time - h.Value >= HoledUpAfter && !SiegeGas.In(h.Key.Position + Vector3.up * 1.5f))
                    .OrderBy(h => h.Value).Select(h => h.Key).FirstOrDefault();
                if (holed == null || gassers.Count == 0) continue;
                foreach (var bot in gassers.Where(b => (b.Position - holed.Position).sqrMagnitude < 22f * 22f).OrderBy(b => (b.Position - holed.Position).sqrMagnitude).Take(3))
                {
                    if (!SiegeGas.Aim(bot, holed.Position, out var spot, out var data)) continue;
                    hidden.Remove(holed);
                    yield return GasThrow(bot, spot, data, wave);
                    break;
                }
            }
        }

        // Out of sight this long, they're holed up.
        private const float HoledUpAfter = 8f;

        private static bool SawYouOf(BotOwner bot, Player you)
        {
            try
            {
                var goal = bot.Memory?.GoalEnemy;
                if (goal != null && goal.IsVisible && goal.Person?.ProfileId == you.ProfileId) return true;
            }
            catch (System.Exception) { }
            var head = bot.GetPlayer?.PlayerBones?.Head;
            Vector3 eye = head != null ? head.position : bot.Position + Vector3.up * 1.6f;
            Vector3 chest = you.Position + Vector3.up * 1.3f;
            return (chest - eye).sqrMagnitude < 40f * 40f && !Physics.Linecast(eye, chest, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore);
        }

        private IEnumerator GasThrow(BotOwner bot, Vector3 spot, AIGreanageThrowData data, int wave)
        {
            var gas = SiegeGas.GasOn(bot);
            if (gas == null) yield break;
            gasThisWave++;
            nextGas = Time.time + (TestAlways ? 8f : 20f);
            bool thrown = false;
            yield return SiegeGas.Throw(bot, gas, data, spot, ok => thrown = ok);
            if (!thrown) { gasThisWave--; nextGas = Time.time + 4f; yield break; }
            // Those in masks come on through it while you can't see; those without wait for it to clear.
            SiegePush.GasRush(spot, 14f);
            if (HideoutCopy.Unlocked(SiegeUnlocks.Detection)) SiegeMarkers.Breach(spot, Loc.K("marker.gas"));
        }

        // ---- a scout, and where they come in ---------------------------------------------------------------------

        // What their last scout saw: how many of your defences guard each way in. Null if none came back.
        private (int Front, int Second)? intel;

        // In a break, one of them looks down from the top of the stairs for a few seconds and goes back to tell the rest.
        // Nobody comes inside before the wave (a player's report: with the front door blown, the scout who came in to look
        // round ran down on them mid-break), so he's held there like the rest waiting. He can be seen from inside through a
        // blown front door, so shooting him doesn't end the break (a player's report: every break ended as he was shot, the
        // next wave straight in): with him dead they come in blind, and that's all.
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
            if (finished) yield break;
            // Too late to look: the wave's begun, so he comes in with it.
            if (SiegeState.Phase != SiegePhase.Intermission) { Tell(bot); StartCoroutine(RushIn(bot)); yield break; }
            Vector3 spot = ScoutSpot();
            Waiting.Add(bot);
            waitingAt[bot] = spot;
            lookingOut = bot;
            SiegeMoves.Put(bot, spot);
            Face(bot, StairSpot(AtTheDoorDistance) - spot);
            Plugin.Log.LogInfo($"[siege] A scout's looking down the stairs from {spot:F1}.");
            if (HideoutCopy.Unlocked(SiegeUnlocks.Detection)) SiegeMarkers.Breach(spot, Loc.K("marker.scout"));
            float watching = Time.time + ScoutLooks;
            while (Time.time < watching && bot != null && !bot.IsDead && !finished) yield return null;
            lookingOut = null;
            if (bot == null || bot.IsDead || finished)
            {
                intel = null;
                Waiting.Remove(bot);
                waitingAt.Remove(bot);
                heldAt.Remove(bot);
                Plugin.Log.LogInfo("[siege] The scout didn't come back: they come in blind.");
                yield break;
            }
            intel = (DefencesNear(SiegeBreach.Doorway - SiegeBreach.Outward * 2f), DefencesNear(SecondInside()));
            Plugin.Log.LogInfo($"[siege] The scout's back: {intel.Value.Front} defences at the front door, {intel.Value.Second} the other way.");
            // Let go with the rest if the wave began while he looked: then he's in it.
            if (!Waiting.Remove(bot)) yield break;
            waitingAt.Remove(bot);
            heldAt.Remove(bot);
            try { DropAttacker(bot); bot.LeaveData.RemoveFromMap(); }
            catch (System.Exception e) { Plugin.Log.LogWarning("[siege] The scout didn't leave: " + e.Message); }
        }

        private const float ScoutLooks = 6f;

        private bool scoutPending;
        private BotOwner scout;

        // The scout while he looks: shooting him doesn't bring the wave early (HoldBroken).
        private BotOwner lookingOut;

        // The free place to wait nearest the door: the top of the stairs, unless one of them's already there.
        private Vector3 ScoutSpot()
        {
            var taken = Waiting.Where(b => b != null && waitingAt.ContainsKey(b)).Select(b => waitingAt[b]).ToList();
            for (int i = 0; i < 20; i++)
            {
                Vector3 p = HoldingSpot(i);
                if (taken.All(t => (t - p).sqrMagnitude > .3f * .3f)) return p;
            }
            return HoldingSpot(0);
        }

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
            SiegeState.Announce(Loc.K("banner.twoSides"), 3f);
            return charge ? InnerFuse : 0f;
        }

        // ---- sabotage ----------------------------------------------------------------------------------------------

        // From the third wave, now and then one of them goes for the generator: get there and stay a few seconds, and the
        // breaker's tripped, lights and mounted gun out until someone resets it.
        private IEnumerator Saboteur(int wave)
        {
            if (!Plugin.SmarterAttackers.Value || wave < 2 || !TestAlways && !SiegeIntel.Saboteur(HideoutCopy.Seed ?? 0, wave)) yield break;
            // Your cameras, if you've some working: half the time he goes for one of those.
            var camera = SiegeCctv.Cameras.Where(c => c != null && c.gameObject.activeInHierarchy).OrderBy(_ => UnityEngine.Random.value).FirstOrDefault();
            if (camera != null && (UnityEngine.Random.value < .5f || !SiegeGenerator.Built || SiegeGenerator.Cut))
            {
                yield return new WaitForSeconds(3f);
                BotOwner wrecker = null;
                yield return Free(25f, null, b => wrecker = b);
                if (wrecker == null || finished) yield break;
                Vector3 under = NavMesh.SamplePosition(camera.position, out var floor, 3f, NavMesh.AllAreas) ? floor.position : camera.position;
                if (HideoutCopy.Unlocked(SiegeUnlocks.Detection)) SiegeMarkers.Breach(under, Loc.K("marker.saboteurCamera"));
                yield return RushTo(wrecker, under);
                if (wrecker == null || wrecker.IsDead || finished || (wrecker.Position - under).sqrMagnitude > 2.5f * 2.5f) yield break;
                yield return new WaitForSeconds(2f);
                if (wrecker == null || wrecker.IsDead || finished) yield break;
                SiegeCctv.Wrecked(camera);
                SiegeState.Notify(Loc.K("notice.cameraOut"), 3f);
                yield break;
            }
            if (!SiegeGenerator.Built || SiegeGenerator.Cut) yield break;
            var generator = Object.FindObjectsOfType<HideoutArea>().FirstOrDefault(a => a.AreaTemplate != null && a.AreaTemplate.Type == EAreaType.Generator);
            if (generator == null) yield break;
            yield return new WaitForSeconds(3f);
            BotOwner bot = null;
            yield return Free(25f, null, b => bot = b);
            if (bot == null || finished) yield break;
            Vector3 at = NavMesh.SamplePosition(generator.transform.position, out var hit, 3f, NavMesh.AllAreas) ? hit.position : generator.transform.position;
            Plugin.Log.LogInfo($"[siege] A {bot.Profile.Info.Settings.Role} is going for the generator at {at:F1}.");
            if (HideoutCopy.Unlocked(SiegeUnlocks.Detection)) SiegeMarkers.Breach(at, Loc.K("marker.saboteurGenerator"));
            // There, past whoever's in the way: he only fights if one of you is close.
            yield return RushTo(bot, at);
            if (bot == null || bot.IsDead || finished || (bot.Position - at).sqrMagnitude > 2.5f * 2.5f) yield break;
            float done = Time.time + 3f;
            while (Time.time < done && bot != null && !bot.IsDead && !finished) yield return null;
            if (bot == null || bot.IsDead || finished || SiegeGenerator.Cut || SiegeGenerator.Off) yield break;
            SiegeGenerator.Trip();
            GeneratorLost();
            SiegeState.Announce(Loc.K("banner.generatorSabotaged"), 3f);
            Net.Broadcast();
        }

        // One of them inside and free for a job (not waiting outside, not on his way in or at a charge, not a boss or guard),
        // looked for every second for up to `within` seconds: as a wave starts they're all still outside or rushing in, and
        // with a second way in the front lot hold back for its charge, so a single look then found nobody, every time.
        private IEnumerator Free(float within, System.Func<BotOwner, bool> also, System.Action<BotOwner> found)
        {
            for (float until = Time.time + within; !finished && Time.time < until; )
            {
                var bot = attackers.Where(b => b != null && !b.IsDead && !Waiting.Contains(b) && !Breachers.Contains(b) && !BossOrGuard(b.Profile.Info.Settings.Role)
                        && (also == null || also(b))).OrderBy(_ => UnityEngine.Random.value).FirstOrDefault();
                if (bot != null) { found(bot); yield break; }
                yield return new WaitForSeconds(1f);
            }
        }

        // ---- suppressing fire ----------------------------------------------------------------------------------------

        // A wave of Raiders and better: once they're in, a couple of those who can't see you hold where they are and fire
        // at where you are for a while, keeping your head down while the rest come on.
        private IEnumerator Suppression(int wave)
        {
            if (!Plugin.SmarterAttackers.Value || wave < 1 || !waves[wave].Parts.Any(p => p.Count > 0 && p.Rung >= Rung.Raiders)) yield break;
            yield return new WaitForSeconds(6f);
            // Looked for a while: at a wave's start they're still outside, or on their way in, and a moment later none of
            // those near the door may see the way to you yet. (Tried once, it gave up for the wave: in the 2026-12-05
            // benchmark nobody ever gave covering fire.)
            int wanted = SiegeState.Wave, tries = 0;
            bool anyNear = false;
            for (float until = Time.time + 30f; !finished && Time.time < until && SiegeState.Wave == wanted && SiegeState.Phase == SiegePhase.Fighting; )
            {
                var picked = attackers.Where(b => b != null && !b.IsDead && !Waiting.Contains(b) && !Breachers.Contains(b) && b != thief && b != carrier && b != prisoner
                        && !SiegeGas.Throwing(b) && !SiegePush.Suppressing(b) && !SiegePush.Sees(b) && (b.Position - SiegeBreach.Doorway).sqrMagnitude < 12f * 12f)
                    .OrderBy(_ => UnityEngine.Random.value).Take(3).ToList();
                var defenders = Defenders();
                if (picked.Count > 0 && defenders.Count > 0)
                {
                    anyNear = true;
                    tries++;
                    var target = defenders.OrderBy(d => (d.Position - picked[0].Position).sqrMagnitude).First();
                    // Each fires at what he can see of the way to you (the doorway or corner you're past), never into a wall.
                    int firing = 0;
                    foreach (var bot in picked)
                    {
                        if (firing >= 2) break;
                        var aim = SuppressAim(bot, target.Position);
                        if (aim == null) continue;
                        SiegePush.Suppress(bot, aim.Value, 8f);
                        firing++;
                    }
                    if (firing > 0)
                    {
                        SiegeState.Notify(Loc.K("notice.coveringFire"), 3f);
                        Plugin.Log.LogInfo($"[siege] {firing} of them are suppressing the way to {target.Position:F1}.");
                        yield break;
                    }
                }
                yield return new WaitForSeconds(2f);
            }
            if (!finished) Plugin.Log.LogInfo(anyNear ? $"[siege] No covering fire: none of them could see the way to you ({tries} looks)." : "[siege] No covering fire: none of them near the door out of your sight.");
        }

        // The furthest point he can see along his walk to you, at chest height: the doorway or corner you're past. Null if
        // that's right in front of him (a wall in his face) or nowhere near you.
        private static Vector3? SuppressAim(BotOwner bot, Vector3 at)
        {
            if (!NavMesh.SamplePosition(at, out var there, 1.5f, NavMesh.AllAreas) || !NavMesh.SamplePosition(bot.Position, out var here, 1.5f, NavMesh.AllAreas)) return null;
            var path = new NavMeshPath();
            if (!NavMesh.CalculatePath(here.position, there.position, NavMesh.AllAreas, path) || path.corners.Length < 2) return null;
            var head = bot.GetPlayer?.PlayerBones?.Head;
            Vector3 eye = head != null ? head.position : bot.Position + Vector3.up * 1.6f;
            int mask = LayersMaskController.HighPolyWithTerrainMask;
            Vector3? seen = null;
            for (int i = 1; i < path.corners.Length; i++)
            {
                Vector3 a = path.corners[i - 1], b = path.corners[i];
                float length = Vector3.Distance(a, b);
                bool blocked = false;
                for (float d = 0f; d <= length; d += 1f)
                {
                    Vector3 p = Vector3.Lerp(a, b, length > .01f ? d / length : 1f) + Vector3.up * 1.2f;
                    if (Physics.Linecast(eye, p, mask, QueryTriggerInteraction.Ignore)) { blocked = true; break; }
                    seen = p;
                }
                if (blocked) break;
            }
            if (seen == null || Flat(seen.Value - bot.Position).sqrMagnitude < 5f * 5f || (seen.Value - at).sqrMagnitude > 9f * 9f) return null;
            return seen;
        }

        /// <summary>A defence they blew is rebuilt: it's not broken after the siege.</summary>
        internal void Rebuilt(Vector3 at) => broke.RemoveAll(b => b.Kind == "defence" && (new Vector3(b.X, b.Y, b.Z) - at).sqrMagnitude < .6f * .6f);

        // ---- falling back --------------------------------------------------------------------------------------------

        // Once a wave's down to a few, sometimes the rest pull back up the stairs, and come again a little later with more.
        private const float RegroupChance = .35f, RegroupAfter = 12f;

        private bool Regroups(int wave) => Plugin.SmarterAttackers.Value && wave >= 1 && (TestAlways || UnityEngine.Random.value < RegroupChance);

        private void FallBack()
        {
            SiegeState.Announce(Loc.K("banner.fallingBack"), 3f);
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
            if (SiegeState.TryPoint(now.Split('|'), 1, out var at)) SiegeBreach.Flashbang(at);
        }
    }
}
