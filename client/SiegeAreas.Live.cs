using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.Hideout;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HideoutSiege
{
    /// <summary>
    /// The rooms our areas have, kept up to date while you're in the hideout, not only as it loads. When an extension room is
    /// built (by you, or by someone else in the shared hideout), an area of ours waiting for one goes into it there and then: it
    /// comes up from where it waited, gets its furniture, and its icon shows. When an area's moved (Hideout Extensions), a room
    /// with one of ours in it can't take it; and one of ours not built yet that finds another area moved into its room (a move
    /// made in another game, say) leaves it to wait for an empty one. The rooms file is kept as they change, so the siege's
    /// copy of the hideout and the other players' games put each in the same room.
    /// </summary>
    internal static partial class SiegeAreas
    {
        private static readonly AccessTools.FieldRef<AreaWorldPanel, bool> firstPerson = AccessTools.FieldRefAccess<AreaWorldPanel, bool>("_firstPersonMode");
        private static readonly AccessTools.FieldRef<AreaWorldPanel, bool> iconActive = AccessTools.FieldRefAccess<AreaWorldPanel, bool>("_isActive");
        private static readonly AccessTools.FieldRef<AreaWorldPanel, float> iconAlpha = AccessTools.FieldRefAccess<AreaWorldPanel, float>("_targetIconAlpha");

        private static MethodInfo standsAt, rehome;
        private static bool recheckWanted;
        private static float recheckAt;
        private static string recheckWhy;

        // ---- Hideout Extensions ----

        /// <summary>Once, with every plugin loaded: told when a room's built or an area's moved, and asked before one's put down.</summary>
        internal static void Hook()
        {
            var api = SiegeRooms.Api();
            if (api == null) return;
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
            try
            {
                standsAt = api.GetMethod("StandsAt", flags, null, new[] { typeof(HideoutArea) }, null);
                rehome = api.GetMethod("Rehome", flags, null, new[] { typeof(HideoutArea) }, null);
                var built = api.GetEvent("RoomReady", flags);
                if (built != null)
                    built.AddEventHandler(null, Delegate.CreateDelegate(built.EventHandlerType, typeof(SiegeAreas).GetMethod(nameof(RoomReady), BindingFlags.NonPublic | BindingFlags.Static)));
                var moved = api.GetEvent("AreasMoved", flags);
                if (moved != null && moved.EventHandlerType == typeof(Action)) moved.AddEventHandler(null, (Action)AreasMoved);
                var ask = api.GetField("CanPutDown", flags);
                if (ask != null && ask.FieldType == typeof(Func<string, Vector3, string>)) ask.SetValue(null, (Func<string, Vector3, string>)CanPutDown);
                Plugin.Log.LogInfo(standsAt != null && moved != null && ask != null
                    ? "[areas] Hideout Extensions: the siege's areas get a room as soon as one's built, and keep it to themselves."
                    : "[areas] Hideout Extensions: an older version; the siege's areas still get a room when one's built, but moves into their rooms aren't stopped (update it).");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[areas] Couldn't hook Hideout Extensions' rooms and moves: " + e.Message); }
        }

        // (ExtensionRoom, as an object: the event's handler type takes it.)
        private static void RoomReady(object room) => RecheckSoon("an extension room is in");

        private static void AreasMoved() => RecheckSoon("an area moved");

        // Picking rooms for the siege's copy of the hideout.
        private static bool forCopy;

        /// <summary>
        /// Where an area stands, as the floor under its icon: where Hideout Extensions has moved it (or will, once the game's given it
        /// its data). In a siege, and for its copy of the hideout, where it is, as before: there each player's game would go by its own
        /// layout file (a guest's isn't the host's), and the room each area keeps is what makes them agree.
        /// </summary>
        private static Vector3 StandsAt(HideoutArea area)
        {
            if (forCopy || SiegeLauncher.InSiege)
            {
                // Where it shows (its icon), as the hideout counts it: an area's root can be somewhere else altogether, and the
                // West hall looked taken in the invasion's copy when it was empty in the hideout.
                var at = area._areaIconPoint != null ? area._areaIconPoint : area.transform;
                return new Vector3(at.position.x, area.transform.position.y, at.position.z);
            }
            if (standsAt != null)
                try { return (Vector3)standsAt.Invoke(null, new object[] { area }); }
                catch (Exception) { }
            var icon = area._areaIconPoint != null ? area._areaIconPoint : area.transform;
            return new Vector3(icon.position.x, area.transform.position.y, icon.position.z);
        }

        private static bool Inside(SiegeRooms.Shape room, Vector3 point) =>
            room != null && point.x >= room.Min.x && point.x <= room.Max.x && point.z >= room.Min.y && point.z <= room.Max.y;

        private static SiegeRooms.Shape RoomAt(Vector3 point) => SiegeRooms.Shapes().FirstOrDefault(r => Inside(r, point));

        private static EAreaType? TypeOf(HideoutArea area) => area?.Data?.Template != null ? area.Data.Template.Type : area?.AreaTemplate != null ? area.AreaTemplate.Type : (EAreaType?)null;

        // Asked by Hideout Extensions as an area's put down: one of ours keeps its room to itself, and goes only into one with nothing in it.
        private static string CanPutDown(string key, Vector3 point)
        {
            try
            {
                if (SiegeLauncher.InSiege) return null;
                var room = RoomAt(point);
                // One of ours goes from room to room, and only into one it can have (not the corridor, the tunnel or a range).
                bool ours = int.TryParse(key, out int mine) && Ours((EAreaType)mine);
                if (ours && room == null) return Loc.T("areas.needsRoom", Name((EAreaType)mine));
                if (ours && !Fits(room)) return Loc.T("areas.notThatRoom", Name((EAreaType)mine), room.Name);
                if (room == null) return null;
                foreach (var pair in PartOf)
                {
                    if (pair.Value == null || Roomless.Contains(pair.Key) || ((int)pair.Key).ToString() == key) continue;
                    if (Inside(room, StandsAt(pair.Value))) return Loc.T("areas.roomTaken", Name(pair.Key));
                }
                if (int.TryParse(key, out int moving) && Ours((EAreaType)moving))
                {
                    var other = Object.FindObjectsOfType<HideoutArea>(true)
                        .FirstOrDefault(a => a != null && TypeOf(a) is EAreaType type && (int)type != moving && !(Ours(type) && Roomless.Contains(type)) && Inside(room, StandsAt(a)));
                    if (other != null)
                    {
                        var type = TypeOf(other).Value;
                        return Loc.T("areas.roomNotEmpty", Name((EAreaType)moving), Ours(type) ? Name(type) : SharedHideout.AreaName((int)type));
                    }
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[areas] Couldn't check the room an area's going into: " + e.Message); }
            return null;
        }

        // ---- the check ----

        /// <summary>The rooms looked at again in a moment (a few things that ask at once are one look).</summary>
        internal static void RecheckSoon(string why)
        {
            if (!recheckWanted) recheckWhy = why;
            recheckWanted = true;
            recheckAt = Time.realtimeSinceStartup + .1f;
        }

        // Every frame.
        private static void LiveTick()
        {
            if (SharedLayouts.RoomsWritten()) RecheckSoon("someone else changed which rooms the areas have");
            if (!recheckWanted || Time.realtimeSinceStartup < recheckAt) return;
            recheckWanted = false;
            try { Recheck(recheckWhy); }
            catch (Exception e) { Plugin.Log.LogWarning("[areas] Couldn't look at the rooms again: " + e); }
        }

        private static void Recheck(string why)
        {
            if (SiegeRooms.Api() == null || SiegeLauncher.InSiege) return;
            if (!Singleton<GameWorld>.Instantiated || !(Singleton<GameWorld>.Instance is HideoutGameWorld) || !Singleton<HideoutRepresentation>.Instantiated) return;
            // Not yet in this scene (it's loading), or it's gone.
            if (PartOf.Count == 0 || PartOf.Values.Any(p => p == null)) return;
            var rep = Singleton<HideoutRepresentation>.Instance;
            var all = Object.FindObjectsOfType<HideoutArea>(true).Where(a => a != null).ToList();
            var library = all.FirstOrDefault(a => a.AreaTemplate != null && a.AreaTemplate.Type == EAreaType.Library && !a.name.StartsWith("Hideout Siege area"));
            var lost = new List<EAreaType>();
            var got = new List<(EAreaType Type, SiegeRooms.Shape Room)>();
            var handMoved = new List<(EAreaType Type, SiegeRooms.Shape Room)>();
            // One of ours moved with Hideout Extensions into another room (CanPutDown let it): that room's its own now, and it
            // stands there as it would have been put in it, so every game and the siege's copy agree where it is.
            foreach (var type in All)
            {
                if (!PartOf.TryGetValue(type, out var part) || Roomless.Contains(type) || !ShapeOf.TryGetValue(type, out var had)) continue;
                var now = RoomAt(StandsAt(part));
                if (now == null || (now.Id ?? now.Name) == (had?.Id ?? had?.Name) || !Fits(now)) continue;
                var d = rep.AreaDatas.FirstOrDefault(x => x.Template.Type == type);
                if (d == null) continue;
                Plugin.Log.LogInfo($"[areas] {(int)type} was moved from the {had?.Name} into the {now.Name}.");
                GiveRoom(type, part, now, d, library);
                handMoved.Add((type, now));
            }
            // One of ours not built yet, in a room another area's been moved into: out, to wait for an empty one. (A built one
            // stays: it's never moved from under you. Moves into its room are refused here; one made in another game first
            // can still come in.)
            foreach (var type in All)
            {
                if (!PartOf.TryGetValue(type, out var part) || Roomless.Contains(type) || !ShapeOf.ContainsKey(type)) continue;
                var d = rep.AreaDatas.FirstOrDefault(x => x.Template.Type == type);
                if (d == null || d.CurrentLevel > 0) continue;
                var room = RoomAt(StandsAt(part));
                if (room == null) continue;
                var other = all.FirstOrDefault(a => a != part && !(TypeOf(a) is EAreaType t && Ours(t) && Roomless.Contains(t)) && Inside(room, StandsAt(a)));
                if (other == null) continue;
                Plugin.Log.LogInfo($"[areas] {(int)type} leaves the {room.Name}: {other.name} is in it now.");
                if (library != null) MoveOut(type, part, library, d);
                lost.Add(type);
            }
            // Ours waiting for a room: an empty one, if there's one now (ours that have a room count as in it).
            var waiting = All.Where(t => Roomless.Contains(t) && PartOf.ContainsKey(t)).ToList();
            if (waiting.Count > 0)
                foreach (var pair in Pick(waiting, true))
                {
                    var d = rep.AreaDatas.FirstOrDefault(x => x.Template.Type == pair.Key);
                    if (d == null) continue;
                    GiveRoom(pair.Key, PartOf[pair.Key], pair.Value, d, library);
                    got.Add((pair.Key, pair.Value));
                }
            if (lost.Count == 0 && got.Count == 0 && handMoved.Count == 0) return;
            Keep(ShapeOf.Where(p => !Roomless.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value));
            Physics.SyncTransforms();
            ExtensionsLookAgain();
            Plugin.Log.LogInfo($"[areas] Rooms looked at again ({why}): {string.Join("; ", got.Concat(handMoved).Select(g => $"{(int)g.Type} goes in the {g.Room.Name}").Concat(lost.Select(l => $"{(int)l} waits for a room")))}.");
            foreach (var g in got.Where(g => !lost.Contains(g.Type))) Tell(Loc.T("areas.gotRoom", Name(g.Type), g.Room.Name));
            foreach (var l in lost.Where(l => !got.Any(g => g.Type == l))) Tell(Loc.T("areas.lostRoom", Name(l)));
        }

        private static void Tell(string text)
        {
            try { EFT.Communications.NotificationManager.DisplayMessageNotification(text); }
            catch (Exception e) { Plugin.Log.LogWarning("[areas] Couldn't say: " + e.Message); }
        }

        // As Place puts it in a room, for one that's in the scene already (waiting below the floor).
        private static void GiveRoom(EAreaType type, HideoutArea part, SiegeRooms.Shape room, AreaData d, HideoutArea library)
        {
            var (where, facing) = SiegeFurnish.Pose(type, room);
            float iconUp = part._areaIconPoint != null ? part._areaIconPoint.position.y - part.transform.position.y
                : library != null && library._areaIconPoint != null ? library._areaIconPoint.position.y - library.transform.position.y : 2f;
            part.transform.SetPositionAndRotation(where, facing);
            if (part._areaIconPoint != null) part._areaIconPoint.position = where + Vector3.up * iconUp;
            int things = part.transform.Find("Hideout Siege furniture") == null ? SiegeFurnish.Build(type, part) : 0;
            if (part._areaCamera != null)
            {
                part._areaCamera.LookAt = null;
                part._areaCamera.Follow = null;
                Vector3 from = part.transform.TransformPoint(new Vector3(-1.2f, 2.1f, -3.6f));
                part._areaCamera.transform.SetPositionAndRotation(from, Quaternion.LookRotation(where + Vector3.up * .6f - from));
            }
            if (part._trigger != null) part._trigger.transform.position = where + Vector3.up * 1f;
            ShapeOf[type] = room;
            Roomless.Remove(type);
            Moved(part, d);
            Plugin.Log.LogInfo($"[areas] {(int)type} goes in the {room.Name} now, at {where:F1}, with {things} things.");
        }

        // As Place keeps one that has no room: out of sight below the floor, the Library's view in its camera.
        private static void MoveOut(EAreaType type, HideoutArea part, HideoutArea library, AreaData d)
        {
            Vector3 where = library.transform.position + Vector3.down * 300f;
            float iconUp = part._areaIconPoint != null ? part._areaIconPoint.position.y - part.transform.position.y : 2f;
            part.transform.SetPositionAndRotation(where, library.transform.rotation);
            if (part._areaIconPoint != null) part._areaIconPoint.position = where + Vector3.up * iconUp;
            if (part._trigger != null) part._trigger.transform.position = where + Vector3.up * 1f;
            if (part._areaCamera != null && library._areaCamera != null)
                part._areaCamera.transform.SetPositionAndRotation(library._areaCamera.transform.position, library._areaCamera.transform.rotation);
            ShapeOf.Remove(type);
            Roomless.Add(type);
            Moved(part, d);
        }

        // After it's been put somewhere new: Hideout Extensions starts its moves from here, the game's culling finds it, and its
        // status and icon follow (locked and hidden with no room; as the game has them with one).
        private static void Moved(HideoutArea part, AreaData d)
        {
            if (rehome != null)
                try { rehome.Invoke(null, new object[] { part }); }
                catch (Exception e) { Plugin.Log.LogWarning("[areas] Hideout Extensions: " + (e.InnerException?.Message ?? e.Message)); }
            if (CullingManager.Instance != null)
                foreach (var culled in part.GetComponentsInChildren<CullingObject>(true))
                    if (culled != null) try { CullingManager.Instance.UpdateSphere(culled); } catch (Exception) { }
            d.DecideStatus(d.CurrentLevel);
            d.IconStatusUpdated.Invoke();
            // The icon's own fade is only set again when the view changes: set as the game would for what it is now.
            foreach (var panel in Object.FindObjectsOfType<AreaWorldPanel>(true))
            {
                if (panel == null || panel.Data != d) continue;
                if (!Locked(d.Template.Type) && !firstPerson(panel)) iconAlpha(panel) = iconActive(panel) ? 1f : 0f;
            }
        }
    }
}
