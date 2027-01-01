using System.Linq;
using EFT;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.AI;
using System.Reflection;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    /// <summary>
    /// Nobody is moved through a wall, a door or your defences. The game keeps a walking bot on the floor's mesh by putting
    /// it back on the nearest floor it can find, up to 100 m away when there's none close by. In the hideout that was often
    /// the far side of a wall or a shut door, and it's how attackers came through them, on the security camera too. The
    /// siege's own moves (getting someone unstuck) go through the same check, and the ones that jump a bot further are only
    /// made where none of you can see it go or arrive.
    /// </summary>
    internal static class SiegeMoves
    {
        private static readonly Il2CppStructArray<RaycastHit> hits = new Il2CppStructArray<RaycastHit>(16);
        private static float nextNote;
        private static int stopped;

        /// <summary>Nothing solid between the two places: no wall, door, barricade or sandbags. Bodies don't count.</summary>
        internal static bool Clear(Vector3 from, Vector3 to)
        {
            if (Blocked(from + Vector3.up * .95f, to + Vector3.up * .95f)) return false;
            // More than a step: anything low in the way counts as well.
            return Flat(to - from).sqrMagnitude <= 1f || !Blocked(from + Vector3.up * .45f, to + Vector3.up * .45f);
        }

        // An open door's leaf isn't a wall: it stands out into the room it opens into, and a teammate walking round it to
        // the doorway (or one who'd just opened it toward himself) was refused every step across its line, over and over: he
        // rubber-banded on the spot and stood at the door (a player's report: 129 refusals in one prep). Walls and shut doors
        // still count.
        private static bool Blocked(Vector3 a, Vector3 b)
        {
            Vector3 line = b - a;
            float length = line.magnitude;
            if (length < .01f) return false;
            int n = Physics.RaycastNonAlloc(a, line / length, hits, length, EFTHardSettings.Instance.MOVEMENT_MASK, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = hits[i].collider;
                if (c == null || c.GetComponentInParent<Player>() != null) continue;
                var door = c.GetComponentInParent<EFT.Interactive.Door>();
                if (door != null && door.DoorState == EFT.Interactive.EDoorState.Open) continue;
                lastHit = c.name;
                return true;
            }
            return false;
        }

        private static string lastHit;

        /// <summary>The nearest walked floor within reach with nothing solid between it and here, ring by ring outward.</summary>
        internal static bool FloorThisSide(Vector3 from, float reach, out Vector3 floor)
        {
            floor = from;
            for (float ring = .3f; ring <= reach + .01f; ring += .3f)
            {
                float best = float.MaxValue;
                for (int i = 0; i < 12; i++)
                {
                    Vector3 p = from + Quaternion.Euler(0f, i * 30f, 0f) * Vector3.forward * ring;
                    if (!NavMesh.SamplePosition(p, out var hit, .25f, NavMesh.AllAreas)) continue;
                    float d = (hit.position - from).sqrMagnitude;
                    if (d >= best || Mathf.Abs(hit.position.y - from.y) > .8f || !Clear(from, hit.position)) continue;
                    best = d;
                    floor = hit.position;
                }
                if (best < float.MaxValue) return true;
            }
            return false;
        }

        /// <summary>Whether any of you could see someone standing here.</summary>
        internal static bool Seen(Vector3 at)
        {
            int mask = LayersMaskController.HighPolyWithTerrainMask | EFTHardSettings.Instance.MOVEMENT_MASK;
            Vector3 eye = at + Vector3.up * 1.4f;
            var defenders = SiegeDirector.Defenders();
            for (int i = 0; i < defenders.Count; i++)
                if (!Physics.Linecast(eye, defenders[i].Position + Vector3.up * 1.4f, mask, QueryTriggerInteraction.Ignore)) return true;
            return false;
        }

        /// <summary>
        /// Puts a bot somewhere, as the game's own walking does it: told first, so it takes the new place as its own. Moved
        /// behind its back, it keeps trying to put the bot back where it was, through whatever's in between.
        /// </summary>
        internal static void Put(BotOwner bot, Vector3 to)
        {
            if (bot == null || bot.GetPlayer == null) return;
            try { bot.Mover?.AllowTeleport(); }
            catch (System.Exception) { }
            bot.GetPlayer.Teleport(to, true);
        }

        /// <summary>A short move, only with nothing solid between. False (and nothing done) otherwise.</summary>
        internal static bool Step(BotOwner bot, Vector3 to, string why)
        {
            if (bot == null || bot.IsDead || bot.GetPlayer == null) return false;
            Vector3 from = bot.Position;
            if (!Clear(from, to)) { Note(bot, from, to, why); return false; }
            Put(bot, to);
            return true;
        }

        /// <summary>
        /// A longer move, for one that's cut off: only where none of you can see it leave or arrive. False (and nothing done)
        /// otherwise.
        /// </summary>
        internal static bool Unseen(BotOwner bot, Vector3 to, string why)
        {
            if (bot == null || bot.IsDead || bot.GetPlayer == null) return false;
            Vector3 from = bot.Position;
            if (Seen(from) || Seen(to)) return false;
            Put(bot, to);
            Plugin.Log.LogInfo($"[siege] A {bot.Profile.Info.Settings.Role} at {from:F1}, out of your sight, {why}: moved to {to:F1}.");
            return true;
        }

        internal static void Note(BotOwner bot, Vector3 from, Vector3 to, string by)
        {
            stopped++;
            if (Time.time < nextNote) return;
            nextNote = Time.time + 10f;
            Plugin.Log.LogInfo($"[siege] Kept a {bot?.Profile?.Info?.Settings?.Role} from going through a wall: {from:F1} to {to:F1} ({by}, {lastHit} in the way; {stopped} so far).");
        }

        internal static void Reset()
        {
            stopped = 0;
            DoorDetours = 0;
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        internal static bool Watching(BotMover mover) => mover?._owner != null && SiegeLauncher.InSiege;

        /// <summary>One of the siege's attackers, in a siege.</summary>
        internal static bool Attacker(BotOwner bot) => bot != null && SiegeLauncher.InSiege && SiegeDirector.Instance != null && SiegeDirector.Instance.IsAttacker(bot);

        internal static int DoorDetours;
    }

    // Within about 10 m of a door, the game's door handling takes a bot's walking over: it switches the bot's legs to their
    // "near a door" state and walks it to the door to open it, and routes the siege gives it go to the other state, which
    // nothing follows. So a bot came through the tunnel's wall and stood behind the earth bank (the room's door was in
    // range), or came in the front door and walked off the other way toward one. The siege handles doors itself (a shut
    // one is off its floor and gets blown), so its attackers leave them to it.
    internal sealed class NoDoorDetourPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotDoorOpener), nameof(BotDoorOpener.UpdateDoorInteractionStatus));

        [PatchPrefix]
        private static bool Prefix(BotDoorOpener __instance, ref DoorInteractionStatus __result)
        {
            var bot = __instance._owner;
            if (!SiegeMoves.Attacker(bot)) return true;
            if (bot.Mover != null && bot.Mover.CurrentState == EBotMoverState.NearDoor) bot.Mover.SetMoverState(EBotMoverState.Default);
            __result = DoorInteractionStatus.CanRun;
            return false;
        }
    }

    internal sealed class NoDoorPassPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotDoorOpener), nameof(BotDoorOpener.TryPassCurrentDoor));

        [PatchPrefix]
        private static bool Prefix(BotDoorOpener __instance, ref bool __result)
        {
            if (!SiegeMoves.Attacker(__instance._owner)) return true;
            __result = false;
            return false;
        }
    }

    // Whether an attacker's legs have had their physics step lately, or another mod's skipped it: for the log when he's stuck.
    internal sealed class LegsRanPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotMover), nameof(BotMover.ManualFixedUpdate));

        internal static readonly System.Collections.Generic.Dictionary<BotOwner, (float Ran, float Skipped)> Last = new System.Collections.Generic.Dictionary<BotOwner, (float, float)>();

        [PatchPostfix]
        private static void Postfix(BotMover __instance, bool __runOriginal)
        {
            var bot = __instance._owner;
            if (!SiegeMoves.Attacker(bot)) return;
            Last.TryGetValue(bot, out var was);
            Last[bot] = __runOriginal ? (Time.time, was.Skipped) : (was.Ran, Time.time);
        }
    }

    internal sealed class NoNearDoorStatePatch : ModulePatch
    {
        // BotMover.SetMoverState is a copy of this.
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotMoverStateMachine), nameof(BotMoverStateMachine.SetState));

        [PatchPrefix]
        private static bool Prefix(BotMoverStateMachine __instance, EBotMoverState state)
        {
            if (state != EBotMoverState.NearDoor || !SiegeMoves.Attacker(__instance._owner)) return true;
            if (SiegeMoves.DoorDetours++ == 0) Plugin.Log.LogInfo("[siege] Kept an attacker on the siege's route rather than the game's walk to a door.");
            return false;
        }
    }

    // The game's walking puts a bot back on the floor's mesh after each step. Not through anything solid.
    internal sealed class MoverStaysThisSidePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotMover), nameof(BotMover.CastFromPos));

        [PatchPrefix]
        private static bool Prefix(BotMover __instance, Vector3 posiblePos, ref EBotLinkResult __result)
        {
            if (!SiegeMoves.Watching(__instance)) return true;
            Vector3 from = __instance._owner.Position;
            Vector3 way = posiblePos - from;
            // Most calls are a few centimetres: nothing to check.
            if (way.x * way.x + way.z * way.z < .3f * .3f) return true;
            if (SiegeMoves.Clear(from, posiblePos)) return true;
            SiegeMoves.Note(__instance._owner, from, posiblePos, "the game's walking");
            __result = EBotLinkResult.fail;
            return false;
        }
    }

    // With no floor close by, the game jumps a bot to the nearest floor it can find, as far as 100 m away. Only to floor
    // close by with nothing solid between, or it stays where it is.
    internal sealed class MoverNoLongJumpPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotMover), nameof(BotMover.FindBetterPosition));

        private const float Furthest = 2f;

        [PatchPostfix]
        private static void Postfix(BotMover __instance, bool __result, ref Vector3 betterPosition)
        {
            if (!__result || !SiegeMoves.Watching(__instance)) return;
            Vector3 from = __instance._owner.Position;
            if ((betterPosition - from).sqrMagnitude <= Furthest * Furthest && SiegeMoves.Clear(from, betterPosition)) return;
            Vector3 wanted = betterPosition;
            betterPosition = SiegeMoves.FloorThisSide(from, 1.5f, out var near) ? near : from;
            SiegeMoves.Note(__instance._owner, from, wanted, "the game's jump back to the floor");
        }
    }

    // Someone waiting to come in isn't going anywhere. As one wakes, the game starts him on a patrol, and its route-finding
    // starts by putting him at the beginning of the route: for one waiting in the tunnel, the nearest patrol point was the
    // tunnel's mouth, or a room beside it (where one turned up in the Rest Space). With BigBrain, his patrol even runs while
    // he waits. So nobody waiting is sent anywhere: the siege moves him itself when it's his turn.
    internal sealed class WaitingGoNowherePatch : TargetedPatch
    {
        internal WaitingGoNowherePatch(MethodBase target) : base(target) { }

        internal static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> Targets()
        {
            foreach (var m in AccessTools.GetDeclaredMethods(typeof(BotMover)))
                if (m.Name == nameof(BotMover.GoToPoint) && m.ReturnType == typeof(NavMeshPathStatus)) yield return m;
        }

        [PatchPrefix]
        private static bool Prefix(BotMover __instance, ref NavMeshPathStatus __result)
        {
            if (!Holding(__instance)) return true;
            __result = NavMeshPathStatus.PathInvalid;
            return false;
        }

        internal static bool Holding(BotMover mover)
        {
            var bot = mover?._owner;
            return bot != null && SiegeDirector.Waiting.Count > 0 && SiegeDirector.Waiting.Contains(bot) && !SiegeDirector.Breachers.Contains(bot);
        }
    }

    internal sealed class WaitingNoWayPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotMover), nameof(BotMover.GoToByWay));

        [PatchPrefix]
        private static bool Prefix(BotMover __instance) => !WaitingGoNowherePatch.Holding(__instance);
    }
}
