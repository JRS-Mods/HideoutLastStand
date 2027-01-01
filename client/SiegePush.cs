using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx.Unity.IL2CPP;
using EFT;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>
    /// Gets attackers to the defenders. A bot's own AI (the game's or SAIN's) holds cover while it knows where you are but
    /// can't see you, so on its own a wave would wait at the stairs while you sat behind a door. Where BigBrain is installed
    /// (SAIN needs it), the siege adds a layer above the others that, for an attacker that hasn't seen any of you for a few
    /// seconds, walks it toward the nearest of you, and carries out the jobs the siege gives it (breaching a door, coming
    /// through the tunnel). As soon as one of you is in sight, its own AI fights. Without BigBrain, nothing here runs.
    /// </summary>
    internal static class SiegePush
    {
        private const string BigBrainId = "xyz.drakia.bigbrain", LinkFile = "HideoutSiege.Brains.dll", LinkType = "HideoutSiege.Brains.SiegeBrains";
        // Lost sight this long ago: go looking. Closer than Near they're as good as there (a door between is the breachers' job).
        private const float PushAfter = 3f, Near = 3f, Sight = 50f, LookEvery = .4f, SprintFrom = 10f, Arrived = .45f, Stacked = 3f;

        private sealed class Track
        {
            public float LastSeen = -100f, NextLook, StillSince = -1f, NextNote, NextRescue, NextHop, CutUntil;
            // Seeing you; going for you (not a rally point); and, from its last walk toward you, cut off from you.
            public bool Seeing, ToYou, Cut;
            public Vector3 WasAt, NextCorner;
        }

        private static readonly Dictionary<BotOwner, Track> tracks = new Dictionary<BotOwner, Track>();
        private static readonly UnityEngine.AI.NavMeshPath route = new UnityEngine.AI.NavMeshPath();
        private static readonly Dictionary<BotOwner, Vector3> orders = new Dictionary<BotOwner, Vector3>();

        /// <summary>Where a door's being breached: the rest gather by it rather than at whatever wall's nearest you.</summary>
        internal static Vector3? Rally;

        // Your defences have them shut out: no walk gets to you, so one "toward you" ends at whatever wall's nearest, maybe a
        // dead end in another room. Until they're through, they gather in front of the defence in the way instead, where
        // they can fight you over it, and one of them can blow it.
        private static Vector3? shutOutAt;
        private static float shutOutUntil;

        internal static void ShutOut(Vector3 at)
        {
            shutOutAt = at;
            shutOutUntil = Time.time + 20f;
        }

        /// <summary>The defence in the way has gone: back to coming for you.</summary>
        internal static void NotShutOut() => shutOutAt = null;

        /// <summary>True once the layer's in: the director then leaves the walking to it.</summary>
        internal static bool Active { get; private set; }

        internal static void Load()
        {
            if (!IL2CPPChainloader.Instance.Plugins.ContainsKey(BigBrainId)) return;
            try
            {
                string path = Path.Combine(Plugin.Folder, LinkFile);
                if (!File.Exists(path)) { Plugin.Log.LogWarning($"BigBrain is installed but {LinkFile} isn't: attackers may wait for you instead of coming in."); return; }
                Assembly.LoadFrom(path).GetType(LinkType, true).GetMethod("Register", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);
                Active = true;
                Plugin.Log.LogInfo("BigBrain found: attackers come looking for you whatever AI they run.");
            }
            catch (Exception e) { Plugin.Log.LogError("The siege's AI layer couldn't be added: " + e); }
        }

        // Suppressing: held where he is, aimed at where you are (or at what's in the way), firing bursts, until then.
        private sealed class Hold
        {
            public Vector3 Aim;
            public float Until, NextBurst, LetGo;
            // At a shutter, a defence or a door (shooting it down): what the game's own eyes say it sees through it doesn't
            // count, only a clear line to one of you.
            public bool Wall;
        }

        private static readonly Dictionary<BotOwner, Hold> holds = new Dictionary<BotOwner, Hold>();
        // When each bot last had a round go off at what he's held on (a burst under way counts).
        private static readonly Dictionary<BotOwner, float> fired = new Dictionary<BotOwner, float>();

        internal static void Suppress(BotOwner bot, Vector3 aim, float seconds, bool wall = false)
        {
            if (bot == null) return;
            if (seconds <= 0f) { Stop(bot); return; }
            if (holds.TryGetValue(bot, out var hold)) { hold.Aim = aim; hold.Until = Time.time + seconds; hold.Wall = wall; return; }
            holds[bot] = new Hold { Aim = aim, Until = Time.time + seconds, NextBurst = Time.time + .6f, Wall = wall };
        }

        /// <summary>Whether this bot has fired at what he's held on in the last <paramref name="seconds"/>.</summary>
        internal static bool FiredLately(BotOwner bot, float seconds) =>
            bot != null && fired.TryGetValue(bot, out float at) && Time.time - at <= seconds;

        // Off the hold: the trigger let go of (the game's own AI does that itself, and a hold never handed it back pressed).
        private static void Stop(BotOwner bot)
        {
            holds.Remove(bot);
            try { if (bot != null && bot.ShootData != null && bot.ShootData.Shooting) bot.ShootData.EndShoot(); }
            catch (Exception) { }
        }

        /// <summary>For the layer: whether this bot is pinning you down.</summary>
        public static bool Suppressing(BotOwner bot)
        {
            // Throwing gas is held the same way: still, his own AI kept from taking his gun back up mid-throw.
            if (SiegeGas.Throwing(bot)) return true;
            if (bot == null || !holds.TryGetValue(bot, out var hold)) return false;
            if (Time.time < hold.Until && !bot.IsDead) return true;
            Stop(bot);
            return false;
        }

        /// <summary>For the layer, each frame while suppressing: stand, aim, and a burst now and then.</summary>
        public static void SuppressTick(BotOwner bot)
        {
            if (SiegeGas.Throwing(bot)) { SiegeGas.Tick(bot); return; }
            if (!holds.TryGetValue(bot, out var hold)) return;
            // One of you in sight, or shooting at him: he stops firing at a wall or a door and fights you.
            if (Distracted(bot, !hold.Wall)) { Stop(bot); return; }
            try
            {
                bot.Mover?.Stop();
                bot.Steering.LookToPoint(hold.Aim, 360f);
                var shoot = bot.ShootData;
                if (shoot == null) return;
                // The game's Shoot() only presses the trigger: it stays pressed (one round from a semi-auto, the whole magazine
                // from an automatic, and no more from either after) until it's let go. So: pressed for a short burst, let go,
                // a pause, again.
                if (shoot.Shooting)
                {
                    if (Time.time < hold.LetGo) { fired[bot] = Time.time; return; }
                    shoot.EndShoot();
                    hold.NextBurst = Time.time + UnityEngine.Random.Range(.35f, .8f);
                    hold.Aim += UnityEngine.Random.insideUnitSphere * (hold.Wall ? .15f : .6f);
                }
                else if (Time.time >= hold.NextBurst)
                {
                    // Not ready (changing magazines, the gun still coming up): tried again in a moment. Out of rounds, Shoot()
                    // starts the reload itself.
                    if (shoot.Shoot())
                    {
                        fired[bot] = Time.time;
                        hold.LetGo = Time.time + UnityEngine.Random.Range(.12f, .35f);
                    }
                    else hold.NextBurst = Time.time + .25f;
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Suppressing: " + e.Message); Stop(bot); }
        }

        /// <summary>
        /// Whether he's got better to do than fire at where you might be (or at a door): one of you is in sight, or he's
        /// under fire or was hit in the last few seconds.
        /// </summary>
        internal static bool Distracted(BotOwner bot, bool gameEyes = true) => Distracted(bot, gameEyes, null, default);

        internal static bool Distracted(BotOwner bot, bool gameEyes, Transform through, Vector3 normal)
        {
            if (bot == null || bot.IsDead) return true;
            try
            {
                var memory = bot.Memory;
                if (memory != null && (memory.IsUnderFire || Time.time - memory.LastTimeHit < 3f)) return true;
            }
            catch (Exception) { }
            return Sees(bot, gameEyes, through, normal);
        }

        // Just after a flashbang: those near it rush in while you're blind.
        private static Vector3 pushAt;
        private static float pushUntil;

        internal static void PushIn(Vector3 at, float seconds)
        {
            pushAt = at;
            pushUntil = Time.time + seconds;
        }

        internal static void Reset()
        {
            pushUntil = 0f;
            tracks.Clear();
            holds.Clear();
            fired.Clear();
            orders.Clear();
            routed.Clear();
            LegsRanPatch.Last.Clear();
            Rally = null;
            shutOutAt = null;
        }

        /// <summary>The director's job for this bot: go here (and stay) until told otherwise.</summary>
        internal static void Order(BotOwner bot, Vector3 to)
        {
            if (bot != null) orders[bot] = to;
        }

        internal static void Release(BotOwner bot)
        {
            if (bot != null) orders.Remove(bot);
        }

        /// <summary>For the layer: whether the siege wants this bot moving, and where to.</summary>
        public static bool Wants(BotOwner bot, out Vector3 target, out bool sprint)
        {
            target = default;
            sprint = false;
            // Asked for every bot's brain every frame, in every raid with BigBrain: the cheapest "no" first (outside a siege's
            // fighting that's all it takes), the bot's own checks after.
            if (SiegeState.Phase != SiegePhase.Fighting || SiegeCinematic.Active || Net.IsClient) return false;
            if (bot == null || bot.IsDead || bot.GetPlayer == null) return false;
            var director = SiegeDirector.Instance;
            if (director == null || !director.IsAttacker(bot) || SiegeDirector.Waiting.Contains(bot)) return false;
            if (Suppressing(bot)) { target = bot.Position; return true; }
            // Gas: without a mask, out of it before anything else (a job too: he can't do it coughing in the gas).
            bool gas = SiegeGas.Any, masked = gas && SiegeGas.Masked(bot.GetPlayer);
            if (gas && !masked && !SiegeDirector.Breachers.Contains(bot) && (SiegeGas.In(bot) || SiegeGas.StillFleeing(bot)))
            {
                if (SiegeGas.In(bot)) SiegeGas.Fled(bot);
                target = SiegeGas.Away(bot.Position);
                sprint = true;
                SiegeGas.Note(bot, $"has no mask and is getting out of the gas, to {target:F1}");
                return true;
            }
            if (orders.TryGetValue(bot, out target)) return true;
            // Other jobs the director steers itself.
            if (SiegeDirector.Breachers.Contains(bot)) return false;

            if (!tracks.TryGetValue(bot, out var track)) tracks[bot] = track = new Track();
            if (Time.time >= track.NextLook)
            {
                track.NextLook = Time.time + LookEvery;
                // A clear line to you isn't enough to leave him to his own AI: looking the other way he hasn't noticed you,
                // and his patrol would walk him back out of sight, to be sent in again, back and forth. He's only left to
                // it once it has someone to fight.
                track.Seeing = Sees(bot) && Noticed(bot);
                if (track.Seeing) track.LastSeen = Time.time;
            }
            if (track.Seeing || Time.time - track.LastSeen < PushAfter) return false;
            Player nearest = null;
            float best = float.MaxValue;
            Vector3 at = bot.Position;
            var defenders = SiegeDirector.Defenders();
            for (int i = 0; i < defenders.Count; i++)
            {
                float d = (defenders[i].Position - at).sqrMagnitude;
                if (d < best) { best = d; nearest = defenders[i]; }
            }
            if (nearest == null || best < Near * Near) return false;
            track.ToYou = false;
            if (Rally.HasValue)
            {
                float toRally = (Rally.Value - bot.Position).sqrMagnitude;
                if (toRally < Stacked * Stacked) return false;
                // Only if that's on the way: someone already past it just keeps coming.
                if (toRally < best)
                {
                    target = Rally.Value;
                    sprint = toRally > SprintFrom * SprintFrom;
                    if (gas) Gassed(bot, masked, ref target, ref sprint);
                    return true;
                }
            }
            // Only those whose own walk toward you went nowhere: one that can get to you (in through the tunnel, say) keeps coming.
            if (shutOutAt.HasValue && Time.time < shutOutUntil && track.Cut && Time.time < track.CutUntil)
            {
                float toWall = (shutOutAt.Value - bot.Position).sqrMagnitude;
                // There already: its own AI has it, fighting you over the defence if it can see you.
                if (toWall < Stacked * Stacked) return false;
                target = shutOutAt.Value;
                sprint = toWall > SprintFrom * SprintFrom;
                if (gas) Gassed(bot, masked, ref target, ref sprint);
                return true;
            }
            target = nearest.Position;
            sprint = best > SprintFrom * SprintFrom || Time.time < pushUntil && (pushAt - at).sqrMagnitude < 15f * 15f;
            track.ToYou = true;
            if (gas) Gassed(bot, masked, ref target, ref sprint);
            return true;
        }

        // Where the siege sends him is in gas: without a mask he waits at its edge for it to clear; with one, just after
        // it was thrown, he comes on through it at a run while you're blind.
        private static void Gassed(BotOwner bot, bool masked, ref Vector3 target, ref bool sprint)
        {
            if (masked)
            {
                if (Time.time < gasRushUntil && (gasRushAt - target).sqrMagnitude < 12f * 12f) { sprint = true; SiegeGas.Note(bot, "has a mask on and is rushing through the gas"); }
                return;
            }
            if (SiegeGas.Near(target, 0f) && SiegeGas.Near(bot.Position, 2.5f))
            {
                target = bot.Position;
                sprint = false;
                SiegeGas.Note(bot, "has no mask and is waiting at the edge of the gas");
            }
        }

        private static Vector3 gasRushAt;
        private static float gasRushUntil;

        /// <summary>Gas just went in there: those in masks rush it for a while.</summary>
        internal static void GasRush(Vector3 at, float seconds)
        {
            gasRushAt = at;
            gasRushUntil = Time.time + seconds;
        }

        private static bool Noticed(BotOwner bot)
        {
            try { return bot.Memory?.GoalEnemy != null; }
            catch (Exception) { return false; }
        }

        // In sight of any of you: what its own AI says, or a clear line from its eyes to one of you.
        internal static bool Sees(BotOwner bot, bool gameEyes = true) => Sees(bot, gameEyes, null, default);

        /// <summary>
        /// The same, but a line through this doorway (a shutter that's down in it, facing <paramref name="normal"/>) doesn't
        /// count: its frame's sides aren't solid to a line, and the breacher sent to blow it saw you past its edge, fought you
        /// instead, and it was never blown (a player's report).
        /// </summary>
        internal static bool Sees(BotOwner bot, bool gameEyes, Transform through, Vector3 normal)
        {
            // The game's own sight goes through what it doesn't know is solid (a shutter, our defences): with one of those in
            // between, only the clear line below counts.
            if (gameEyes)
            {
                try { if (bot.Memory?.GoalEnemy != null && bot.Memory.GoalEnemy.IsVisible) return true; }
                catch (Exception) { }
            }
            var head = bot.GetPlayer?.PlayerBones?.Head;
            Vector3 eye = head != null ? head.position : bot.Position + Vector3.up * 1.6f;
            int mask = LayersMaskController.HighPolyWithTerrainMask;
            var defenders = SiegeDirector.Defenders();
            for (int i = 0; i < defenders.Count; i++)
            {
                Vector3 chest = defenders[i].Position + Vector3.up * 1.3f;
                if ((chest - eye).sqrMagnitude > Sight * Sight) continue;
                if (!Physics.Linecast(eye, chest, mask, QueryTriggerInteraction.Ignore) && !Through(eye, chest, through, normal)) return true;
                // Your head over cover, or round a corner, counts as well.
                var theirHead = defenders[i].PlayerBones?.Head;
                if (theirHead != null && !Physics.Linecast(eye, theirHead.position, mask, QueryTriggerInteraction.Ignore) && !Through(eye, theirHead.position, through, normal)) return true;
            }
            return false;
        }

        // Whether a line goes through the doorway a shutter's down in.
        private static bool Through(Vector3 a, Vector3 b, Transform shutter, Vector3 normal)
        {
            if (shutter == null || !shutter.gameObject.activeInHierarchy || SiegeShutters.IsOpen(shutter)) return false;
            Vector3 n = new Vector3(normal.x, 0f, normal.z);
            if (n.sqrMagnitude < .01f) return false;
            n.Normalize();
            Vector3 at = shutter.position;
            float da = Vector3.Dot(a - at, n), db = Vector3.Dot(b - at, n);
            if (da * db > 0f) return false;
            Vector3 cross = a + (b - a) * (da / (da - db));
            Vector3 across = Vector3.Cross(Vector3.up, n);
            return Mathf.Abs(Vector3.Dot(cross - at, across)) < 1f && cross.y > at.y - .3f && cross.y < at.y + 2.5f;
        }

        // Along the siege's own floor, as far toward the spot as it goes: up to a shut door, if that's what's in the way (the
        // breachers' job). The game's own route-finding goes by its cover points instead, which here would have them walk
        // into a wall, or give up and jump them somewhere else.
        // When each bot was last given a route by the siege: its legs must run then, whatever its own AI thinks.
        private static readonly Dictionary<BotOwner, float> routed = new Dictionary<BotOwner, float>();

        /// <summary>Whether the siege is walking this bot right now (routed in the last moment).</summary>
        internal static bool Walking(BotOwner bot) => bot != null && routed.TryGetValue(bot, out float at) && Time.time - at < 1.6f;

        internal static UnityEngine.AI.NavMeshPathStatus Route(BotOwner bot, Vector3 target)
        {
            routed[bot] = Time.time;
            const int all = UnityEngine.AI.NavMesh.AllAreas;
            if (!UnityEngine.AI.NavMesh.SamplePosition(bot.Position, out var on, 1.5f, all)) return UnityEngine.AI.NavMeshPathStatus.PathInvalid;
            Vector3 start = on.position;
            // Standing a little off the floor's mesh (on the stairs, say): onto it, or no route starts. Never through anything:
            // the nearest floor can be the far side of a thin wall or a door, so then it's the nearest on this side.
            Vector3 off = start - bot.Position;
            if (new Vector2(off.x, off.z).sqrMagnitude > .35f * .35f || Mathf.Abs(off.y) > .6f)
            {
                if (!SiegeMoves.Clear(bot.Position, start))
                {
                    SiegeMoves.Note(bot, bot.Position, start, "on to the floor");
                    if (!SiegeMoves.FloorThisSide(bot.Position, 1.5f, out start)) return UnityEngine.AI.NavMeshPathStatus.PathInvalid;
                }
                SiegeMoves.Put(bot, start);
            }
            Vector3 to = UnityEngine.AI.NavMesh.SamplePosition(target, out var there, 1.5f, all) ? there.position : target;
            if (!UnityEngine.AI.NavMesh.CalculatePath(start, to, all, route) || route.status == UnityEngine.AI.NavMeshPathStatus.PathInvalid || route.corners.Length < 2)
                return UnityEngine.AI.NavMeshPathStatus.PathInvalid;
            // SAIN's own walking pauses the game's for a bot it's moving, and leaves it paused: a breacher sent by the siege
            // then stood jammed short of his door (2026-12-13).
            if (bot.Mover != null && bot.Mover.Pause) bot.Mover.Pause = false;
            bot.GoToByWay(route.corners, .3f);
            if (tracks.TryGetValue(bot, out var given)) given.NextCorner = route.corners[1];
            return route.status;
        }

        // Going nowhere for a while under this layer: noted in the log, with what the route-finding said. One with no way at
        // all from where it stands to where it's going (a scrap of floor cut off by a door, a wall or someone's sandbags,
        // which it can be walked or pushed onto) is moved to the nearest floor that has one.
        private static void Stalled(BotOwner bot, Vector3 target, UnityEngine.AI.NavMeshPathStatus status)
        {
            if (!tracks.TryGetValue(bot, out var track)) tracks[bot] = track = new Track();
            if ((bot.Position - track.WasAt).sqrMagnitude > .5f * .5f) { track.WasAt = bot.Position; track.StillSince = Time.time; return; }
            if (status != UnityEngine.AI.NavMeshPathStatus.PathComplete && !orders.ContainsKey(bot) && Time.time - track.StillSince >= RescueAfter && Time.time >= track.NextRescue)
            {
                track.NextRescue = Time.time + 6f;
                if (Rescue(bot, target))
                {
                    track.WasAt = bot.Position;
                    track.StillSince = Time.time;
                    return;
                }
            }
            // A way through, and still not a step taken (three stood on one spot by the cultist gate ran on it for minutes,
            // and were only moved once nobody was looking at the door): walked along its route by hand, a pace at a time,
            // until its legs take over. A different length each, so those stood in one another come apart.
            if (status == UnityEngine.AI.NavMeshPathStatus.PathComplete && Time.time - track.StillSince >= HopAfter && Time.time >= track.NextHop && route.corners.Length > 1)
            {
                track.NextHop = Time.time + 1f;
                float pace = 1.1f + Mathf.Abs(bot.Id) % 3 * .4f;
                foreach (float reach in new[] { pace, .8f, .5f })
                {
                    Vector3 to = Along(route.corners, reach);
                    if ((to - bot.Position).sqrMagnitude < .3f * .3f || !SiegeMoves.Clear(bot.Position, to)) continue;
                    SiegeMoves.Put(bot, to);
                    // Still counted as stood still: only steps of its own end this.
                    track.WasAt = to;
                    if (Time.time >= nextHopNote)
                    {
                        nextHopNote = Time.time + 10f;
                        Plugin.Log.LogInfo($"[siege] A {bot.Profile.Info.Settings.Role} at {bot.Position:F1} has a way toward {target:F1} and isn't taking it: walking him along it.");
                    }
                    break;
                }
            }
            if (Time.time - track.StillSince < 8f || Time.time < track.NextNote) return;
            track.NextNote = Time.time + 30f;
            var mover = bot.Mover;
            string legs = mover == null ? "no legs" : $"legs {mover.CurrentState}{(mover.Pause ? " paused" : "")}{(mover.HasPathAndNoComplete ? "" : " no path")}{(mover.IsMoving ? "" : " not moving")}, {(new Vector2(mover.PositionOnWay.x - bot.Position.x, mover.PositionOnWay.z - bot.Position.z).magnitude):F1} m off its way";
            string body = "";
            try
            {
                var path = mover?.ActualPathController?.CurPath;
                var player = bot.GetPlayer;
                body = $", corner {(path == null ? "-" : $"{path.CurIndex}/{path.Length}")}, body {player.MovementContext?.CurrentState?.Name} speed {player.Speed:F2} pose {player.PoseLevel:F2}"
                    + $"{(mover != null && mover.Blocked ? " blocked" : "")}{(mover != null && !mover.IsImpostorWorks ? " no motion" : "")}, state {bot.BotState}, hands {player.HandsController?.GetType().Name}";
            }
            catch (Exception e) { body = ", " + e.Message; }
            Plugin.Log.LogInfo($"[siege] A {bot.Profile.Info.Settings.Role} at {bot.Position:F1} isn't getting anywhere toward {target:F1}: route {status}, {(orders.ContainsKey(bot) ? "on a job" : "looking for you")}, {legs}{body}{InTheWay(bot)}{(LegsRanPatch.Last.TryGetValue(bot, out var legsRan) ? $". Legs last stepped {Time.time - legsRan.Ran:F1} s ago, last skipped {Time.time - legsRan.Skipped:F1} s ago" : ". Legs never stepped")}.");
        }

        private const float HopAfter = 5f;
        private static float nextHopNote;

        // The place this far along a route.
        private static Vector3 Along(Vector3[] corners, float distance)
        {
            for (int i = 1; i < corners.Length; i++)
            {
                float leg = Vector3.Distance(corners[i - 1], corners[i]);
                if (leg > .001f && distance <= leg) return Vector3.Lerp(corners[i - 1], corners[i], distance / leg);
                distance -= leg;
            }
            return corners[corners.Length - 1];
        }

        // What a stalled bot is up against on its way to its next corner: anything solid at all, named, so a piece of the
        // hideout its walking can't get past (but its floor goes through) can be found.
        private static readonly Il2CppStructArray<RaycastHit> wayHits = new Il2CppStructArray<RaycastHit>(8);

        private static string InTheWay(BotOwner bot)
        {
            try
            {
                var curPath = bot.Mover.ActualPathController?.CurPath;
                Vector3 corner = curPath != null ? curPath.CurrentCorner() : bot.Mover.CurrentCornerPoint, from = bot.Position;
                Vector3 way = corner - from;
                way.y = 0f;
                float length = Mathf.Min(way.magnitude, 1.5f);
                string where = $", next corner {corner:F1} ({way.magnitude:F1} m)";
                if (length < .05f) return where;
                int n = Physics.CapsuleCastNonAlloc(from + Vector3.up * .5f, from + Vector3.up * 1.4f, .3f, way.normalized, wayHits, length, ~0, QueryTriggerInteraction.Ignore);
                var named = new List<string>();
                for (int i = 0; i < n; i++)
                {
                    var c = wayHits[i].collider;
                    if (c == null || c.GetComponentInParent<Player>() != null) continue;
                    Transform root = c.transform;
                    while (root.parent != null && root.parent.parent != null) root = root.parent;
                    named.Add($"{c.name} [{LayerMask.LayerToName(c.gameObject.layer)}] of {root.name} at {wayHits[i].distance:F2} m");
                }
                return where + (named.Count > 0 ? ", in the way: " + string.Join("; ", named) : ", nothing in the way");
            }
            catch (Exception e) { return ", " + e.Message; }
        }

        private const float RescueAfter = 5f, RescueReach = 10f;

        // The nearest floor within reach that has a way through to the target, out of all of you's sight, and the bot put
        // there. What it was standing on is logged, so where floor gets cut off can be found and fixed.
        private static bool Rescue(BotOwner bot, Vector3 target)
        {
            const int all = UnityEngine.AI.NavMesh.AllAreas;
            Vector3 from = bot.Position;
            // Never in front of you: one of you watching it would see it vanish.
            if (SiegeMoves.Seen(from)) return false;
            if (!UnityEngine.AI.NavMesh.SamplePosition(target, out var there, 1.5f, all)) return false;
            bool onFloor = UnityEngine.AI.NavMesh.SamplePosition(from, out var on, 1.5f, all);
            string stoodOn = onFloor ? $"{on.position:F2}" : "no floor";
            Vector3? end = onFloor && UnityEngine.AI.NavMesh.CalculatePath(on.position, there.position, all, route) && route.corners.Length > 0 ? route.corners[route.corners.Length - 1] : (Vector3?)null;
            // It can get somewhere from here, or a shut door's what stops it (the breachers' job): not cut off.
            if (end.HasValue && (end.Value - on.position).sqrMagnitude > 2f * 2f) return false;
            if (end.HasValue && SiegeBreach.InnerDoors().Any(d => SiegeBreach.IsShut(d.Door) && (d.Centre - end.Value).sqrMagnitude < 3f * 3f)) return false;
            // Nor past your sandbags or steel: those get blown, not walked through.
            if (end.HasValue && SiegeDecor.Stopping(end.Value) != null) return false;
            // Nor when anything of yours shuts it out from where it stands, wherever its route stops: a shutter that's down
            // a room away still does, and moving it to floor that joins up with the target put it past the shutter.
            string shutOut = onFloor ? SiegeDirector.Instance?.ShutOutBy(on.position, route) : null;
            if (shutOut != null) return false;
            string reached = end.HasValue ? $"{end.Value:F2}" : "nowhere";
            int sight = LayersMaskController.HighPolyWithTerrainMask | EFTHardSettings.Instance.MOVEMENT_MASK;
            var defenders = SiegeDirector.Defenders().ToList();
            int tried = 0;
            foreach (var cell in SiegeMap.Walkable
                         .Where(c => (c - from).sqrMagnitude > 1.2f * 1.2f && (c - from).sqrMagnitude < RescueReach * RescueReach && Mathf.Abs(c.y - from.y) < 2f)
                         .OrderBy(c => (c - from).sqrMagnitude))
            {
                if (++tried > 80) break;
                // Never the far side of a wall from it.
                if (!SiegeMoves.Clear(from, cell)) continue;
                if (defenders.Any(d => !Physics.Linecast(cell + Vector3.up * 1.4f, d.Position + Vector3.up * 1.4f, sight, QueryTriggerInteraction.Ignore))) continue;
                if (!UnityEngine.AI.NavMesh.SamplePosition(cell, out var spot, .5f, all)) continue;
                if (!UnityEngine.AI.NavMesh.CalculatePath(spot.position, there.position, all, route) || route.status != UnityEngine.AI.NavMeshPathStatus.PathComplete) continue;
                Plugin.Log.LogInfo($"[siege] A {bot.Profile.Info.Settings.Role} at {from:F2} had no way to {target:F1} (on the floor at {stoodOn}, a route got as far as {reached}): moved to {spot.position:F2}.");
                SiegeMoves.Put(bot, spot.position);
                return true;
            }
            Plugin.Log.LogInfo($"[siege] A {bot.Profile.Info.Settings.Role} at {from:F2} has no way to {target:F1} (on the floor at {stoodOn}, a route got as far as {reached}), and nowhere near does either.");
            if (tracks.TryGetValue(bot, out var track)) track.NextRescue = Time.time + 30f;
            return false;
        }

        /// <summary>For the layer's action: walks (or runs) the bot to the spot, and stands there once it's arrived.</summary>
        public static void Steer(BotOwner bot, Vector3 target, bool sprint, ref float nextOrder, ref Vector3 sent)
        {
            if ((bot.Position - target).sqrMagnitude < Arrived * Arrived)
            {
                bot.Sprint(false);
                bot.Mover.Stop();
                return;
            }
            if (Time.time >= nextOrder || (target - sent).sqrMagnitude > 1f)
            {
                nextOrder = Time.time + 1f;
                sent = target;
                var status = Route(bot, target);
                // Walking toward you and getting nowhere near: cut off, for a while (then it looks again).
                if (tracks.TryGetValue(bot, out var track) && track.ToYou)
                {
                    track.Cut = status != UnityEngine.AI.NavMeshPathStatus.PathComplete;
                    track.CutUntil = Time.time + 8f;
                }
                Stalled(bot, target, status);
            }
            bot.Mover.SetTargetMoveSpeed(1f);
            bot.Sprint(sprint);
            // Standing still, "where it's moving" is nowhere, and the game won't start a bot off down its route until it faces
            // along it: so one that's stood a moment faces its next corner instead.
            if (tracks.TryGetValue(bot, out var standing) && standing.StillSince > 0f && Time.time - standing.StillSince > 2f && standing.NextCorner != Vector3.zero)
                bot.Steering.LookToPoint(standing.NextCorner + Vector3.up * 1.4f);
            else bot.Steering.LookToMovingDirection();
        }
    }
}
