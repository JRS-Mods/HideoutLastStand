using System.Collections;
using System.Collections.Generic;
using System.Linq;
using EFT;
using UnityEngine;
using UnityEngine.AI;

namespace HideoutSiege
{
    internal sealed partial class SiegeDirector
    {
        // ---- Tagilla's hammer ------------------------------------------------------------------------------------------

        // A boss doesn't fiddle with charges (the user, 2026-12-13: Tagilla stood jammed by a door with one): Tagilla walks
        // up to the door or defence in the way and takes his sledgehammer to it, and two swings break it. Charges or none.
        private const float HammerReach = 1.9f, HammerSwingSeconds = 1.4f, HammerFrom = 45f;
        private const int HammerSwings = 2;

        private static bool CarriesHammer(BotOwner bot)
        {
            try { return bot != null && !bot.IsDead && bot.Profile?.Info?.Settings?.Role == WildSpawnType.bossTagilla && bot.WeaponManager?.Selector != null && bot.WeaponManager.Selector.CanChangeToMeleeWeapons; }
            catch (System.Exception) { return false; }
        }

        // The one with a hammer near enough this, free and not in a fight with one of you; null if there's none.
        private static BotOwner Hammer(List<BotOwner> free, Vector3 at) =>
            free.Where(b => CarriesHammer(b) && !SiegePush.Sees(b) && (b.Position - at).sqrMagnitude < HammerFrom * HammerFrom)
                .OrderBy(b => (b.Position - at).sqrMagnitude).FirstOrDefault();

        private IEnumerator HammerDown(Transform wall, EFT.Interactive.Door door, Vector3 centre, Vector3 side, BotOwner bot)
        {
            breachInProgress = true;
            Breachers.Add(bot);
            Vector3 hitAt, stand, way;
            string kindKey, what;
            if (wall != null)
            {
                var (s, charge, outward) = SiegeDecor.ChargeOn(wall, side);
                stand = s;
                hitAt = charge;
                way = outward;
                kindKey = SiegeDecor.KindKey(wall);
                what = "your " + SiegeDecor.Kind(wall);
            }
            else
            {
                way = Flat(side - centre);
                way = way.sqrMagnitude > .01f ? way.normalized : Vector3.forward;
                hitAt = centre;
                stand = centre + way * .9f;
                kindKey = "kind.door";
                what = door != null ? door.name : "a door";
            }
            stand = NavMesh.SamplePosition(stand, out var hit, 1.5f, NavMesh.AllAreas) ? hit.position : bot.Position;
            Plugin.Log.LogInfo($"[siege] {bot.Profile.Info.Settings.Role} goes to take his hammer to {what} at {centre:F1}.");
            if (HideoutCopy.Unlocked(SiegeUnlocks.Detection)) SiegeMarkers.Breach(centre, Loc.K("marker.headingForDoor"));
            SiegePush.Order(bot, stand);
            SiegePush.Rally = BackFrom(stand, way);
            float giveUp = Time.time + WalkSeconds(bot, stand) + 5f, nextOrder = 0f;
            var walk = new Approach(bot, stand);
            while (Time.time < giveUp && !finished && bot != null && !bot.IsDead && StillInTheWay(wall, door) && Flat(bot.Position - hitAt).magnitude > HammerReach)
            {
                if (walk.Stalled()) walk.Nudge();
                if (Time.time >= nextOrder) { nextOrder = Time.time + 1f; SiegePush.Route(bot, stand); }
                bot.Mover.SetTargetMoveSpeed(1f);
                bot.Steering.LookToMovingDirection();
                yield return null;
            }
            bool alive = bot != null && !bot.IsDead;
            if (!alive || finished || !StillInTheWay(wall, door) || Flat(bot.Position - hitAt).magnitude > HammerReach)
            {
                if (alive && !finished && StillInTheWay(wall, door))
                    Plugin.Log.LogInfo($"[siege] {bot.Profile.Info.Settings.Role} didn't get to {what} with his hammer (he's at {bot.Position:F1}, {Flat(bot.Position - hitAt).magnitude:F1} m off).");
                HammerDone(bot);
                yield break;
            }
            SiegePush.Order(bot, bot.Position);
            bot.Mover.Stop();
            try { bot.WeaponManager.Selector.ChangeToMelee(); }
            catch (System.Exception e) { Plugin.Log.LogWarning("[siege] Tagilla couldn't take up his hammer: " + e.Message); }
            float ready = Time.time + 3f;
            while (Time.time < ready && bot != null && !bot.IsDead && !(bot.GetPlayer.HandsController is Player.KnifeController)) yield return null;
            for (int swing = 1; swing <= HammerSwings && bot != null && !bot.IsDead && !finished && StillInTheWay(wall, door); swing++)
            {
                Face(bot, hitAt - bot.Position);
                bool swung = false;
                try { swung = bot.GetPlayer.HandsController is Player.KnifeController hammer && hammer.MakeKnifeKick(); }
                catch (System.Exception e) { Plugin.Log.LogWarning("[siege] Tagilla's swing: " + e.Message); }
                Plugin.Log.LogInfo($"[siege] {bot.Profile.Info.Settings.Role} swings at {what}: {swing} of {HammerSwings}{(swung ? "" : " (no swing to show: it counts all the same)")}.");
                yield return new WaitForSeconds(HammerSwingSeconds);
            }
            if (bot != null && !bot.IsDead && !finished && StillInTheWay(wall, door))
            {
                Plugin.Log.LogInfo($"[siege] {what} at {centre:F1} smashed by a hammer.");
                GaveWay(wall, door, centre, kindKey);
                if (wall == null) FlashThrough(centre, SiegeState.Wave - 1);
            }
            HammerDone(bot);
        }

        // Long enough for the walk there: the set time, and more for a long way round. A fixed 15 s ran out with breachers
        // still 10 m off on the far side of the hideout, and they were counted as stuck (2026-12-13).
        private static float WalkSeconds(BotOwner bot, Vector3 to)
        {
            float length = 0f;
            try
            {
                var path = new NavMeshPath();
                if (NavMesh.SamplePosition(bot.Position, out var here, 1.5f, NavMesh.AllAreas) && NavMesh.CalculatePath(here.position, to, NavMesh.AllAreas, path))
                    for (int i = 1; i < path.corners.Length; i++) length += Vector3.Distance(path.corners[i - 1], path.corners[i]);
            }
            catch (System.Exception) { }
            return Mathf.Clamp(BreachWalkSeconds + length / 1.4f, BreachWalkSeconds, 60f);
        }

        private void HammerDone(BotOwner bot)
        {
            breachInProgress = false;
            nextBreach = Time.time + BreachAgainAfter;
            Breachers.Remove(bot);
            SiegePush.Release(bot);
            SiegePush.Rally = null;
            if (bot != null && !bot.IsDead) Tell(bot);
        }
    }
}
