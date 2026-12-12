using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.HealthSystem;
using EFT.Interactive;
using UnityEngine;
using UnityEngine.AI;

namespace HideoutSiege
{
    /// <summary>
    /// Your PIT Fireteams teammates in a siege. Left to PIT they follow you about or wander (it's made for raids), and stop
    /// at a shut door for good: the siege's floor has none of the links the game's bots open doors by. So with nobody to
    /// fight, each takes a post covering the way in (the front door; the last of three or more, the tunnel's room once it's
    /// dug) and holds it, watching the door. As soon as one has an enemy or is shot at, PIT's and SAIN's fighting takes
    /// over; when it's quiet again, back to the post. A shut door in a teammate's way (by this or by PIT) is opened.
    /// Run by the siege's BigBrain layer (HideoutSiege.Brains), on the host.
    /// </summary>
    public static class SiegeGuard
    {
        private const float AtPost = .9f;
        private const int All = NavMesh.AllAreas;

        private sealed class Mind
        {
            public bool Pit, SaidNoMeds;
            public float CheckedAt = -10f, NextOrder, NextDoorLook, NextTreat;
            public Vector3 Sent;
        }

        private static GameWorld builtFor;
        private static readonly List<(Vector3 Stand, Vector3 Watch)> posts = new List<(Vector3, Vector3)>();
        private static (Vector3 Stand, Vector3 Watch)? tunnelPost;
        private static bool tunnelLooked;
        private static readonly Dictionary<BotOwner, Mind> minds = new Dictionary<BotOwner, Mind>();
        private static readonly List<BotOwner> team = new List<BotOwner>();
        private static int teamFrame = -1;
        private static float nextDoors;
        private static readonly List<(Door Door, Vector3 Centre)> doors = new List<(Door, Vector3)>();

        /// <summary>Whether this bot's a teammate who should be at his post now, and where it is and what he watches.</summary>
        public static bool Wants(BotOwner bot, out Vector3 post, out Vector3 watch)
        {
            post = watch = default;
            if (bot == null || bot.IsDead || Plugin.TeammatesHold == null || !Plugin.TeammatesHold.Value || Net.IsClient || !SiegeLauncher.InSiege) return false;
            if (!Teammate(bot)) return false;
            // Fighting: PIT's and SAIN's. Not for one of them waiting up the stairs, who's held and can't fight back: with the
            // front door blown, teammates saw them from inside and ran up the stairs after them, and as one was hit the next
            // wave came at once (a player's report: no break at all). They stay at their posts till the wave comes.
            var memory = bot.Memory;
            if (memory == null || memory.IsUnderFire) return false;
            if (memory.GoalEnemy != null && !HeldOutside(memory.GoalEnemy.Person)) return false;
            return PostOf(bot, out post, out watch);
        }

        private static bool HeldOutside(IPlayer enemy)
        {
            var bot = (enemy as Player)?.AIData?.BotOwner;
            return bot != null && SiegeDirector.Waiting.Contains(bot) && !SiegeDirector.Breachers.Contains(bot);
        }

        /// <summary>Under the siege's layer: to his post, or at it, still and watching the way in.</summary>
        public static void Hold(BotOwner bot)
        {
            if (!Wants(bot, out var post, out var watch)) return;
            var mind = minds[bot];
            // Hurt: he treats himself where he is first, then goes to his post. This layer sits above PIT's and SAIN's,
            // and their healing runs in their own layers, so left to them he never healed between fights and bled out.
            if (Treat(bot, mind)) return;
            Vector3 at = bot.Position;
            float off = Flat(at - post).magnitude;
            bot.Sprint(false);
            if (off <= AtPost)
            {
                bot.Mover.Stop();
                bot.Steering.LookToPoint(watch);
                return;
            }
            if (Time.time >= mind.NextOrder || (post - mind.Sent).sqrMagnitude > .25f)
            {
                mind.NextOrder = Time.time + 1.5f;
                mind.Sent = post;
                var route = new NavMeshPath();
                if (NavMesh.SamplePosition(at, out var from, 1.5f, All) && NavMesh.CalculatePath(from.position, post, All, route) && route.corners.Length >= 2)
                    bot.GoToByWay(route.corners, .3f);
            }
            bot.Mover.SetTargetMoveSpeed(off > 6f ? 1f : .7f);
            bot.Steering.LookToMovingDirection();
            Doors(bot);
        }

        /// <summary>
        /// Until the front door's down: a teammate on the stairs side of it is put inside, at his post. PIT starts them where
        /// the raid starts you, which can be out on the stairs among the attackers waiting there (who are held, and can't
        /// fight back): they went for the one with the charge, and the breach never came.
        /// </summary>
        internal static void KeepInside()
        {
            if (Net.IsClient) return;
            foreach (var player in SiegeDirector.Teammates().ToList())
            {
                var bot = player.AIData?.BotOwner;
                if (bot == null || bot.IsDead || bot.GetPlayer == null) continue;
                if (!OutFront(player.Position)) continue;
                Vector3 spot;
                if (Teammate(bot) && PostOf(bot, out var post, out _)) spot = post;
                else if (NavMesh.SamplePosition(SiegeBreach.Doorway - SiegeBreach.Outward * 5f, out var hit, 3f, All)) spot = hit.position;
                else continue;
                bot.Mover?.Stop();
                SiegeMoves.Put(bot, spot);
                Plugin.Log.LogInfo($"[siege] Your teammate {bot.Profile?.Nickname} was outside the front door at {player.Position:F1} before the breach: put inside at {spot:F1}.");
            }
        }

        // Out past the front door: the stairs and up them. Past its line alone isn't enough: that line runs on through Hideout
        // Extensions' West hall and South wing, which are inside. The stairs keep within a few metres of the way out of the door,
        // and climb.
        private static bool OutFront(Vector3 at)
        {
            Vector3 from = at - SiegeBreach.Doorway, outward = SiegeBreach.Outward.normalized, across = Vector3.Cross(Vector3.up, outward).normalized;
            if (Vector3.Dot(from, outward) < .3f) return false;
            return Mathf.Abs(Vector3.Dot(from, across)) < 6f || from.y > 1.2f;
        }

        // Bleeding, a damaged part (the game's own measure, its bots' PART_PERCENT_TO_HEAL), or a broken limb: the game's own
        // first aid and surgery on himself, with his own meds, standing still till it's done. Whether he's at it.
        private static bool Treat(BotOwner bot, Mind mind)
        {
            var meds = bot.Medecine;
            if (meds?.FirstAid == null || meds.SurgicalKit == null) return false;
            try
            {
                if (meds.Using || meds.FirstAid.Using || meds.SurgicalKit.Using)
                {
                    bot.Mover.Stop();
                    return true;
                }
                if (Time.time < mind.NextTreat) return false;
                mind.NextTreat = Time.time + 1f;
                var aid = meds.FirstAid;
                if (aid.ShallStartUse())
                {
                    bot.Mover.Stop();
                    bot.Sprint(false);
                    aid.TryApplyToCurrentPart();
                    if (aid.Using)
                    {
                        Plugin.Log.LogInfo($"[siege] Your teammate {bot.Profile?.Nickname} is treating himself ({(aid.IsBleeding ? "bleeding" : "hurt")}, {aid.CurUsingMeds?.ShortName.Localized()}).");
                        return true;
                    }
                }
                var kit = meds.SurgicalKit;
                if (kit.ShallStartUse())
                {
                    bot.Mover.Stop();
                    bot.Sprint(false);
                    kit.ApplyToCurrentPart();
                    if (kit.Using)
                    {
                        Plugin.Log.LogInfo($"[siege] Your teammate {bot.Profile?.Nickname} is patching up a limb ({kit.CurUsingMeds?.ShortName.Localized()}).");
                        return true;
                    }
                }
                // Hurt with nothing to use: said once, so a teammate who keeps bleeding is explained.
                if (!mind.SaidNoMeds && !aid.HaveSmth2Use && Hurt(bot))
                {
                    mind.SaidNoMeds = true;
                    Plugin.Log.LogInfo($"[siege] Your teammate {bot.Profile?.Nickname} is hurt and carries no meds he can use.");
                }
            }
            catch (System.Exception e)
            {
                if (!mind.SaidNoMeds) Plugin.Log.LogWarning($"[siege] A teammate couldn't treat himself: {e.Message}");
                mind.SaidNoMeds = true;
            }
            return false;
        }

        private static bool Hurt(BotOwner bot)
        {
            var health = bot.GetPlayer?.HealthController;
            if (health == null) return false;
            if (health.FindExistingEffect<IHeavyBleeding>() != null || health.FindExistingEffect<ILightBleeding>() != null) return true;
            foreach (EBodyPart part in new[] { EBodyPart.Head, EBodyPart.Chest, EBodyPart.Stomach, EBodyPart.LeftArm, EBodyPart.RightArm, EBodyPart.LeftLeg, EBodyPart.RightLeg })
                if (health.GetBodyPartHealth(part).Normalized < .6f) return true;
            return false;
        }

        /// <summary>Every frame for every bot (throttled): a teammate whose way goes through a shut door just ahead opens it.</summary>
        internal static void Doors(BotOwner bot)
        {
            if (bot == null || Net.IsClient || !SiegeLauncher.InSiege || !Teammate(bot)) return;
            var mind = minds[bot];
            if (Time.time < mind.NextDoorLook) return;
            mind.NextDoorLook = Time.time + .4f;
            var mover = bot.Mover;
            if (mover == null || !mover.HasPathAndNoComplete) return;
            Vector3 at = bot.Position, corner = mover.CurrentCornerPoint;
            Vector3 way = Flat(corner - at);
            if (way.sqrMagnitude < .01f) return;
            FindDoors();
            foreach (var (door, centre) in doors)
            {
                if (door == null || door.DoorState != EDoorState.Shut || !door.gameObject.activeInHierarchy) continue;
                Vector3 to = Flat(centre - at);
                if (to.sqrMagnitude > 1.5f * 1.5f || Mathf.Abs(centre.y - at.y) > 2f || Vector3.Dot(to, way) <= 0f) continue;
                if (SiegeShutters.ShutterDown(door)) continue;
                // As a bot opens one (BotDoorOpener does this): his own hands on it, so it's done as a player does in a raid, and
                // goes to everyone. Door.Interact alone threw in a raid (it wants the player doing it).
                try
                {
                    var player = bot.GetPlayer;
                    if (player?.CurrentManagedState != null) player.CurrentManagedState.StartDoorInteraction(door, new InteractionResult(EInteractionType.Open), null);
                    else door.Interact(new InteractionResult(EInteractionType.Open));
                }
                catch (System.Exception e) { Plugin.Log.LogWarning("[siege] A teammate couldn't open a door: " + e); continue; }
                mind.NextDoorLook = Time.time + 2f;
                Plugin.Log.LogInfo($"[siege] A teammate opened the door at {centre:F1} on his way.");
                return;
            }
        }

        // One of PIT's teammates (asked again every couple of seconds until he is: PIT counts him once he's started).
        private static bool Teammate(BotOwner bot)
        {
            var world = Singleton<GameWorld>.Instance;
            if (world != builtFor) Reset(world);
            if (!minds.TryGetValue(bot, out var mind)) minds[bot] = mind = new Mind();
            if (!mind.Pit && Time.time - mind.CheckedAt > 2f)
            {
                mind.CheckedAt = Time.time;
                mind.Pit = SiegeCompat.PitFollower(bot.GetPlayer);
            }
            return mind.Pit;
        }

        private static void Reset(GameWorld world)
        {
            builtFor = world;
            minds.Clear();
            posts.Clear();
            team.Clear();
            doors.Clear();
            tunnelPost = null;
            tunnelLooked = false;
            nextDoors = 0f;
            teamFrame = -1;
            try { BuildPosts(); }
            catch (System.Exception e) { Plugin.Log.LogWarning("[siege] Couldn't find posts for your teammates: " + e.Message); }
        }

        // His post: the teammates in a fixed order, a post each (the last of three or more takes the tunnel once it's dug).
        private static bool PostOf(BotOwner bot, out Vector3 post, out Vector3 watch)
        {
            post = watch = default;
            if (posts.Count == 0) return false;
            if (teamFrame != Time.frameCount)
            {
                teamFrame = Time.frameCount;
                team.Clear();
                team.AddRange(minds.Where(m => m.Value.Pit && m.Key != null && !m.Key.IsDead).Select(m => m.Key).OrderBy(b => b.ProfileId));
                if (!tunnelLooked && SiegeEntries.TunnelUsable) LookAtTunnel();
            }
            int i = team.IndexOf(bot);
            if (i < 0) return false;
            if (tunnelPost.HasValue && team.Count >= 3 && i == team.Count - 1) (post, watch) = tunnelPost.Value;
            else (post, watch) = posts[i % posts.Count];
            return true;
        }

        // Places in the main room a few metres back from the front door, spread across it, on the floor they walk, reached
        // from the main room, and in sight of the doorway.
        private static void BuildPosts()
        {
            Vector3 door = SiegeBreach.Doorway, inward = -SiegeBreach.Outward.normalized, side = Vector3.Cross(Vector3.up, inward).normalized;
            if (!NavMesh.SamplePosition(door + inward * 3f, out var main, 2f, All)) return;
            Vector3 mouth = door + inward * .6f + Vector3.up * 1.2f;
            foreach (float back in new[] { 5f, 6.5f, 8f, 9.5f })
                foreach (float across in new[] { 0f, -1.6f, 1.6f, -3.2f, 3.2f, -4.8f, 4.8f })
                {
                    if (posts.Count >= 6) break;
                    if (!Spot(door + inward * back + side * across, main.position, mouth, door.y, out var stand)) continue;
                    if (posts.Any(p => Flat(p.Stand - stand).sqrMagnitude < 1.5f * 1.5f)) continue;
                    posts.Add((stand, mouth - Vector3.up * .1f));
                }
            Plugin.Log.LogInfo($"[siege] Your teammates have {posts.Count} posts covering the front door.");
        }

        private static void LookAtTunnel()
        {
            tunnelLooked = true;
            Vector3 hole = SiegeEntries.TunnelHole, into = -SiegeEntries.TunnelOut.normalized, side = Vector3.Cross(Vector3.up, into).normalized;
            if (!NavMesh.SamplePosition(SiegeEntries.TunnelInside, out var room, 2f, All)) return;
            Vector3 mouth = hole + into * .6f + Vector3.up * 1.2f;
            foreach (float back in new[] { 4.5f, 6f, 3.5f })
                foreach (float across in new[] { 0f, -1.5f, 1.5f })
                    if (Spot(hole + into * back + side * across, room.position, mouth, hole.y, out var stand))
                    {
                        tunnelPost = (stand, mouth - Vector3.up * .1f);
                        Plugin.Log.LogInfo($"[siege] One of your teammates (with three or more) watches the tunnel's wall from {stand:F1}.");
                        return;
                    }
        }

        private static bool Spot(Vector3 wanted, Vector3 from, Vector3 mouth, float floorY, out Vector3 stand)
        {
            stand = default;
            if (!NavMesh.SamplePosition(wanted, out var hit, .7f, All) || Mathf.Abs(hit.position.y - floorY) > 1f) return false;
            int sight = LayersMaskController.HighPolyWithTerrainMask | EFTHardSettings.Instance.MOVEMENT_MASK;
            if (Physics.Linecast(hit.position + Vector3.up * 1.5f, mouth, sight, QueryTriggerInteraction.Ignore)) return false;
            var route = new NavMeshPath();
            if (!NavMesh.CalculatePath(from, hit.position, All, route) || route.status != NavMeshPathStatus.PathComplete) return false;
            stand = hit.position;
            return true;
        }

        private static void FindDoors()
        {
            if (Time.time < nextDoors) return;
            nextDoors = Time.time + 10f;
            doors.Clear();
            // Not the front door: that's the attackers' to deal with, and nobody goes out of it.
            doors.AddRange(SiegeBreach.InnerDoors());
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
    }
}
