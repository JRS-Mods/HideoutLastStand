using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>
    /// The dead where nobody can get to them: an attacker shot in the tunnel, past the cultist gate or in the cultist room
    /// (all kept from players), or who ended up off the hideout's floor, couldn't be looted (a report, 2026-12-13). Once his
    /// body has settled, it's laid on the nearest floor a player can reach, just this side of where he fell; what's lying loose
    /// in those places goes the same way. Each game moves its own copies, the same way.
    /// </summary>
    internal static class SiegeBodies
    {
        private const float LookEvery = 1f, Apart = .8f, Furthest = 6f, LooseSettledFor = 2f;
        private static float nextLook;
        private static readonly HashSet<LootItem> done = new HashSet<LootItem>();
        // Where they've been laid this siege, so they aren't laid on top of each other.
        private static readonly List<Vector3> laid = new List<Vector3>();
        private static readonly Dictionary<LootItem, float> stillSince = new Dictionary<LootItem, float>();
        private static bool warned;

        internal static void Reset()
        {
            done.Clear();
            laid.Clear();
            stillSince.Clear();
            warned = false;
        }

        internal static void Update()
        {
            if (!SiegeLauncher.InSiege || SiegeState.Phase == SiegePhase.None || Time.time < nextLook) return;
            nextLook = Time.time + LookEvery;
            if (!Singleton<GameWorld>.Instantiated || SiegeMap.Walkable.Count == 0) return;
            try
            {
                var list = Singleton<GameWorld>.Instance.LootList;
                for (int i = 0; i < list.Count; i++)
                {
                    if (!(list[i] is LootItem loot) || loot == null || loot is StationaryWeapon || done.Contains(loot)) continue;
                    if (loot is Corpse body) Body(body);
                    else Loose(loot);
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Bodies out of reach: " + e.Message); nextLook = Time.time + 10f; }
        }

        private static void Body(Corpse body)
        {
            // Not while it's still falling: the game's own ragdoll would only carry on from where it was.
            if (body.Ragdoll != null && !body.Ragdoll._isPhysicsDone) return;
            var pelvis = body.TrackableTransform != null ? body.TrackableTransform : body.transform;
            Vector3 at = pelvis.position;
            // Behind the tunnel's wall: nobody shot him, and it's still there between. Looked at again once it's down.
            if (SiegeEntries.InTunnel(at) && !SiegeEntries.TunnelOpen) return;
            var way = SiegeEntries.WayOut(at);
            if (way == null && SiegeNoGo.Reachable(at)) { done.Add(body); return; }
            done.Add(body);
            if (!pelvis.IsChildOf(body.transform))
            {
                Plugin.Log.LogWarning($"[siege] A body {way?.What ?? "off the floor"} at {at:F2}: its bones aren't under it, so it's left there.");
                return;
            }
            Lay(body, at, way?.To ?? at, way?.What ?? "off the hideout's floor", "A body");
        }

        private static void Loose(LootItem loot)
        {
            Vector3 at = loot.transform.position;
            var way = SiegeEntries.WayOut(at);
            if (way == null) return;
            // Only once it's lying still.
            var rigid = loot.GetComponent<Rigidbody>();
            if (rigid != null && !rigid.isKinematic && !rigid.IsSleeping())
            {
                stillSince.Remove(loot);
                return;
            }
            if (!stillSince.TryGetValue(loot, out float since)) { stillSince[loot] = Time.time; return; }
            if (Time.time - since < LooseSettledFor) return;
            done.Add(loot);
            stillSince.Remove(loot);
            Lay(loot, at, way.Value.To, way.Value.What, "Something lying loose (" + (loot.Item?.TemplateId.ToString() ?? loot.name) + ")");
        }

        // Moves it whole (its bones, the gun in its hand) so its lowest part rests on the floor nearest the way out.
        private static void Lay(LootItem what, Vector3 at, Vector3 towards, string where, string name)
        {
            Vector3? spot = null;
            float best = Furthest * Furthest;
            var floor = SiegeMap.Walkable;
            for (int i = 0; i < floor.Count; i++)
            {
                Vector3 cell = floor[i];
                if (Mathf.Abs(cell.y - towards.y) > 1.5f) continue;
                float d = (cell - towards).sqrMagnitude;
                if (d >= best || !SiegeNoGo.Reachable(cell + Vector3.up * .1f)) continue;
                bool crowded = false;
                foreach (var p in laid) if ((p - cell).sqrMagnitude < Apart * Apart) { crowded = true; break; }
                if (crowded) continue;
                best = d;
                spot = cell;
            }
            if (spot == null)
            {
                if (!warned) Plugin.Log.LogWarning($"[siege] {name} {where} at {at:F2}: no floor a player can reach within {Furthest} m of {towards:F2}, so it's left there.");
                warned = true;
                return;
            }
            Vector3 ground = spot.Value;
            if (Physics.Raycast(ground + Vector3.up, Vector3.down, out var hit, 2.5f, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore)) ground = hit.point;
            // As high over the new floor as it lay over the old one, so it lies just as it settled. Going by its meshes'
            // bounds left a body floating (a body's skinned bounds reach well below it, 2026-12-13).
            float lift;
            var under = FloorUnder(what.transform, at);
            if (under.HasValue) lift = ground.y - under.Value;
            else
            {
                // No floor found under it (fallen through): its lowest bone a little over the floor.
                float lowest = float.MaxValue;
                foreach (var t in what.GetComponentsInChildren<Transform>()) lowest = Mathf.Min(lowest, t.position.y);
                lift = ground.y + .06f - (lowest == float.MaxValue ? at.y - .2f : lowest);
            }
            Vector3 shift = new Vector3(ground.x - at.x, lift, ground.z - at.z);
            var rigid = what.GetComponent<Rigidbody>();
            what.transform.position += shift;
            if (rigid != null) { rigid.position = what.transform.position; if (!rigid.isKinematic) rigid.velocity = Vector3.zero; }
            Physics.SyncTransforms();
            laid.Add(spot.Value);
            Plugin.Log.LogInfo($"[siege] {name} {where} at {at:F2}, out of a player's reach: laid at {ground:F2} to be looted ({(under.HasValue ? $"floor under it was {under.Value:F2}" : "no floor under it")}).");
        }

        // The floor under a point, not counting the thing itself.
        private static float? FloorUnder(Transform self, Vector3 at)
        {
            var hits = Physics.RaycastAll(at + Vector3.up * .5f, Vector3.down, 3f, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore);
            float? best = null;
            float nearest = float.MaxValue;
            foreach (var h in hits)
            {
                if (h.collider == null || h.collider.transform.IsChildOf(self) || h.distance >= nearest) continue;
                nearest = h.distance;
                best = h.point.y;
            }
            return best;
        }
    }
}
