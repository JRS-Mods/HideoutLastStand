using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Comfort.Common;
using Diz.LanguageExtensions;
using EFT;
using EFT.Hideout;
using EFT.InventoryLogic;
using HarmonyLib;
using SPTushonka.Common.Http;
using UnityEngine;
using Grid = EFT.InventoryLogic.Grid;
using Object = UnityEngine.Object;
using System.Reflection;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    /// <summary>
    /// The shared hideout's weapon racks and gear stands with everyone's things on them. What the others have put there is shown as
    /// copies that can't be touched, built by the same code the game uses for your own; and a place someone else is using is theirs,
    /// first come first served: a mannequin they've dressed (yours on that stand is put away and locked) or the rack cells their gun
    /// covers (nothing of yours can go there). The server says when anyone's things there change, and this game fetches them again.
    /// </summary>
    internal static class SharedRacks
    {
        private sealed class View
        {
            public bool Ok;
            public long Signature;
            public Dictionary<string, AreaView> Areas = new Dictionary<string, AreaView>();
        }

        private sealed class AreaView
        {
            public string Template;
            public List<OwnerView> Owners = new List<OwnerView>();
        }

        private sealed class OwnerView
        {
            public string Owner, Name;
            public JsonType.FlatItem[] Items;
        }

        private static readonly EAreaType[] Kinds = { EAreaType.WeaponStand, EAreaType.WeaponStandSecondary, EAreaType.EquipmentPresetsStand };

        // The server's latest word on everyone's things on the racks, the one the view was fetched for, and the view itself.
        private static long heard, fetchedFor;
        private static bool fetching, dirty;
        private static int generation;
        private static View view;
        private static float nextLook;

        // What's shown now, area by area, with what it was built against: built again only when any of that changes.
        private sealed class Shown
        {
            public HideoutArea Area;
            public HideoutAreaLevel Level;
            public CompoundItem Mine, Box;
            public HideoutAreaStashController Real, Controller;
            public Task Setting;
            public string Key = "";
        }
        private static readonly Dictionary<EAreaType, Shown> shown = new Dictionary<EAreaType, Shown>();

        // The others' places, in this game's own racks and stands: the cells of each grid of yours that someone else's things cover,
        // your mannequins (and the stand slots they're on) that someone else has dressed theirs on.
        private static readonly Dictionary<Grid, List<RectInt>> takenCells = new Dictionary<Grid, List<RectInt>>();
        private static readonly HashSet<Item> takenBodies = new HashSet<Item>();
        private static readonly HashSet<string> takenStands = new HashSet<string>();

        /// <summary>The others' dressed mannequins as last shown, for a siege of the shared hideout to dress them too (SiegeMannequins).</summary>
        internal static CompoundItem RaidStands { get; private set; }

        internal static void Patch()
        {
            try
            {
                new CheckLayoutPostfixPatch(AccessTools.Method(typeof(Grid), nameof(Grid.CheckLayout), new[] { typeof(IntVec2), typeof(LocationInGrid) })).Enable();
                new FindFreeSpacePostfixPatch(AccessTools.Method(typeof(Grid), nameof(Grid.FindFreeSpace), new[] { typeof(Item) })).Enable();
                new CheckConditionsPrefixPatch(AccessTools.Method(typeof(Slot), nameof(Slot.CheckConditions))).Enable();
                new GetSpawnPointPrefixPatch(AccessTools.Method(typeof(HideoutAreaStashController), nameof(HideoutAreaStashController.GetSpawnPoint))).Enable();
                new DisposePrefixPatch(AccessTools.Method(typeof(HideoutAreaStashController), nameof(HideoutAreaStashController.Dispose))).Enable();
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[siege] shared: the others' places on the racks and stands won't be kept free in this game: " + e.Message);
            }
        }

        /// <summary>The server's word on everyone's things on the racks and stands (with each position answer): fetched again when it's new.</summary>
        internal static void Heard(long signature)
        {
            if (signature == 0) return;
            heard = signature;
            if (!fetching && heard != fetchedFor) Fetch();
        }

        private static async void Fetch()
        {
            fetching = true;
            int of = generation;
            View got = null;
            try
            {
                got = await Task.Run(async () =>
                {
                    byte[] answer = await RequestHandler.HttpClient.PostAsync(SiegeIds.RouteSharedRacks, Encoding.UTF8.GetBytes("{}"));
                    string text = answer == null ? null : Encoding.UTF8.GetString(answer);
                    return string.IsNullOrEmpty(text) ? null : Json.Read<View>(text);
                });
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] shared: couldn't fetch the others' things on the racks: " + e.Message); }
            if (of != generation) return;
            fetching = false;
            if (got == null || !got.Ok) return;
            view = got;
            fetchedFor = got.Signature;
            dirty = true;
        }

        /// <summary>Every frame: shown (again) when the view's new or the hideout's racks aren't the ones it was shown on.</summary>
        internal static void Update()
        {
            float now = Time.realtimeSinceStartup;
            if (!dirty && now < nextLook) return;
            // Only in the hideout itself: in a siege (the shared one's defence) there's nothing here to show them on, and the search
            // for the racks cost 50-65 ms every 30 s all through it.
            if (!Interop.IsHideout(Comfort.Common.Singleton<EFT.GameWorld>.Instance)) { nextLook = now + 1f; return; }
            nextLook = now + 1f;
            if (view == null) return;
            var scene = Scene();
            if (!dirty && !Changed(scene)) return;
            dirty = false;
            Show(scene);
        }

        // The hideout's racks and stands, found by a search of the whole scene: done again only if one of them's gone (the hideout
        // loaded again) or now and then, not every second.
        private static readonly List<HideoutArea> rackAreas = new List<HideoutArea>();
        private static float rackAreasAt = -100f;
        private static EFT.GameWorld rackWorld;

        private static List<HideoutArea> RackAreas()
        {
            float now = Time.realtimeSinceStartup;
            bool lost = false;
            foreach (var area in rackAreas) if (area == null) { lost = true; break; }
            // The racks are the game's own areas: they don't come and go during a visit, so they're searched for again only in a new
            // hideout scene or if one's gone (a whole-scene search took 50 ms).
            var world = Comfort.Common.Singleton<EFT.GameWorld>.Instance;
            if (!lost && rackAreas.Count > 0 && Interop.Same(world, rackWorld)) return rackAreas;
            if (rackAreas.Count == 0 && Interop.Same(world, rackWorld) && now - rackAreasAt < 5f) return rackAreas;
            rackAreasAt = now;
            rackWorld = world;
            rackAreas.Clear();
            foreach (var area in Object.FindObjectsOfType<HideoutArea>())
                if (area != null && area.AreaTemplate != null && Kinds.Contains(area.AreaTemplate.Type)) rackAreas.Add(area);
            return rackAreas;
        }

        // The racks and stands in the loaded hideout that something can be shown on: built, with their stash and places for things.
        private static Dictionary<EAreaType, HideoutArea> Scene()
        {
            var found = new Dictionary<EAreaType, HideoutArea>();
            foreach (var area in RackAreas())
            {
                if (area == null || area.AreaTemplate == null || !Kinds.Contains(area.AreaTemplate.Type)) continue;
                if (area.StashController?._areaStash == null || area.CurrentLevel?.StashObjectsSpawnPoints == null || area.CurrentLevel.StashObjectsSpawnPoints.Count == 0) continue;
                found[area.AreaTemplate.Type] = area;
            }
            return found;
        }

        private static bool Changed(Dictionary<EAreaType, HideoutArea> scene)
        {
            foreach (var kind in Kinds)
            {
                scene.TryGetValue(kind, out var area);
                shown.TryGetValue(kind, out var was);
                if (area == null && was == null) continue;
                if (area == null || was == null || was.Area != area || was.Level != area.CurrentLevel || was.Mine != area.StashController._areaStash) return true;
            }
            return false;
        }

        private static void Show(Dictionary<EAreaType, HideoutArea> scene)
        {
            var bodiesBefore = new HashSet<Item>(takenBodies);
            takenCells.Clear();
            takenBodies.Clear();
            takenStands.Clear();
            var said = new List<string>();
            foreach (var kind in Kinds)
            {
                shown.TryGetValue(kind, out var was);
                if (!scene.TryGetValue(kind, out var area))
                {
                    if (was != null) { Retire(was); shown.Remove(kind); }
                    continue;
                }
                var stash = area.StashController;
                var mine = stash._areaStash;
                Built built = null;
                if (view?.Areas != null && view.Areas.TryGetValue(((int)kind).ToString(), out var others))
                {
                    try { built = Make(kind, others, mine); }
                    catch (Exception e) { Plugin.Log.LogWarning($"[siege] shared: couldn't set out the others' things on the {SharedHideout.AreaName((int)kind)}: {e.Message}"); }
                }
                // Their places in your own rack and stand.
                if (built != null)
                {
                    foreach (var grid in mine.Grids)
                        if (built.Cells.TryGetValue(grid.ID, out var cells)) takenCells[grid] = cells;
                    foreach (var slot in mine.Slots)
                        if (built.Stands.Contains(slot.ID))
                        {
                            takenStands.Add(slot.ID);
                            if (slot.ContainedItem != null) takenBodies.Add(slot.ContainedItem);
                        }
                }
                string key = Key(built?.Box);
                // The same things in the same place: what's shown stays (setting them out again is slow, and they'd flicker).
                if (was != null && was.Area == area && was.Level == area.CurrentLevel && was.Mine == mine && was.Key == key) continue;
                if (was != null) Retire(was);
                var record = new Shown { Area = area, Level = area.CurrentLevel, Mine = mine, Real = stash, Box = built?.Box, Key = key };
                shown[kind] = record;
                if (kind == EAreaType.EquipmentPresetsStand) RaidStands = built?.Box;
                if (built?.Box == null) continue;
                try
                {
                    // Started without its stash, so that setting them out is a task of ours: it's never put away half done (SetOut).
                    var controller = new HideoutAreaStashController();
                    controller.Init(null, stash._inventoryController, null, area.AreaTemplate.stashGridStep, area.CurrentLevel.StashObjectsSpawnPoints, stash._mannequinPoses);
                    controller.SetStash(built.Box);
                    record.Controller = controller;
                    record.Setting = controller.UpdateStash().AsManaged();
                    said.Add($"{SharedHideout.AreaName((int)kind)}: {string.Join(", ", built.Whose)}");
                }
                catch (Exception e) { Plugin.Log.LogWarning($"[siege] shared: couldn't show the others' things on the {SharedHideout.AreaName((int)kind)}: {e.Message}"); }
            }
            Hide(bodiesBefore, scene.TryGetValue(EAreaType.EquipmentPresetsStand, out var stands) ? stands.StashController : null, true);
            if (said.Count > 0) Plugin.Log.LogInfo("[siege] shared: the others' things shown on the racks and stands (" + string.Join("; ", said) + ").");
        }

        // What's in a container and where, to tell whether it's the same as what's shown.
        private static string Key(CompoundItem box)
        {
            if (box == null) return "";
            var text = new StringBuilder();
            foreach (var item in box.GetAllItems())
            {
                text.Append(item.Id).Append('@').Append(item.CurrentAddress?.Container?.ID);
                if (item.CurrentAddress is GridItemAddress at && at.LocationInGrid != null) text.Append(':').Append(at.LocationInGrid.x).Append(',').Append(at.LocationInGrid.y).Append(',').Append((int)at.LocationInGrid.r);
                text.Append(';');
            }
            return text.ToString();
        }

        // Your mannequins on a stand someone else has dressed theirs on are put out of sight (and the game's own setting out leaves them
        // out: GetSpawnPointPrefix); back in sight when it's yours again. Their models are only shown or hidden: the game's stand isn't
        // set out again by this, as doing that just before the hideout's put away (leaving, a raid) had its models put away twice,
        // and the game then showed other things' models in their place (in the traders' lists too).
        private static void Hide(HashSet<Item> before, HideoutAreaStashController stand, bool mayRefresh)
        {
            if (stand == null) return;
            bool missing = false;
            foreach (var body in before.Union(takenBodies))
            {
                bool hide = takenBodies.Contains(body);
                if (stand._itemModelDict != null && stand._itemModelDict.TryGetValue(body, out var model) && model != null)
                {
                    try { model.gameObject.SetActive(!hide); } catch (Exception) { }
                }
                else if (!hide) missing = true;
            }
            // Given back while you're here, but the game's already put its model away: set out again, if the stand's not busy setting out.
            if (missing && mayRefresh && stand._itemModelCache != null && stand._itemModelCache.Count == 0) Refresh(stand);
        }

        private static async void Refresh(HideoutAreaStashController controller)
        {
            try { await controller.UpdateStash(); }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] shared: couldn't set out your mannequins again: " + e.Message); }
        }

        // The others' things on one rack put away: stopped, and once it's stopped setting them out (a model half made and put away
        // as it's finished would go back to the game's pool twice), put away.
        private static async void Retire(Shown record)
        {
            var controller = record.Controller;
            var setting = record.Setting;
            record.Controller = null;
            record.Setting = null;
            if (controller == null) return;
            try { controller._cancellationToken?.Cancel(false); } catch (Exception) { }
            if (setting != null && !setting.IsCompleted)
                try { await setting; } catch (Exception) { }
            try { controller.Dispose(); }
            catch (Exception e) { Plugin.Log.LogInfo("[siege] shared: tidying the others' things away: " + e.GetType().Name + " " + e.Message); }
        }

        // ---- the others' things, set out ----

        private sealed class Built
        {
            public CompoundItem Box;
            public readonly Dictionary<string, List<RectInt>> Cells = new Dictionary<string, List<RectInt>>();
            public readonly HashSet<string> Stands = new HashSet<string>();
            public readonly List<string> Whose = new List<string>();
        }

        /// <summary>
        /// The others' things for one rack or stand, in a container of its own (the shared hideout's, so it has the same places), leaving out
        /// what would be where yours are or where someone earlier has theirs. With the places they take.
        /// </summary>
        private static Built Make(EAreaType kind, AreaView others, CompoundItem mine)
        {
            var factory = Singleton<ItemFactory>.Instance;
            string template = !string.IsNullOrEmpty(others.Template) ? others.Template : mine?.TemplateId.ToString();
            if (factory == null || string.IsNullOrEmpty(template) || others.Owners == null) return null;
            // Where yours are.
            var cells = new Dictionary<string, List<RectInt>>();
            var stands = new HashSet<string>();
            if (mine != null)
                foreach (var container in mine.Containers)
                {
                    if (container is Grid grid) foreach (var pair in grid.ItemCollection) Add(cells, grid.ID, Rect(pair.Key, pair.Value));
                    else if (container is Slot slot && Dressed(slot.ContainedItem)) stands.Add(slot.ID);
                }
            var built = new Built();
            var keep = new List<JsonType.FlatItem>();
            var tops = new HashSet<string>();
            foreach (var owner in others.Owners)
            {
                if (owner?.Items == null || owner.Items.Length == 0) continue;
                // Theirs in a container of their own first, to see where each thing goes and how much room it takes. The top ones are
                // those whose parent isn't one of their things (the server's placeholder at first; the last container they were put in after).
                var trial = MongoID.Generate();
                var ids = new HashSet<string>(owner.Items.Select(i => i._id.ToString()));
                foreach (var item in owner.Items)
                    if (item.parentId.HasValue && !ids.Contains(item.parentId.Value.ToString())) item.parentId = trial;
                var made = factory.FlatItemsToTree(new[] { Root(trial, template) }.Concat(owner.Items).ToArray(), true).Items;
                if (!made.TryGetValue(trial.ToString(), out var boxItem) || !(boxItem is CompoundItem box)) continue;
                var taken = new HashSet<string>();
                foreach (var container in box.Containers)
                {
                    if (container is Grid grid)
                        foreach (var pair in grid.ItemCollection)
                        {
                            var rect = Rect(pair.Key, pair.Value);
                            if (cells.TryGetValue(grid.ID, out var used) && used.Any(r => Overlap(r, rect))) continue;
                            Add(cells, grid.ID, rect);
                            Add(built.Cells, grid.ID, rect);
                            taken.Add(pair.Key.Id.ToString());
                        }
                    else if (container is Slot slot && Dressed(slot.ContainedItem) && stands.Add(slot.ID))
                    {
                        built.Stands.Add(slot.ID);
                        taken.Add(slot.ContainedItem.Id.ToString());
                    }
                }
                if (taken.Count == 0) continue;
                tops.UnionWith(taken);
                keep.AddRange(WithEverythingIn(owner.Items, taken));
                built.Whose.Add($"{owner.Name} {taken.Count}");
            }
            if (keep.Count == 0) return built;
            var root = MongoID.Generate();
            foreach (var item in keep) if (tops.Contains(item._id.ToString())) item.parentId = root;
            var all = factory.FlatItemsToTree(new[] { Root(root, template) }.Concat(keep).ToArray(), true).Items;
            built.Box = all.TryGetValue(root.ToString(), out var made2) ? made2 as CompoundItem : null;
            return built;
        }

        private static JsonType.FlatItem Root(MongoID id, string template) => new JsonType.FlatItem { _id = id, _tpl = new MongoID(template) };

        private static List<JsonType.FlatItem> WithEverythingIn(JsonType.FlatItem[] items, HashSet<string> tops)
        {
            var under = items.Where(i => i.parentId.HasValue).ToLookup(i => i.parentId.Value.ToString());
            var list = new List<JsonType.FlatItem>();
            var queue = new Queue<JsonType.FlatItem>(items.Where(i => tops.Contains(i._id.ToString())));
            while (queue.Count > 0)
            {
                var item = queue.Dequeue();
                list.Add(item);
                foreach (var child in under[item._id.ToString()]) queue.Enqueue(child);
            }
            return list;
        }

        // A mannequin with something on it (every one has its pockets).
        private static bool Dressed(Item body) => body is CompoundItem c && c.Slots.Any(s => s.ContainedItem != null && s.ID != "Pockets");

        private static RectInt Rect(Item item, LocationInGrid at)
        {
            var size = item.CalculateRotatedSize(at.r);
            return new RectInt(at.x, at.y, size.X, size.Y);
        }

        private static bool Overlap(RectInt a, RectInt b) => a.xMin < b.xMax && b.xMin < a.xMax && a.yMin < b.yMax && b.yMin < a.yMax;

        private static void Add(Dictionary<string, List<RectInt>> to, string grid, RectInt rect)
        {
            if (!to.TryGetValue(grid, out var list)) to[grid] = list = new List<RectInt>();
            list.Add(rect);
        }

        // ---- gone ----

        // Nothing of the others' shown, and their places free again. Your mannequins aren't set out again: this is as the hideout's
        // reloaded or left, which sets them out anyway (see Hide).
        private static void Clear()
        {
            foreach (var record in shown.Values) Retire(record);
            var stand = shown.TryGetValue(EAreaType.EquipmentPresetsStand, out var stands) ? stands.Real : null;
            shown.Clear();
            var before = new HashSet<Item>(takenBodies);
            takenCells.Clear();
            takenBodies.Clear();
            takenStands.Clear();
            try { Hide(before, stand, false); } catch (Exception) { }
        }

        /// <summary>A visit begins or ends (or the hideout's loaded again): nothing of the others' shown until it's fetched again.</summary>
        internal static void Reset()
        {
            generation++;
            fetching = false;
            heard = fetchedFor = 0;
            view = null;
            dirty = false;
            RaidStands = null;
            Clear();
        }

        // The game putting away its own rack or stand (the hideout's going: a raid, or it's loading again): the others' things on it go first.
        private static void DisposePrefix(HideoutAreaStashController __instance)
        {
            if (shown.Count == 0) return;
            foreach (var record in shown.Values)
                if (record.Real == __instance && record.Controller != null) Retire(record);
        }

        private sealed class DisposePrefixPatch : TargetedPatch
        {
            internal DisposePrefixPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static void Prefix(HideoutAreaStashController __instance) => DisposePrefix(__instance);
        }

        // ---- keeping their places theirs ----

        // A rack cell under someone else's gun is never free for yours.
        private static void CheckLayoutPostfix(Grid __instance, IntVec2 itemSize, LocationInGrid location, ref bool __result)
        {
            if (!__result || takenCells.Count == 0 || location == null || !takenCells.TryGetValue(__instance, out var taken)) return;
            var rect = new RectInt(location.x, location.y, itemSize.X, itemSize.Y);
            foreach (var r in taken)
                if (Overlap(r, rect)) { __result = false; return; }
        }

        private sealed class CheckLayoutPostfixPatch : TargetedPatch
        {
            internal CheckLayoutPostfixPatch(MethodBase target) : base(target) { }

            [PatchPostfix]
            private static void Postfix(Grid __instance, IntVec2 itemSize, LocationInGrid location, ref bool __result) => CheckLayoutPostfix(__instance, itemSize, location, ref __result);
        }

        // Somewhere free for a thing put on the rack without saying where (a quick move): never where someone else's are.
        private static void FindFreeSpacePostfix(Grid __instance, Item item, ref LocationInGrid __result)
        {
            if (__result == null || takenCells.Count == 0 || item == null || !takenCells.TryGetValue(__instance, out var taken)) return;
            var size = item.CalculateRotatedSize(__result.r);
            var rect = new RectInt(__result.x, __result.y, size.X, size.Y);
            if (!taken.Any(r => Overlap(r, rect))) return;
            __result = null;
            foreach (var rotation in new[] { ItemRotation.Horizontal, ItemRotation.Vertical })
            {
                var turned = item.CalculateRotatedSize(rotation);
                for (int y = 0; y + turned.Y <= __instance.GridHeight; y++)
                    for (int x = 0; x + turned.X <= __instance.GridWidth; x++)
                    {
                        var at = new LocationInGrid(x, y, rotation);
                        if (__instance.CheckLayout(turned, at)) { __result = at; return; }
                    }
            }
        }

        private sealed class FindFreeSpacePostfixPatch : TargetedPatch
        {
            internal FindFreeSpacePostfixPatch(MethodBase target) : base(target) { }

            [PatchPostfix]
            private static void Postfix(Grid __instance, Item item, ref LocationInGrid __result) => FindFreeSpacePostfix(__instance, item, ref __result);
        }

        // Your mannequin on a stand someone else has dressed theirs on: nothing goes on it.
        private static bool CheckConditionsPrefix(Slot __instance, bool ignoreRestrictions, ref Option<bool> __result)
        {
            if (takenBodies.Count == 0 || ignoreRestrictions || !takenBodies.Contains(__instance.ParentItem)) return true;
            __result = new Slot.SlotLockedError(__instance);
            return false;
        }

        private sealed class CheckConditionsPrefixPatch : TargetedPatch
        {
            internal CheckConditionsPrefixPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static bool Prefix(Slot __instance, bool ignoreRestrictions, ref Option<bool> __result) => CheckConditionsPrefix(__instance, ignoreRestrictions, ref __result);
        }

        // ... and it isn't set out, so theirs is what's seen there.
        private static bool GetSpawnPointPrefix(HideoutAreaStashController __instance, IContainer container, ref StashItemModelSpawnPoint spawnPoint, ref bool __result)
        {
            if (takenStands.Count == 0 || __instance._area == null || __instance._areaType != EAreaType.EquipmentPresetsStand || container == null || !takenStands.Contains(container.ID)) return true;
            spawnPoint = null;
            __result = false;
            return false;
        }

        private sealed class GetSpawnPointPrefixPatch : TargetedPatch
        {
            internal GetSpawnPointPrefixPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static bool Prefix(HideoutAreaStashController __instance, IContainer container, ref StashItemModelSpawnPoint spawnPoint, ref bool __result) => GetSpawnPointPrefix(__instance, container, ref spawnPoint, ref __result);
        }
    }
}
