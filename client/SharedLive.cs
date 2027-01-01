using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.Hideout;
using EFT.InventoryLogic;
using System.Text.Json.Serialization;
using SPTushonka.Common.Http;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>
    /// The other players' changes to the shared hideout, shown as they happen. The position poll says when someone else has
    /// changed it; this game then asks the server for the shared hideout as it stands and brings its scene up to date with
    /// what's different: a station built, being built, upgraded or knocked down, the generator switched, fuel, filters or
    /// graphics cards put in or taken out, a craft started, taken or cancelled, an improvement, the hideout's look, a rack
    /// someone else built. Nothing's asked of the server but the state: the changes are the others' and already made there.
    ///
    /// A change is only shown if the server's state moved since the last time it was asked (or, the first time after the hideout
    /// loads, differs from what was loaded) and the scene doesn't already show it, so this player's own changes on their way to
    /// the server are never undone. A station whose lock this game holds is left alone: only this player can be changing it.
    ///
    /// A station this game holds the lock on is left as it is while it's held (this player's own change to it may still be on its
    /// way), and looked at again as the lock's given back, so a change to it that came in meanwhile isn't lost.
    ///
    /// What can't be shown live: the layout files other mods keep (decorations, rooms, the floor plan), mannequin poses, and a
    /// station knocked down a level, which are loaded when the player's next at the menu; and a layout change has decorating or
    /// the floor plan load the hideout first, as before, so as not to save over someone else's. If showing a change goes wrong,
    /// the next edit loads the hideout first, as everything did before.
    /// </summary>
    internal static class SharedLive
    {
        internal sealed class Change
        {
            public long Version;
            public string ById, What;
            public int Area = -1;
        }

        internal sealed class State
        {
            public bool Ok, NotInside;
            public string Why;
            public long Version;
            public List<Change> Changes = new List<Change>();
            public List<string> Over = new List<string>();
            public Dictionary<string, HideoutAreaStashInfo> Stashes = new Dictionary<string, HideoutAreaStashInfo>();
            public HideoutInfo Hideout;
            [JsonIgnore] public int Load;
            [JsonIgnore] public string Error;
        }

        // What the server's state was last time (or, before the first time, what the scene loaded with).
        private sealed class AreaWas
        {
            public int Level;
            public bool Constructing, Active;
            public int CompleteTime;
            public string Slots;
        }

        private sealed class CraftWas
        {
            public bool Over;
            public int Start, Products;
            public string Sig;
        }

        /// <summary>The version the scene's been brought up to (-1: not yet since the hideout loaded).</summary>
        internal static long Applied { get; private set; } = -1;

        /// <summary>
        /// A layout file changed and couldn't be shown live (someone else's changes are written here as they're heard of, and each
        /// mod shows its own): decorating or the floor plan only after the hideout's loaded again.
        /// </summary>
        internal static bool LayoutStale => layoutStale || SharedLayouts.RefreshFailed;

        private static bool layoutStale;

        /// <summary>Showing a change went wrong: the next edit loads the hideout again first.</summary>
        internal static bool MustReload { get; private set; }

        /// <summary>Someone else has changed it since the scene was last brought up to date (or a station held back wants a look).</summary>
        internal static bool Behind => wanted > Applied || Applied < 0 || recheck;

        private static long wanted;
        private static bool fetching, seen, recheck;
        // Stations left as they were while this game held their lock, with the server's state of them changed: looked at again once
        // the lock's given back.
        private static readonly HashSet<int> heldBack = new HashSet<int>();
        private static int load;
        private static float retryAt, layoutRetryAt;
        private static int layoutTries;
        private static int failures;
        private static readonly ConcurrentQueue<State> answers = new ConcurrentQueue<State>();
        private static Dictionary<int, AreaWas> areasWas;
        private static Dictionary<string, CraftWas> craftsWas;
        private static Dictionary<string, string> improvementsWas;
        private static Dictionary<EHideoutCustomizationType, string> looksWas;
        private static string posesWas;

        private static string Mine => (Singleton<ClientApplication<IEftSession>>.Instance as TarkovApplication)?.Session?.Profile?.Id;

        /// <summary>The hideout's (re)loading, or a visit begins or ends: everything starts again from what's loaded.</summary>
        internal static void Reset()
        {
            load++;
            Applied = -1;
            wanted = 0;
            seen = false;
            fetching = false;
            recheck = false;
            heldBack.Clear();
            failures = 0;
            retryAt = 0f;
            layoutStale = false;
            MustReload = false;
            nextDoneLook = 0f;
            areasWas = null;
            craftsWas = null;
            improvementsWas = null;
            looksWas = null;
            posesWas = null;
            while (answers.TryDequeue(out _)) { }
        }

        /// <summary>The latest change by someone else, as the position poll (or a lock's answer) says.</summary>
        internal static void Heard(long other)
        {
            if (other > wanted) wanted = other;
        }

        /// <summary>A lock given back: a station held back while it was held is brought up to date now.</summary>
        internal static void Released(string kind)
        {
            if (kind == null || !kind.StartsWith("area:") || !int.TryParse(kind.Substring(5), out int type)) return;
            if (heldBack.Remove(type)) recheck = true;
        }

        // Only once the hideout's been on the screen since it loaded: before then the scene isn't the shared hideout's yet.
        private static bool Ready
        {
            get
            {
                if (!seen && SharedHideout.HideoutPlayer != null) seen = true;
                if (!seen) return false;
                return Singleton<GameWorld>.Instantiated && Interop.IsHideout(Singleton<GameWorld>.Instance) && Singleton<HideoutRepresentation>.Instantiated
                    && Singleton<HideoutRepresentation>.Instance.AreaDatas.Count > 0;
            }
        }

        /// <summary>Every frame while inside (and not loading): the answers shown, and the state asked for when it's behind.</summary>
        internal static void Update()
        {
            while (answers.TryDequeue(out var answer)) Show(answer);
            if (!SharedLayouts.RefreshFailed) layoutTries = 0;
            else if (Time.realtimeSinceStartup >= layoutRetryAt)
            {
                // Someone else's layout files couldn't be fetched: tried again every few seconds, live. Still failing after a few
                // goes, they're loaded at the menu too.
                layoutRetryAt = Time.realtimeSinceStartup + 5f;
                if (++layoutTries >= 3) SharedHideout.ReloadAtMenu();
                SharedLayouts.Refresh();
            }
            BuildsDone();
            if (fetching || !Behind || !Ready || Time.realtimeSinceStartup < retryAt) return;
            Fetch();
        }

        private static void Fetch()
        {
            fetching = true;
            // The changes after the last version shown; the first time since the hideout loaded, after the one its layout files were
            // fetched at (from 0, every layout file anyone had saved would count as new, and the hideout would load again each time).
            long since = Applied >= 0 ? Applied : SharedLayouts.DownloadedAt;
            int of = load;
            Task.Run(() => answers.Enqueue(Ask(since, of)));
        }

        // Off the main thread. Read in one go with the game's own converters (the hideout as the game reads it from a profile), not
        // parsed, written out and parsed again: the answer is the whole hideout, and it's the garbage that shows as a hitch.
        private static State Ask(long since, int of)
        {
            try
            {
                string text = RequestHandler.PostJson(SiegeIds.RouteSharedHideout, Json.Write(new { Since = since }));
                if (string.IsNullOrEmpty(text)) return new State { Load = of, Error = "no answer" };
                var state = Json.Read<State>(text) ?? new State { Error = "an empty answer" };
                state.Load = of;
                if (state.Ok && state.Hideout == null) return new State { Load = of, Error = "no hideout in the answer" };
                return state;
            }
            catch (Exception e) { return new State { Load = of, Error = e.Message }; }
        }

        /// <summary>
        /// Before an edit: the others' changes the scene doesn't show yet, shown now (at most a few seconds' wait), so what's
        /// edited is what's there. False if it couldn't be brought up to date.
        /// </summary>
        internal static async Task<bool> CatchUp()
        {
            if (!Behind) return true;
            if (!Ready) return false;
            float until = Time.realtimeSinceStartup + 6f;
            int of = load;
            while (Time.realtimeSinceStartup < until && of == load)
            {
                while (answers.TryDequeue(out var answer)) Show(answer);
                if (!Behind) return true;
                if (!fetching) Fetch();
                await Task.Delay(50);
            }
            return !Behind;
        }

        private static void Show(State state)
        {
            if (state.Load != load) return;
            fetching = false;
            if (state.NotInside) { SharedHideout.NotInAnyMore(); return; }
            if (state.Error != null || !state.Ok || state.Hideout == null)
            {
                // Tried again in a while; after a few goes, the next edit loads the hideout instead.
                failures++;
                retryAt = Time.realtimeSinceStartup + Math.Min(10f, failures * 2f);
                Plugin.Log.LogWarning($"[siege] shared: couldn't get the shared hideout to show the others' changes ({state.Error ?? state.Why ?? "refused"}); try {failures}.");
                if (failures >= 3) MustReload = true;
                return;
            }
            failures = 0;
            if (!Ready) return;
            // Whatever was held back and has been let go is looked at in this one (anything still held is held back again).
            recheck = false;
            var shown = new List<string>();
            try { Apply(state, shown); }
            catch (Exception e)
            {
                MustReload = true;
                SharedHideout.ReloadAtMenu();
                Plugin.Log.LogWarning("[siege] shared: couldn't show the others' changes; the hideout's loaded again at the menu, or before the next edit: " + e);
            }
            Applied = Math.Max(Applied, state.Version);
            if (shown.Count > 0) Plugin.Log.LogInfo($"[siege] shared: brought up to version {state.Version}: {string.Join("; ", shown)}.");
        }

        // ---- applying ----

        private static void Apply(State state, List<string> shown)
        {
            var rep = Singleton<HideoutRepresentation>.Instance;
            var info = state.Hideout;
            string mine = Mine;
            bool first = areasWas == null;
            var profile = (Singleton<ClientApplication<IEftSession>>.Instance as TarkovApplication)?.Session?.Profile;
            // Someone else saved a layout file (moved an area, decorated, changed a floor plan): written here, live, and each mod
            // shows what's changed in its own. Without the shared files (not in yet), loaded again at the menu instead.
            long layoutAt = -1;
            foreach (var c in state.Changes ?? new List<Change>())
                if (c.ById != mine && c.What == "layout" && c.Version > layoutAt) layoutAt = c.Version;
            if (layoutAt >= 0)
            {
                if (SharedLayouts.Active)
                {
                    SharedLayouts.RefreshFor(layoutAt);
                    shown.Add("a layout file: fetched, and shown live");
                }
                else
                {
                    if (!layoutStale) shown.Add("a layout file: loaded at the menu, and before decorating or building rooms");
                    layoutStale = true;
                    SharedHideout.ReloadAtMenu();
                }
            }
            Areas(rep, info, profile, first, shown);
            Racks(rep, state, shown);
            Crafts(rep, info, state, profile, first, shown);
            Improvements(rep, info, first, shown);
            Looks(rep, info, first, shown);
            Poses(info, profile, first, shown);
        }

        private static string SlotIds(AreaInfo area) =>
            area?.Slots == null ? "" : string.Join(",", area.Slots.Select(s => s?._flatItems != null && s._flatItems.Length > 0 && s._flatItems[0] != null ? s._flatItems[0]._id.ToString() : ""));

        private static bool Going(AreaData d)
        {
            var stage = d.CurrentStage;
            return stage != null && (stage.ActionGoing || stage.Waiting || stage.ActionReady);
        }

        private static void Areas(HideoutRepresentation rep, HideoutInfo info, Profile profile, bool first, List<string> shown)
        {
            var was = areasWas ?? new Dictionary<int, AreaWas>();
            var local = rep.Areas ?? Array.Empty<AreaInfo>();
            var own = profile?.Hideout?.Areas;
            if (areasWas == null)
            {
                // The first time since the hideout loaded: what's been loaded is what it's compared with. A station's slots as
                // they really are in it, not as the record says: going from your own hideout into the shared one, the record was
                // the shared one's while the generator still held your own hideout's fuel (none), so the shared hideout's 200
                // fuel looked already there and was never put in (a player's report: 0 fuel, the generator off).
                foreach (var d in rep.AreaDatas)
                {
                    int type = (int)d.Template.Type;
                    var a = local.FirstOrDefault(x => x.Type == type);
                    string inIt = null;
                    try { inIt = LocalSlots(rep, d); } catch (Exception) { }
                    was[type] = new AreaWas { Level = d.CurrentLevel, Constructing = Going(d), Active = d.IsActive, CompleteTime = a?.CompleteTime?.GetValueOrDefault() ?? 0, Slots = inIt ?? SlotIds(a) };
                }
            }
            foreach (var a in info.Areas ?? Array.Empty<AreaInfo>())
            {
                var d = rep.AreaDatas.FirstOrDefault(x => (int)x.Template.Type == a.Type);
                if (d == null) continue;
                was.TryGetValue(a.Type, out var before);
                var now = new AreaWas { Level = a.Level, Constructing = a.Constructing, Active = a.Active, CompleteTime = a.CompleteTime?.GetValueOrDefault() ?? 0, Slots = SlotIds(a) };
                // This game's lock: only this player can be changing it, and their change may still be on its way. It keeps what it was
                // compared with, so what's changed since (theirs, or someone's just before the lock) is shown once it's let go.
                if (SharedLocks.Holding(SharedLocks.AreaKind(a.Type)))
                {
                    if (before == null || !Same(before, now)) heldBack.Add(a.Type);
                    continue;
                }
                before = before ?? new AreaWas { Level = -1, Slots = null };
                was[a.Type] = now;
                string name = SharedHideout.AreaName(a.Type);
                try
                {
                    bool levelled = false;
                    if (now.Level != before.Level && now.Level != d.CurrentLevel)
                    {
                        int from = d.CurrentLevel;
                        // Whatever this game was showing of the build is over: the level's what the server has.
                        var stage = d.CurrentStage;
                        if (stage != null) { stage.ActionReady = false; stage.Waiting = false; stage.ActionGoing = false; }
                        d._actionGoingStatus = 0;
                        d.SetCurrentLevel(a.Level, true);
                        levelled = true;
                        shown.Add($"{name} level {from} -> {a.Level}");
                        // Knocked down (a siege of the shared hideout): shown, and the hideout loaded again at the menu to be sure.
                        if (a.Level < from) SharedHideout.ReloadAtMenu();
                    }
                    if (a.Constructing && (!before.Constructing || now.CompleteTime != before.CompleteTime || levelled) && !Going(d))
                    {
                        var next = d.NextStage;
                        // Only a build that waits for its time: one that's instant or upgrades itself is the builder's game's to finish,
                        // and showing it here would have this game finish it too.
                        if (next?.ConstructionTime != null && next.ConstructionTime.Data > 0f && !next.AutoUpgrade)
                        {
                            d.InitConstructing(now.CompleteTime, false).AsManaged().ContinueWith(t =>
                                Plugin.Log.LogWarning($"[siege] shared: showing {name}'s build: {t.Exception?.GetBaseException().Message}"), TaskContinuationOptions.OnlyOnFaulted);
                            shown.Add($"{name} being built (done in {Math.Max(0, now.CompleteTime - DateTimeExtensions.UtcNowUnixInt)} s)");
                        }
                    }
                    if (now.Active != before.Active && now.Active != d.IsActive)
                    {
                        d.IsActive = a.Active;
                        if (a.AreaType == EAreaType.Generator)
                        {
                            rep.EnergyController?.SetSwitchedStatus(a.Active);
                            var overlay = UnityEngine.Object.FindObjectOfType<HideoutScreenOverlay>();
                            if (overlay != null && overlay._generatorButton != null) overlay._generatorButton.SetSelectedStatus(a.Active && d.CurrentLevel > 0);
                        }
                        shown.Add($"{name} switched {(a.Active ? "on" : "off")}");
                    }
                    if (now.Slots != before.Slots && a.Slots != null && now.Slots != LocalSlots(rep, d))
                        shown.Add($"{name}'s slots: " + Install(rep, d, a));
                    if (a.AreaType == EAreaType.Generator) KeepSwitch(rep, d, a, first, shown);
                }
                catch (Exception e)
                {
                    MustReload = true;
                    SharedHideout.ReloadAtMenu();
                    Plugin.Log.LogWarning($"[siege] shared: couldn't show the change to {name}: {e}");
                }
                // The game's own record of the area kept in step (it counts an install of this player's own from it).
                Copy(a, local.FirstOrDefault(x => x.Type == a.Type));
                if (own != null && !Interop.Same(own, local)) Copy(a, own.FirstOrDefault(x => x.Type == a.Type));
            }
            areasWas = was;
        }

        // The generator's switch as the server has it, looked at every time, not only when the server's changes. The scene sets it
        // once as the hideout loads (from what the area had at that moment), and after that only its button does; so a switch that
        // came out wrong stayed wrong, and fuel someone else put in didn't light the hideout until it was pressed. Only once this
        // game's own record of it agrees with the server's: if it doesn't, its own press is still on its way.
        private static void KeepSwitch(HideoutRepresentation rep, AreaData d, AreaInfo a, bool first, List<string> shown)
        {
            var energy = rep.EnergyController;
            if (energy == null) return;
            var generator = d.Template.AreaBehaviour as GeneratorBehaviour;
            bool on = a.Active, here = energy._switchedOn, consumer = generator?.SwitchedOn ?? on;
            if (first)
                Plugin.Log.LogInfo($"[siege] shared: the generator: {(on ? "on" : "off")} by the server, {(d.IsActive ? "on" : "off")} by this game's record, " +
                    $"its switch {(here ? "on" : "off")}, its fuel {(consumer ? "on" : "off")}{(generator != null ? (generator.IsWorking ? ", burning" : ", not burning") : "")}, the lights {(energy.IsEnergyGenerationOn ? "on" : "off")}.");
            if (d.IsActive != on || (here == on && consumer == on)) return;
            energy.SetSwitchedStatus(on);
            var overlay = UnityEngine.Object.FindObjectOfType<HideoutScreenOverlay>();
            if (overlay != null && overlay._generatorButton != null) overlay._generatorButton.SetSelectedStatus(on && d.CurrentLevel > 0);
            shown.Add($"the generator's switch put {(on ? "on" : "off")}, as the server has it (it was {(here ? "on" : "off")} here, its fuel {(consumer ? "on" : "off")})");
        }

        // ---- builds done by the server's clock ----

        private static float nextDoneLook;

        // Every couple of seconds: a build whose time is up by the server's record is shown ready to finish here too, if it isn't.
        // The game counts a build down itself from when it was shown, and one shown from a state that was out of step (a reload at
        // the wrong moment, a change heard late) could stay "building" in one game while it was ready in the other.
        private static void BuildsDone()
        {
            if (areasWas == null || Time.realtimeSinceStartup < nextDoneLook || !Ready) return;
            nextDoneLook = Time.realtimeSinceStartup + 2f;
            int now = DateTimeExtensions.UtcNowUnixInt;
            var rep = Singleton<HideoutRepresentation>.Instance;
            foreach (var pair in areasWas)
            {
                var was = pair.Value;
                if (!was.Constructing || was.CompleteTime <= 0 || now < was.CompleteTime + 2) continue;
                var d = rep.AreaDatas.FirstOrDefault(x => (int)x.Template.Type == pair.Key);
                if (d == null || d.CurrentLevel != was.Level) continue;
                if (d.Status == EAreaStatus.ReadyToInstallUpgrade || d.Status == EAreaStatus.ReadyToInstallConstruct) continue;
                // As in Areas: one that's instant or upgrades itself is the builder's game's to finish.
                var next = d.NextStage;
                var stage = d.CurrentStage;
                if (stage == null || next?.ConstructionTime == null || next.ConstructionTime.Data <= 0f || next.AutoUpgrade) continue;
                try
                {
                    // As the game does when a build it's counting down comes to its time.
                    stage.Waiting = false;
                    stage.ActionGoing = false;
                    stage.ActionReady = true;
                    d.Status = d.CurrentLevel > 0 ? EAreaStatus.ReadyToInstallUpgrade : EAreaStatus.ReadyToInstallConstruct;
                    Plugin.Log.LogInfo($"[siege] shared: {SharedHideout.AreaName(pair.Key)}'s build was done by the server's clock {now - was.CompleteTime} s ago: shown ready to finish here too.");
                }
                catch (Exception e) { Plugin.Log.LogWarning($"[siege] shared: couldn't show {SharedHideout.AreaName(pair.Key)}'s build as done: {e.Message}"); }
            }
        }

        private static bool Same(AreaWas x, AreaWas y) =>
            x.Level == y.Level && x.Constructing == y.Constructing && x.Active == y.Active && x.CompleteTime == y.CompleteTime && x.Slots == y.Slots;

        private static void Copy(AreaInfo from, AreaInfo to)
        {
            if (to == null || Interop.Same(from, to)) return;
            to.Level = from.Level;
            to.Constructing = from.Constructing;
            to.CompleteTime = from.CompleteTime;
            to.Active = from.Active;
            to.PassiveBonusesEnabled = from.PassiveBonusesEnabled;
            to.LastRecipe = from.LastRecipe;
            to.Slots = from.Slots;
        }

        // What this game has in a station's slots now, as the server would list it.
        private static string LocalSlots(HideoutRepresentation rep, AreaData d)
        {
            IEnumerable<Item> items = null;
            if (d.Template.AreaBehaviour is IConsumer consumer) items = consumer.UsingItems;
            else if (d.Template.AreaBehaviour is IItemSlotsAreaBehaviour slots) items = slots.UsingItems;
            else
            {
                var producer = rep.ProductionController?.GetAreaProducers(d)?.OfType<PermanentProducer>().FirstOrDefault();
                items = producer?.ResourceConsumer?.UsingItems;
            }
            return items == null ? null : string.Join(",", items.Select(i => i?.Id.ToString() ?? ""));
        }

        // One slot's item, as the game makes it from the profile.
        private static Item Made(HideoutSlot slot)
        {
            if (slot?._flatItems == null || slot._flatItems.Length == 0 || slot._flatItems.All(i => i == null)) return null;
            return Singleton<ItemFactory>.Instance.FlatItemsToTree(slot._flatItems).Items.FirstOrDefault().Value;
        }

        // The station's slots filled as the server has them, the way the game fills them as the hideout loads.
        private static string Install(HideoutRepresentation rep, AreaData d, AreaInfo a)
        {
            var behaviour = d.Template.AreaBehaviour;
            int count = a.Slots.Count(s => s?._flatItems != null && s._flatItems.Length > 0);
            if (behaviour is IConsumer consumer && consumer.UsingItems != null)
            {
                var items = new BarterItem[consumer.UsingItems.Length];
                for (int i = 0; i < items.Length && i < a.Slots.Length; i++) items[i] = Made(a.Slots[i]) as BarterItem;
                consumer.InstallConsumableItems(items);
                return $"{count} in";
            }
            if (behaviour is IItemSlotsAreaBehaviour slots && slots.UsingItems != null)
            {
                var items = new Item[slots.UsingItems.Length];
                for (int i = 0; i < items.Length && i < a.Slots.Length; i++) items[i] = Made(a.Slots[i]);
                slots.InstallConsumableItems(items);
                return $"{count} in";
            }
            var producers = rep.ProductionController?.GetAreaProducers(d)?.OfType<PermanentProducer>().ToList();
            if (producers != null && producers.Count > 0)
            {
                foreach (var producer in producers)
                {
                    producer.InitInfo(a);
                    producer.CallDataChanged();
                }
                return $"{count} in";
            }
            // Nothing here knows how to show them: loaded at the menu.
            SharedHideout.ReloadAtMenu();
            return "loaded at the menu";
        }

        // ---- racks ----

        private static void Racks(HideoutRepresentation rep, State state, List<string> shown)
        {
            var controller = rep._inventoryController;
            var have = controller?.Inventory?.HideoutAreaStashes;
            if (have == null || state.Stashes == null) return;
            var added = new Dictionary<EAreaType, HideoutAreaStashInfo>();
            foreach (var pair in state.Stashes)
            {
                if (!int.TryParse(pair.Key, out int type) || pair.Value?.Id == null || pair.Value.Tpl == null) continue;
                var key = (EAreaType)type;
                if (have.TryGetValue(key, out var box) && box != null && box.Id.ToString() == pair.Value.Id && box.TemplateId.ToString() == pair.Value.Tpl) continue;
                added[key] = pair.Value;
            }
            if (added.Count == 0) return;
            ItemManipulator.UpdateAreaStashes(added.ToIl2CppDictionary(), controller, Singleton<ItemFactory>.Instance);
            shown.Add("racks: " + string.Join(", ", added.Keys.Select(k => SharedHideout.AreaName((int)k))));
        }

        // ---- crafts ----

        private static CraftWas Was(ProductionData p, bool over) => p == null
            ? new CraftWas { Over = true, Sig = "" }
            : new CraftWas { Over = over, Start = p.StartTimestamp, Products = p.Products?.Length ?? 0, Sig = $"{p.InProgress}|{p.Interrupted}|{p.AvailableForFinish}|{p.Code}|{p.Decoded}" };

        private static void Crafts(HideoutRepresentation rep, HideoutInfo info, State state, Profile profile, bool first, List<string> shown)
        {
            var server = info.Production?.ToManagedDictionary() ?? new Dictionary<string, ProductionData>();
            var over = new HashSet<string>(state.Over ?? new List<string>());
            var was = craftsWas;
            if (was == null)
            {
                // The first time: compared with the crafts the hideout loaded with (a taken one waits there, not in progress, until
                // the server tidies it away).
                was = new Dictionary<string, CraftWas>();
                foreach (var pair in profile?.Hideout?.Production?.ToManagedDictionary() ?? new Dictionary<string, ProductionData>())
                    was[pair.Key] = Was(pair.Value, pair.Value == null || (!pair.Value.InProgress && !pair.Value.AvailableForFinish));
            }
            var now = new Dictionary<string, CraftWas>();
            var update = new Dictionary<string, ProductionData>();
            var cleared = new HashSet<string>();
            // The crafts of stations this game holds the lock on: left as they were, as the stations are (Areas).
            var held = HeldSchemes(rep);
            foreach (var pair in server)
            {
                var craft = Was(pair.Value, pair.Value == null || over.Contains(pair.Key));
                was.TryGetValue(pair.Key, out var before);
                if (held != null && held.TryGetValue(pair.Key, out int area))
                {
                    if (before != null) now[pair.Key] = before;
                    if (before == null || Changed(before, craft)) heldBack.Add(area);
                    continue;
                }
                now[pair.Key] = craft;
                if (craft.Over)
                {
                    // Taken or cancelled by someone: gone here too, the finished things waiting to be taken included.
                    if (before != null && !before.Over) { update[pair.Key] = null; cleared.Add(pair.Key); }
                    continue;
                }
                if (before == null || before.Over)
                {
                    if (before != null || !first) cleared.Add(pair.Key);
                    update[pair.Key] = pair.Value;
                }
                else if (craft.Start != before.Start || craft.Products < before.Products)
                {
                    // Started again (the last one taken), or the bitcoins taken: what was waiting goes first.
                    cleared.Add(pair.Key);
                    update[pair.Key] = pair.Value;
                }
                else if (craft.Sig != before.Sig || craft.Products > before.Products) update[pair.Key] = pair.Value;
            }
            // Gone from the server altogether since last time.
            foreach (var pair in was)
            {
                if (server.ContainsKey(pair.Key) || pair.Value.Over || first) continue;
                if (held != null && held.TryGetValue(pair.Key, out int area)) { now[pair.Key] = pair.Value; heldBack.Add(area); continue; }
                update[pair.Key] = null;
                cleared.Add(pair.Key);
            }
            craftsWas = now;
            if (update.Count == 0) return;
            if (cleared.Count > 0) ClearReady(rep, cleared);
            rep.UpdateProduction(update.ToIl2CppDictionary());
            int started = update.Count(p => p.Value != null), ended = update.Count - started;
            shown.Add($"crafts: {started} started or changed, {ended} taken or cancelled");
        }

        private static bool Changed(CraftWas x, CraftWas y) => x.Over != y.Over || x.Start != y.Start || x.Products != y.Products || x.Sig != y.Sig;

        // Each craft of a station this game holds the lock on, with the station (null: none held, the usual case).
        private static Dictionary<string, int> HeldSchemes(HideoutRepresentation rep)
        {
            var all = rep.ProductionController?._areaProducers;
            if (all == null) return null;
            Dictionary<string, int> schemes = null;
            foreach (var pair in all)
            {
                if (pair.Key?.Template == null || pair.Value == null) continue;
                int type = (int)pair.Key.Template.Type;
                if (!SharedLocks.Holding(SharedLocks.AreaKind(type))) continue;
                foreach (var producer in pair.Value)
                    if (producer?.Schemes != null)
                        foreach (string id in producer.Schemes.Keys) (schemes ?? (schemes = new Dictionary<string, int>()))[id] = type;
            }
            return schemes;
        }

        // The finished things a craft has waiting, gone (someone else took them).
        private static void ClearReady(HideoutRepresentation rep, HashSet<string> schemes)
        {
            var all = rep.ProductionController?._areaProducers;
            if (all == null) return;
            foreach (var producers in all.Values)
                foreach (var producer in producers)
                {
                    bool had = false;
                    foreach (string id in schemes)
                        if (producer.Schemes != null && producer.Schemes.ContainsKey(id)) { producer.CompleteItemsStorage.Clear(id); had = true; }
                    if (!had) continue;
                    producer.UpdateFulfilledStatus();
                    producer.CallDataChanged();
                }
        }

        // ---- improvements, the hideout's look, mannequins ----

        private static void Improvements(HideoutRepresentation rep, HideoutInfo info, bool first, List<string> shown)
        {
            var controller = rep.ImprovementController;
            if (controller == null || info.Improvements == null) return;
            var was = improvementsWas;
            if (was == null)
            {
                was = new Dictionary<string, string>();
                foreach (var pair in controller._improvementDataBy) was[pair.Key] = pair.Value == null ? "" : pair.Value.Completed + "|" + pair.Value.CompleteTimestamp;
            }
            var now = new Dictionary<string, string>();
            var update = new Dictionary<string, ImprovementData>();
            foreach (var pair in info.Improvements)
            {
                if (pair.Value == null) continue;
                string it = pair.Value.Completed + "|" + pair.Value.CompleteTimestamp;
                now[pair.Key] = it;
                if (was.TryGetValue(pair.Key, out var before) && before == it) continue;
                if (controller._improvementDataBy.TryGetValue(pair.Key, out var here) && here != null && here.Completed == pair.Value.Completed && here.CompleteTimestamp == pair.Value.CompleteTimestamp) continue;
                update[pair.Key] = pair.Value;
            }
            improvementsWas = now;
            if (update.Count == 0) return;
            rep.UpdateImprovements(update.ToIl2CppDictionary());
            shown.Add($"{update.Count} improvements");
        }

        private static void Looks(HideoutRepresentation rep, HideoutInfo info, bool first, List<string> shown)
        {
            var controller = rep.CustomizationController;
            if (controller == null || info.GlobalCustomization == null) return;
            var here = controller._selectedGlobalCustomizations;
            var was = looksWas;
            if (was == null)
            {
                was = new Dictionary<EHideoutCustomizationType, string>();
                if (here != null) foreach (var pair in here) was[pair.Key] = pair.Value?.ToString() ?? "";
            }
            var now = new Dictionary<EHideoutCustomizationType, string>();
            int changed = 0;
            foreach (var pair in info.GlobalCustomization)
            {
                string it = pair.Value?.ToString() ?? "";
                now[pair.Key] = it;
                if (was.TryGetValue(pair.Key, out var before) && before == it) continue;
                string shownNow = here != null && here.TryGetValue(pair.Key, out var current) ? current?.ToString() ?? "" : "";
                if (shownNow == it || !pair.Value.HasValue) continue;
                try
                {
                    if (here != null) here[pair.Key] = pair.Value;
                    controller.InstallCustomization(pair.Value.Value, pair.Key);
                    changed++;
                }
                catch (Exception e)
                {
                    SharedHideout.ReloadAtMenu();
                    Plugin.Log.LogWarning($"[siege] shared: couldn't show the hideout's new {pair.Key}: {e.Message}; it's loaded at the menu.");
                }
            }
            looksWas = now;
            if (changed > 0) shown.Add($"the hideout's look ({changed})");
        }

        private static void Poses(HideoutInfo info, Profile profile, bool first, List<string> shown)
        {
            string Text(Dictionary<string, MongoID> poses) => poses == null ? "" : string.Join(",", poses.OrderBy(p => p.Key).Select(p => p.Key + "=" + p.Value));
            string now = Text(info.MannequinPoses.ToManagedDictionary());
            string was = posesWas ?? Text((profile?.Hideout?.MannequinPoses).ToManagedDictionary());
            posesWas = now;
            if (now == was || now == Text((profile?.Hideout?.MannequinPoses).ToManagedDictionary())) return;
            SharedHideout.ReloadAtMenu();
            shown.Add("mannequin poses: loaded at the menu");
        }
    }
}
