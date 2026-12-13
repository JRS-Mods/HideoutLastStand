using System.Collections;
using System.Collections.Generic;
using System.Linq;
using EFT;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace HideoutSiege
{
    /// <summary>
    /// The breaching charges they bring: so many a wave (the host's "Breaching charges a wave", 4 unless changed), the front
    /// door's among the first wave's. Out of them, with a shutter, a defence or a shut door in their way, they shoot it down
    /// instead: a couple of them stand off from it and fire into it until it gives (ShootDownSeconds of rounds going into it:
    /// only time they're actually firing counts, not standing there). That's kept
    /// for each one if they're stopped, so whoever's sent next carries on where they left off.
    /// </summary>
    internal sealed partial class SiegeDirector
    {
        private int chargesLeft, chargesWave = -1;

        private static int ChargesPerWave => Mathf.Clamp(Plugin.ChargesPerWave?.Value ?? 4, 1, 20);

        // A new wave, a new lot: once a wave, the first wave's from the front door on.
        private void WaveCharges(int wave)
        {
            if (wave == chargesWave) return;
            chargesWave = wave;
            chargesLeft = ChargesPerWave;
            SiegeState.Set("charges", chargesLeft.ToString());
            Plugin.Log.LogInfo($"[siege] Wave {wave + 1} brings {chargesLeft} breaching charges.");
        }

        private bool HaveCharge => chargesLeft > 0;

        // One goes on something: one fewer for the rest of the wave.
        private void TakeCharge(string what)
        {
            chargesLeft = Mathf.Max(0, chargesLeft - 1);
            SiegeState.Set("charges", chargesLeft.ToString());
            Plugin.Log.LogInfo($"[siege] A charge on {what}: {chargesLeft} left this wave.");
            if (chargesLeft == 0)
            {
                SiegeState.Notify(Loc.K("notice.lastCharge"), 3f);
                Net.Broadcast();
            }
        }

        // ---- shooting it down -----------------------------------------------------------------------------------------

        private const float ShootDownSeconds = 30f, ShootDownGivesUp = 80f, ShootFrom = 3.2f, AtTheSpot = 1.3f, ShootFromAnywhere = 10f;
        // The fire each one has taken so far, kept between tries.
        private readonly Dictionary<Object, float> shotFor = new Dictionary<Object, float>();

        /// <summary>
        /// Out of charges with this in the way: <paramref name="first"/> and another stand off from it on their side and
        /// fire into it until it gives. Either a defence (<paramref name="wall"/>) or a shut door (<paramref name="door"/>, its
        /// middle <paramref name="centre"/>); <paramref name="side"/> is a point on the side they're on.
        /// </summary>
        private IEnumerator ShootDown(Transform wall, EFT.Interactive.Door door, Vector3 centre, Vector3 side, BotOwner first)
        {
            breachInProgress = true;
            Object key = wall != null ? wall : (Object)door;
            Vector3 aim;
            Vector3 way;
            string kindKey;
            if (wall != null)
            {
                var (_, charge, outward) = SiegeDecor.ChargeOn(wall, side);
                aim = charge + Vector3.up * .3f;
                way = outward;
                kindKey = SiegeDecor.KindKey(wall);
            }
            else
            {
                aim = centre;
                way = Flat(side - centre);
                way = way.sqrMagnitude > .01f ? way.normalized : Vector3.forward;
                kindKey = "kind.door";
            }
            Vector3 across = Vector3.Cross(Vector3.up, way).normalized;

            // Him, and the nearest other who's free and can't see any of you.
            var shooters = new List<BotOwner>();
            if (first != null && !first.IsDead) shooters.Add(first);
            var other = attackers.Where(b => b != null && !b.IsDead && b != first && !Waiting.Contains(b) && !Breachers.Contains(b)
                    && b != thief && b != carrier && b != prisoner && !SiegePush.Sees(b, false) && (b.Position - centre).sqrMagnitude < 25f * 25f)
                .OrderBy(b => (b.Position - centre).sqrMagnitude).FirstOrDefault();
            if (other != null) shooters.Add(other);
            if (shooters.Count == 0) { breachInProgress = false; yield break; }

            // Where each stands: off it on their side, a little apart.
            var spots = new Dictionary<BotOwner, Vector3>();
            for (int i = 0; i < shooters.Count; i++)
            {
                Vector3 want = (wall != null ? Flat(wall.position) + Vector3.up * aim.y : centre) + way * ShootFrom + across * (i == 0 ? -.6f : .6f);
                spots[shooters[i]] = NavMesh.SamplePosition(want, out var hit, 1.8f, NavMesh.AllAreas) ? hit.position : shooters[i].Position;
                Breachers.Add(shooters[i]);
                SiegePush.Order(shooters[i], spots[shooters[i]]);
            }
            SiegePush.Rally = BackFrom(spots[shooters[0]], way, 2.5f);
            var walks = shooters.ToDictionary(b => b, b => new Approach(b, spots[b]));
            shotFor.TryGetValue(key, out float done);
            SiegeState.Announce(Loc.K("banner.shootingThrough", Loc.K(kindKey)), 3f);
            SiegeMarkers.Breach(aim, Loc.K("marker.shootingThrough"));
            Net.Broadcast();
            Plugin.Log.LogInfo($"[siege] Out of charges: {shooters.Count} of them are shooting through your {Loc.T(kindKey)} at {centre:F1} ({done:F0} of {ShootDownSeconds:F0} s so far).");

            bool gone = false;
            float giveUp = Time.time + ShootDownGivesUp, nextRoute = 0f, nextAim = 0f, nextNote = Time.time + 10f;
            while (!finished && Time.time < giveUp && StillInTheWay(wall, door))
            {
                // Down, or one of you in sight, or shooting at him (he fights you instead): off the job.
                for (int i = shooters.Count - 1; i >= 0; i--)
                {
                    var b = shooters[i];
                    // Only a clear line to one of you counts: the game's own sight sees you through the shutter they're
                    // shooting at, and they'd stand there trying to shoot you through it.
                    if (b != null && !b.IsDead && b.GetPlayer != null && !SiegePush.Distracted(b, false, wall, way)) continue;
                    OffTheShooting(b, aim);
                    shooters.RemoveAt(i);
                }
                if (shooters.Count == 0) break;
                bool route = Time.time >= nextRoute, reaim = Time.time >= nextAim;
                if (route) nextRoute = Time.time + 1f;
                if (reaim) nextAim = Time.time + 2.5f;
                bool firing = false, atIt = false;
                foreach (var b in shooters)
                {
                    Vector3 spot = spots[b];
                    if (Flat(b.Position - spot).sqrMagnitude > AtTheSpot * AtTheSpot && !SiegePush.Suppressing(b))
                    {
                        // Can't get to his spot, or not yet: if it's near and nothing but it is between him and it, he
                        // fires from where he is. Stuck on the way (getting no nearer), the same.
                        bool stuck = walks.TryGetValue(b, out var walk) && walk.Stalled();
                        if ((route || stuck) && (b.Position - aim).sqrMagnitude < ShootFromAnywhere * ShootFromAnywhere && ClearShot(b, aim, wall, door))
                        {
                            spots[b] = b.Position;
                            SiegePush.Order(b, b.Position);
                        }
                        else
                        {
                            if (route) SiegePush.Route(b, spot);
                            b.Mover.SetTargetMoveSpeed(1f);
                            b.Steering.LookToMovingDirection();
                            continue;
                        }
                    }
                    // Aimed afresh now and then: each burst drifts it a little.
                    atIt = true;
                    if (reaim || !SiegePush.Suppressing(b)) SiegePush.Suppress(b, aim + new Vector3(Random.Range(-.25f, .25f), Random.Range(-.3f, .3f), Random.Range(-.25f, .25f)), 3.5f, true);
                    // Only rounds actually going off count (a burst, or one in the last second and a half): standing there
                    // with the gun up, reloading, or a gun that won't fire, it doesn't give.
                    if (SiegePush.FiredLately(b, 1.5f)) firing = true;
                }
                // At it but not a round going off: SAIN's fighting can have his gun (the siege's own layer, which does the
                // firing, isn't the one running him), and it stood at 0 of 30 s for good (a player's report: three minutes at
                // a shutter). As fast all the same: at half speed a shutter took a minute (2026-12-13).
                if (firing || atIt)
                {
                    done += Time.deltaTime;
                    // Getting somewhere: not given up on while they're at it.
                    giveUp = Mathf.Max(giveUp, Time.time + 20f);
                }
                shotFor[key] = done;
                if (Time.time >= nextNote)
                {
                    nextNote = Time.time + 10f;
                    Plugin.Log.LogInfo($"[siege] Shooting through it: {done:F0} of {ShootDownSeconds:F0} s.");
                }
                if (done >= ShootDownSeconds)
                {
                    GaveWay(wall, door, centre, kindKey);
                    shotFor.Remove(key);
                    gone = true;
                    break;
                }
                yield return null;
            }
            foreach (var b in shooters) OffTheShooting(b, aim);
            breachInProgress = false;
            SiegePush.Rally = null;
            if (!gone)
            {
                nextBreach = Time.time + BreachAgainAfter;
                if (!finished) Plugin.Log.LogInfo($"[siege] Stopped shooting through it at {done:F0} of {ShootDownSeconds:F0} s: whoever's sent next carries on.");
            }
        }

        // From his eyes to the aim, the first thing hit is what they're shooting down (or nothing at all).
        private static bool ClearShot(BotOwner bot, Vector3 aim, Transform wall, EFT.Interactive.Door door)
        {
            var head = bot.GetPlayer?.PlayerBones?.Head;
            Vector3 eye = head != null ? head.position : bot.Position + Vector3.up * 1.5f;
            if (!Physics.Linecast(eye, aim, out var hit, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore)) return true;
            Transform target = wall != null ? wall : door != null ? door.transform : null;
            if (target != null && hit.transform != null && hit.transform.IsChildOf(target)) return true;
            // An open door's leaf in the doorway, right in front of it: he fires through the doorway all the same.
            return hit.collider != null && hit.collider.GetComponentInParent<EFT.Interactive.Door>() != null && (hit.point - aim).sqrMagnitude < 2.5f * 2.5f;
        }

        private static bool StillInTheWay(Transform wall, EFT.Interactive.Door door)
        {
            if (wall != null) return wall.gameObject.activeInHierarchy && !SiegeShutters.IsOpen(wall);
            return door != null && SiegeBreach.IsShut(door) && SiegeBreach.InnerDoors().Any(d => d.Door == door);
        }

        private void OffTheShooting(BotOwner bot, Vector3 aim)
        {
            if (bot == null) return;
            SiegePush.Suppress(bot, aim, 0f);
            Breachers.Remove(bot);
            SiegePush.Release(bot);
            if (!bot.IsDead) Tell(bot);
        }

        // It's given way under their fire: gone in every game, with no blast.
        private void GaveWay(Transform wall, EFT.Interactive.Door door, Vector3 centre, string kindKey)
        {
            SiegeState.Announce(Loc.K("banner.shotThrough", Loc.K(kindKey)), 3f);
            if (wall != null)
            {
                Vector3 at = wall.position;
                string kind = SiegeDecor.Kind(wall);
                if (SiegeShutters.IsShutter(wall)) SiegeShutters.GiveWay(wall);
                else
                {
                    SiegeGiveWay.Add('w', at);
                    SiegeDecor.Blow(wall);
                    SiegePush.NotShutOut();
                }
                SiegeState.Set("defencesLost", (++defencesLost).ToString());
                Broke("defence", kind, at, SiegeDecor.IdOf(wall));
                Plugin.Log.LogInfo($"[siege] Your {kind} at {at:F1} has been shot through.");
            }
            else
            {
                SiegeGiveWay.Add('d', centre);
                SiegeBreach.GiveWay(centre);
                SiegeState.Set("doorsBlown", (++doorsBlown).ToString());
                Plugin.Log.LogInfo($"[siege] {door?.name} at {centre:F1} has been shot through.");
            }
            Net.Broadcast();
        }
    }

    /// <summary>
    /// What's been shot down (SiegeDirector.ShootDown), in every game: the host lists each ("gaveWay" = kind|x|y|z;...,
    /// w a defence, d a door), and every other game takes it away as it hears of it. Shutters go by their own count (SiegeShutters).
    /// </summary>
    internal static class SiegeGiveWay
    {
        private static readonly List<string> said = new List<string>();
        private static int done;

        /// <summary>On the host: this has gone (it's taken away there by the caller).</summary>
        internal static void Add(char kind, Vector3 at)
        {
            said.Add(System.FormattableString.Invariant($"{kind}|{at.x:F2}|{at.y:F2}|{at.z:F2}"));
            done = said.Count;
            SiegeState.Set("gaveWay", string.Join(";", said));
        }

        internal static void Update()
        {
            if (!SiegeLauncher.InSiege) { said.Clear(); done = 0; return; }
            if (!Net.IsClient) return;
            string now = SiegeState.Get("gaveWay");
            if (now.Length == 0) return;
            var parts = now.Split(';');
            for (int i = done; i < parts.Length; i++)
            {
                var bits = parts[i].Split('|');
                if (bits.Length < 4 || !SiegeState.TryPoint(bits, 1, out var at)) continue;
                if (bits[0] == "d") SiegeBreach.GiveWay(at);
                else
                {
                    var wall = SiegeDecor.Standing().Where(b => (b.position - at).sqrMagnitude < .5f * .5f).OrderBy(b => (b.position - at).sqrMagnitude).FirstOrDefault();
                    if (wall != null) { SiegeDecor.Blow(wall); SiegePush.NotShutOut(); }
                }
            }
            done = parts.Length;
        }
    }
}
