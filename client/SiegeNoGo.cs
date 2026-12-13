using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>
    /// Places players can't go in a siege: the attackers' tunnel (and the hole into it), the cultist room and past its gate,
    /// where they wait and the floor doesn't hold a player everywhere. Walking into either stops you where you were, as a
    /// wall would. Anyone who falls through the floor anyway, or walks off the walked floor, is put back where they last
    /// stood, or where the floor check last found them if that didn't hold. Each game minds its own player.
    /// </summary>
    internal static class SiegeNoGo
    {
        // This far below the lowest floor anyone walks on is under the hideout.
        private const float UnderTheFloor = 2.5f;
        private const float NoteEvery = 3f;
        // Off the floor the attackers' routes were worked out on: this far from any of it, at about its height, is somewhere
        // the hideout doesn't go (out through a blown wall, round the back of a room). Looked at this often.
        private const float OffTheFloor = 3f, FloorHeightApart = 2.5f, FloorCheckEvery = .2f, OffForLong = .6f;
        private static float nextFloorCheck, offSince = -1f;
        private static bool onTheFloor = true;
        // Turned back for being off the floor more than this many times in this long, the walked floor's missing a piece
        // of the hideout there (a player walked into it, after all): that rule's dropped for this far around that spot for
        // the rest of the siege, rather than hold anyone in place. Only there: everywhere else, and the tunnel, the cultist
        // room and under the floor, still apply.
        private const int DistrustAfter = 4;
        private const float DistrustWithin = 10f, DistrustAround = 4f;
        private static readonly List<Vector3> distrusted = new List<Vector3>();
        private static readonly Queue<float> offTurnBacks = new Queue<float>();

        // Where you last stood, every grounded frame on the floor: walking into the tunnel stops you there, as a wall would.
        private static Vector3 lastStood;
        private static bool haveStood;
        // Spots the floor check itself found you standing on, newest last. Put back for falling under the floor or being off
        // it again within this long (a fall from the floor takes most of a second), the place you were put didn't hold you
        // (its edge, over a hole): the next time it's one of these, older each time.
        private const int CheckedKept = 10;
        private const float AgainWithin = 3f;
        private static readonly List<Vector3> checkedSpots = new List<Vector3>();
        private static float lastSentAt = -10f;
        private static int againCount;

        private static float nextNote, lowestFloor = float.NaN;
        private static int lowestFloorOf = -1;
        private static int turnedBack;
        private static string lastWhy;

        internal static void Reset()
        {
            haveStood = false;
            checkedSpots.Clear();
            onTheFloor = true;
            offSince = -1f;
            lowestFloor = float.NaN;
            lowestFloorOf = -1;
            turnedBack = 0;
            distrusted.Clear();
            offTurnBacks.Clear();
            lastSentAt = -10f;
            againCount = 0;
        }

        internal static void Update()
        {
            if (!SiegeLauncher.InSiege || SiegeCinematic.Active || SiegeState.Phase == SiegePhase.None) { haveStood = false; checkedSpots.Clear(); return; }
            var me = Singleton<GameWorld>.Instance?.MainPlayer;
            if (me == null || me.HealthController == null || !me.HealthController.IsAlive || me.MovementContext == null) return;
            Vector3 at = me.Position;
            string why = SiegeEntries.InTunnel(at) ? "the tunnel" : SiegeEntries.PastGate(at) ? "past the cultist gate" : SiegeEntries.InCultistRoom(at) ? "the cultist room" : Under(at) ? "under the floor" : null;
            bool grounded = me.MovementContext.IsGrounded;
            if (why == null)
            {
                if (Time.time >= nextFloorCheck)
                {
                    nextFloorCheck = Time.time + FloorCheckEvery;
                    onTheFloor = OnTheFloor(at);
                    if (onTheFloor) offSince = -1f;
                    else if (offSince < 0f) offSince = Time.time;
                    // Only somewhere they stood: not in the air mid-jump, or mid-fall through a gap. And only in the
                    // hideout: put back to somewhere outside it, they'd only fall again. These are checked on this very
                    // spot: lastStood is kept between checks, so can be a step past the edge, and sending you back there
                    // for being off the floor sent you back there again, every frame, for good (2026-12-13).
                    if (onTheFloor && grounded)
                    {
                        if (checkedSpots.Count == 0 || (checkedSpots[checkedSpots.Count - 1] - at).sqrMagnitude > .04f) checkedSpots.Add(at);
                        if (checkedSpots.Count > CheckedKept) checkedSpots.RemoveAt(0);
                    }
                }
                if (onTheFloor) { if (grounded) { lastStood = at; haveStood = true; } return; }
                // A moment's grace: a jump on to a table by a wall isn't leaving.
                if (Time.time - offSince < OffForLong) return;
                why = "outside the hideout";
            }
            bool offFloor = why == "outside the hideout";
            if (offFloor && TooOften(at)) return;
            if (!Target(offFloor, offFloor || why == "under the floor", out Vector3 to)) return;
            me.Teleport(to, true);
            turnedBack++;
            // Where you're put back was on the floor when kept.
            onTheFloor = true;
            offSince = -1f;
            if (Time.time >= nextNote || why != lastWhy)
            {
                nextNote = Time.time + NoteEvery;
                lastWhy = why;
                SiegeState.Notify(Loc.T("notice.noGo"));
                Plugin.Log.LogInfo($"[siege] Kept you out of {why}: at {at:F2}, back to {to:F2} ({turnedBack} so far).");
            }
        }

        // Where to put you back: where you last stood (a wall-like stop), or for being off the floor where the floor check
        // last found you. Put back for falling or for being off the floor again soon after, the last place didn't hold you:
        // an older checked spot instead. Walking into the tunnel again is your doing, not the place's: no older for that.
        private static bool Target(bool offFloor, bool placeMayNotHold, out Vector3 to)
        {
            to = default;
            bool again = placeMayNotHold && Time.time - lastSentAt < AgainWithin;
            againCount = again ? againCount + 1 : 0;
            int older = offFloor ? againCount : againCount - 1;
            if (older < 0 && haveStood) to = lastStood;
            else if (checkedSpots.Count > 0) to = checkedSpots[Mathf.Max(0, checkedSpots.Count - 1 - Mathf.Max(0, older))];
            else if (haveStood) to = lastStood;
            else return false;
            if (placeMayNotHold) lastSentAt = Time.time;
            return true;
        }

        // More than DistrustAfter times in the last DistrustWithin seconds: this spot's left alone from now on.
        private static bool TooOften(Vector3 at)
        {
            offTurnBacks.Enqueue(Time.time);
            while (offTurnBacks.Count > 0 && Time.time - offTurnBacks.Peek() > DistrustWithin) offTurnBacks.Dequeue();
            if (offTurnBacks.Count <= DistrustAfter) return false;
            offTurnBacks.Clear();
            distrusted.Add(at);
            onTheFloor = true;
            offSince = -1f;
            Plugin.Log.LogWarning($"[siege] Turned you back more than {DistrustAfter} times in {DistrustWithin:F0} s for being off the walked floor, at {at:F2} ({NearestFloor(at)}): it must be missing a piece of the hideout there. Not kept to it within {DistrustAround:F0} m of there for the rest of this siege.");
            // What kept the floor's walk out of there, for the next report.
            try { Plugin.Log.LogWarning(SiegeMap.WhyNot(new Rect(at.x - .4f, at.z - .4f, .8f, .8f), at.y, "spot you were turned back from")); }
            catch (System.Exception e) { Plugin.Log.LogWarning("[siege] Couldn't tell why the floor's walk missed it: " + e.Message); }
            return true;
        }

        // Near enough to floor that was walked, at about its height. Yes where there's none to go by.
        /// <summary>Somewhere a player can stand: none of the places kept from them, on the hideout's floor.</summary>
        internal static bool Reachable(Vector3 at) => !SiegeEntries.InTunnel(at) && !SiegeEntries.PastGate(at) && !SiegeEntries.InCultistRoom(at) && !Under(at) && OnTheFloor(at);

        private static bool OnTheFloor(Vector3 at)
        {
            var floor = SiegeMap.Walkable;
            if (floor == null || floor.Count == 0) return true;
            for (int i = 0; i < distrusted.Count; i++)
            {
                Vector3 d = distrusted[i];
                float dx = d.x - at.x, dz = d.z - at.z;
                if (dx * dx + dz * dz < DistrustAround * DistrustAround && Mathf.Abs(d.y - at.y) < FloorHeightApart) return true;
            }
            for (int i = 0; i < floor.Count; i++)
            {
                Vector3 cell = floor[i];
                float dx = cell.x - at.x, dz = cell.z - at.z;
                if (dx * dx + dz * dz < OffTheFloor * OffTheFloor && Mathf.Abs(cell.y - at.y) < FloorHeightApart) return true;
            }
            return false;
        }

        private static string NearestFloor(Vector3 at)
        {
            var floor = SiegeMap.Walkable;
            if (floor == null || floor.Count == 0) return "none";
            // As OnTheFloor goes by it: across, among cells at about this height; and the nearest at any height.
            Vector3 level = default, any = default;
            float levelD = float.MaxValue, anyD = float.MaxValue;
            foreach (var cell in floor)
            {
                float dx = cell.x - at.x, dz = cell.z - at.z, d = dx * dx + dz * dz;
                if (d < anyD) { anyD = d; any = cell; }
                if (d < levelD && Mathf.Abs(cell.y - at.y) < FloorHeightApart) { levelD = d; level = cell; }
            }
            string atLevel = levelD < float.MaxValue ? $"nearest walked floor at this height {level:F2}, {Mathf.Sqrt(levelD):F1} m across" : "no walked floor at this height";
            return $"{atLevel}; nearest at any height {any:F2}, {Mathf.Sqrt(anyD):F1} m across, {any.y - at.y:+0.0;-0.0} m up";
        }

        private static bool Under(Vector3 at)
        {
            if (SiegeMap.Walkable == null || SiegeMap.Walkable.Count == 0) return false;
            // Again if the floor's been walked again since.
            if (float.IsNaN(lowestFloor) || lowestFloorOf != SiegeMap.Walkable.Count)
            {
                lowestFloor = SiegeMap.Walkable.Min(p => p.y);
                lowestFloorOf = SiegeMap.Walkable.Count;
            }
            return at.y < lowestFloor - UnderTheFloor;
        }
    }
}
