using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using System.Text.Json.Nodes;
using SPTushonka.Common.Http;
using UnityEngine;
using System.Reflection;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    /// <summary>
    /// The Barracks (a room of the siege's, with Hideout Extensions) and PIT Fireteams: with it built, every teammate you've
    /// hired defends the hideout in an invasion, not only the ones set to join your raids, and they start the siege there.
    /// PIT brings into your group, before a raid, the teammates it has down as joining you: for a siege with the Barracks
    /// built, that's all of them.
    /// </summary>
    internal static class SiegeBarracks
    {
        private static bool patched;

        /// <summary>Once, a moment after the game's started (PIT Fireteams loads after this mod).</summary>
        internal static void PatchLater()
        {
            if (patched || Time.frameCount < 30) return;
            patched = true;
            SiegeCompat.QuietHunts();
            var target = AccessTools.Method(AccessTools.TypeByName("pitTeam.Patches.SyntheticTeammateAutoJoinLoader"), "LoadAutoJoinAccountIds");
            if (target == null) return;
            try
            {
                new EveryonePatch(target).Enable();
                Plugin.Log.LogInfo("[compat] PIT Fireteams: with the Barracks built, all your teammates come to defend the hideout.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[compat] Couldn't hook PIT Fireteams' teammates for the Barracks: " + e.Message); }
            // Teammates you've let go of: out of the group on the raid screen, and out of a siege's squad.
            try
            {
                var ensure = AccessTools.Method(AccessTools.TypeByName("pitTeam.Patches.SyntheticTeammateAutoJoinLoader"), "EnsureLoaded");
                if (ensure != null) new DropGonePatch(ensure).Enable();
                var start = AccessTools.Method(AccessTools.TypeByName("pitTeam.Patches.RaidStartPatch"), "PatchPostfix");
                if (start != null) new SpawnOnlyMatesPatch(start).Enable();
            }
            catch (Exception e) { Plugin.Log.LogWarning("[compat] Couldn't hook PIT Fireteams' group for teammates you've let go: " + e.Message); }
            var store = AccessTools.Method(AccessTools.TypeByName("pitTeam.Modules.InteractableObjects"), "StoreEquipment", new[] { typeof(Profile) });
            if (store == null) return;
            try
            {
                new IssueGunPatch(store).Enable();
                issuing = true;
                Plugin.Log.LogInfo("[compat] PIT Fireteams: a teammate who comes to a siege with no gun is given the hideout's spare shotgun.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[compat] Couldn't hook PIT Fireteams' teammates' gear: " + e.Message); }
        }

        // MP-133 (its standard build, from the game's presets) and 12/70 7mm buckshot: cheap, and deadly at the hideout's ranges.
        private const string Shotgun = "54491c4f4bdc2db1078b4568", Buckshot = "560d5e524bdc2d25448b4571";
        private const int SpareStacks = 2;
        private static bool issuing;

        /// <summary>
        /// The spare shotgun's and its shells' models, loaded with the attackers' gear on the siege's loading screen: PIT Fireteams
        /// has loaded a teammate's models by the time one's given it, and a bot made with gear that isn't loaded never starts.
        /// </summary>
        internal static IEnumerable<ResourceKey> Prefabs()
        {
            if (!issuing) yield break;
            var keys = new List<ResourceKey>();
            try
            {
                var factory = Singleton<ItemFactory>.Instance;
                foreach (var item in factory.GetPresetItem(Shotgun).GetAllItems().Concat(new[] { factory.CreateItem(MongoID.Generate(), Buckshot, null) }))
                    keys.AddRange(item.Template.AllResources);
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] The spare shotgun's models: " + e.Message); }
            foreach (var key in keys) if (key != null && !string.IsNullOrEmpty(key.path)) yield return key;
        }

        /// <summary>
        /// PIT Fireteams keeps a teammate's gear between raids, and one who died comes back with only what PIT gives back: often no
        /// gun at all. A bot only starts once it has a gun in its hands, so PIT gave up on him after 8 seconds and took him away
        /// again (you saw him for a moment). Called by PIT with his profile just before he's made, so it's on him from the
        /// start (and seen by everyone in co-op): the hideout's spare shotgun, loaded, and shells in his pockets. PIT counts it
        /// as his own gear from then on.
        /// </summary>
        private static void IssueGun(Profile profile)
        {
            if (SiegeLauncher.Selected) GiveSpare(profile);
        }

        private sealed class IssueGunPatch : TargetedPatch
        {
            internal IssueGunPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static void Prefix(Profile profile) => IssueGun(profile);
        }

        /// <summary>The hideout's spare shotgun and shells, onto a profile with no gun. Whether he's got a gun now.</summary>
        internal static bool GiveSpare(Profile profile)
        {
            try
            {
                var equipment = profile?.Inventory?.Equipment;
                if (equipment == null) return false;
                if (SiegeDirector.Armed(profile)) return true;
                var factory = Singleton<ItemFactory>.Instance;
                if (!(factory.GetPresetItem(Shotgun) is Weapon gun) || !(gun.GetCurrentMagazine() is Magazine tube))
                {
                    Plugin.Log.LogWarning($"[siege] {profile.Nickname} came with no gun, and the game has no standard MP-133 to give him.");
                    return false;
                }
                Fill(factory, tube, tube.MaxCount);
                if (gun.Chambers.Length > 0 && gun.Chambers[0].ContainedItem == null) gun.Chambers[0].Add(Shells(factory, 1), false);
                var put = equipment.GetSlot(EquipmentSlot.FirstPrimaryWeapon).Add(gun, false);
                if (put.Failed)
                {
                    Plugin.Log.LogWarning($"[siege] {profile.Nickname} came with no gun, and the spare shotgun wouldn't go on him: {put.Error}");
                    return false;
                }
                int spare = 0, stacks = 0;
                if (equipment.GetSlot(EquipmentSlot.Pockets).ContainedItem is CompoundItem pockets)
                    foreach (var grid in pockets.Grids)
                        while (stacks < SpareStacks)
                        {
                            var stack = Shells(factory, 0);
                            var at = grid.FindFreeSpace(stack);
                            if (at == null || grid.Add(stack, at, false).Failed) break;
                            stacks++;
                            spare += stack.StackObjectsCount;
                        }
                Plugin.Log.LogInfo($"[siege] {profile.Nickname} came with no gun: he's given the hideout's spare MP-133, loaded, and {spare} shells in his pockets.");
                return true;
            }
            catch (Exception e) { Plugin.Log.LogWarning($"[siege] Couldn't give {profile?.Nickname} the spare shotgun: {e.Message}"); return false; }
        }

        // A stack of buckshot: as many as asked, or a full stack.
        private static Item Shells(ItemFactory factory, int count)
        {
            var shells = factory.CreateItem(MongoID.Generate(), Buckshot, null);
            shells.StackObjectsCount = count > 0 ? Mathf.Min(count, shells.StackMaxSize) : shells.StackMaxSize;
            return shells;
        }

        private static void Fill(ItemFactory factory, Magazine tube, int count)
        {
            for (int tries = 0; tries < 5 && tube.Count < count; tries++)
                if (tube.Cartridges.Add(Shells(factory, count - tube.Count), false).Failed) return;
        }

        // Every teammate id ever seen on your roster this session: one that's gone from it since has been let go of.
        private static readonly HashSet<string> everMate = new HashSet<string>();
        // Ones PIT still has down to join you (or in the group from before) that aren't on the roster any more.
        private static readonly HashSet<string> gone = new HashSet<string>();

        /// <summary>Your PIT teammates as the server has them now, or null if it couldn't be asked.</summary>
        private static List<string> Roster()
        {
            if (!SiegeCompat.PitInstalled) return null;
            try
            {
                var json = Json.Parse(RequestHandler.GetJson("/singleplayer/pitfireteam/teammates") ?? "null");
                var list = json as JsonArray ?? (json as JsonObject)?["data"] as JsonArray;
                if (list == null) return null;
                var ids = new List<string>();
                foreach (var t in list)
                {
                    string id = (t as JsonObject)?["Aid"]?.ToString();
                    if (!string.IsNullOrEmpty(id) && !ids.Contains(id)) ids.Add(id);
                }
                foreach (var id in everMate) if (!ids.Contains(id)) gone.Add(id);
                foreach (var id in ids) { everMate.Add(id); gone.Remove(id); }
                return ids;
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't read your PIT teammates: " + e.Message); return null; }
        }

        private static void Everyone(ref IReadOnlyList<string> __result)
        {
            try
            {
                var roster = Roster();
                if (roster == null) return;
                var all = new List<string>(__result ?? Array.Empty<string>());
                // PIT keeps the ids of the ones set to join you even after they've been let go of: asked for in a raid, the
                // whole squad fails ("Selected follower profiles missing") and none of them come.
                foreach (var id in all) if (!roster.Contains(id)) gone.Add(id);
                int dropped = all.RemoveAll(id => !roster.Contains(id));
                if (dropped > 0) Plugin.Log.LogInfo($"[siege] PIT Fireteams: {dropped} teammates you've let go of are out of your group.");
                if (SiegeLauncher.Selected && SiegeDoorUpgrades.BarracksBuilt())
                {
                    int before = all.Count;
                    foreach (var id in roster) if (!all.Contains(id)) all.Add(id);
                    if (all.Count > before) Plugin.Log.LogInfo($"[siege] The Barracks: {all.Count - before} more teammates come to defend the hideout ({all.Count} in all).");
                }
                __result = all;
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't bring all your teammates for the Barracks: " + e.Message); }
        }

        private sealed class EveryonePatch : TargetedPatch
        {
            internal EveryonePatch(MethodBase target) : base(target) { }

            [PatchPostfix]
            private static void Postfix(ref IReadOnlyList<string> __result) => Everyone(ref __result);
        }

        // After PIT's put the group together for the raid screen: the ones let go of taken out of it (PIT only ever adds to it,
        // so a teammate deleted at the menu stayed in the group and on the screen until the game was restarted).
        private static void DropGone(EFT.UI.Matchmaker.MatchmakerPlayersController controller)
        {
            try
            {
                if (gone.Count == 0) return;
                int dropped = 0;
                var field = AccessTools.Field(AccessTools.TypeByName("pitTeam.Patches.MainMenuControllerPatch"), "GroupPlayers");
                if (field?.GetValue(null) is List<EFT.UI.Matchmaker.RaidPlayer> group) dropped += group.RemoveAll(p => p != null && gone.Contains(p.AccountId));
                var shown = controller?.GroupPlayers;
                if (shown != null)
                    for (int i = shown.Count - 1; i >= 0; i--)
                        if (shown[i] != null && gone.Contains(shown[i].AccountId)) { shown.RemoveAt(i); dropped++; }
                if (dropped > 0) Plugin.Log.LogInfo($"[siege] PIT Fireteams: took {dropped} teammates you've let go of off the raid screen.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't take teammates you've let go of out of the group: " + e.Message); }
        }

        private sealed class DropGonePatch : TargetedPatch
        {
            internal DropGonePatch(MethodBase target) : base(target) { }

            [PatchPostfix]
            private static void Postfix(EFT.UI.Matchmaker.MatchmakerPlayersController controller) => DropGone(controller);
        }

        // As the raid starts (PIT's list of who to bring has just been made): only teammates still on your roster. One that
        // isn't would fail the whole squad.
        private static void SpawnOnlyMates()
        {
            try
            {
                var field = AccessTools.Field(AccessTools.TypeByName("pitTeam.Utils.SpawnHelper"), "spawnMemberIds");
                if (!(field?.GetValue(null) is List<string> ids) || ids.Count == 0) return;
                var roster = Roster();
                if (roster == null) return;
                var dropped = ids.Where(id => !roster.Contains(id)).ToList();
                if (dropped.Count == 0) return;
                ids.RemoveAll(id => !roster.Contains(id));
                Plugin.Log.LogInfo($"[siege] PIT Fireteams: {string.Join(", ", dropped)} aren't your teammates any more, so they're not brought ({ids.Count} are).");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't check PIT's squad against your teammates: " + e.Message); }
        }

        private sealed class SpawnOnlyMatesPatch : TargetedPatch
        {
            internal SpawnOnlyMatesPatch(MethodBase target) : base(target) { }

            [PatchPostfix]
            private static void Postfix() => SpawnOnlyMates();
        }

        /// <summary>As the siege's first preparation starts, on the host: your PIT teammates are moved into the Barracks.</summary>
        internal static void MusterIn()
        {
            try
            {
                // The room the Barracks area is in (chosen the same way as in the hideout), and the places in it where they
                // stand about in the hideout: where the area is now, if it's been moved.
                var room = SiegeAreas.ShapeHere(SiegeAreas.Barracks);
                if (room == null || Net.IsClient) return;
                var spots = SiegeFurnish.Spots(SiegeAreas.Barracks, room);
                if (spots.Count == 0) return;
                var mates = Singleton<GameWorld>.Instance?.AllAlivePlayersList?.Where(p => p != null && p.IsAI && SiegeCompat.PitFollower(p)).ToList();
                if (mates == null || mates.Count == 0) return;
                for (int i = 0; i < mates.Count; i++)
                {
                    var bot = mates[i].AIData?.BotOwner;
                    if (bot == null) continue;
                    // More of them than places: the next ones a little to the side of the same places.
                    var (at, facing) = spots[i % spots.Count];
                    Vector3 spot = at + Vector3.Cross(Vector3.up, facing).normalized * .7f * (i / spots.Count);
                    if (UnityEngine.AI.NavMesh.SamplePosition(spot, out var hit, 1.5f, UnityEngine.AI.NavMesh.AllAreas)) SiegeMoves.Put(bot, hit.position);
                }
                Plugin.Log.LogInfo($"[siege] {mates.Count} of your teammates start in the Barracks.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't put your teammates in the Barracks: " + e.Message); }
        }
    }
}

namespace HideoutSiege
{
    // Another mod's bot placement (ABPS) sets the most bots in a raid to none on the siege's map, as there's nowhere on it
    // for its own: PIT Fireteams' teammates come in through the game's spawner, which then never let them start. In a
    // siege it's 30 at least.
    internal sealed class SiegeBotCapPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(EFT.BotsController), nameof(EFT.BotsController.SetSettings));

        internal const int Least = 30;

        [PatchPrefix]
        private static void Prefix(ref int maxCount)
        {
            if (!SiegeLauncher.Selected || maxCount >= Least) return;
            Plugin.Log.LogInfo($"[compat] The most bots in the siege was set to {maxCount}: {Least} instead, so your teammates can come.");
            maxCount = Least;
        }

        /// <summary>As the siege starts, in case it was set after: not under 30.</summary>
        internal static void Check()
        {
            try
            {
                var bots = Comfort.Common.Singleton<IBotGame>.Instantiated ? Comfort.Common.Singleton<IBotGame>.Instance.BotsController : null;
                if (bots == null || bots._maxCount >= Least) return;
                Plugin.Log.LogInfo($"[compat] The most bots in the siege was {bots._maxCount}: {Least} instead.");
                bots._maxCount = Least;
                bots._botSpawner?.SetMaxBots(Least);
                bots.ZonesLeaveController?.SetMaxBots(Least);
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("[compat] Couldn't raise the siege's bot limit: " + e.Message); }
        }
    }
}
