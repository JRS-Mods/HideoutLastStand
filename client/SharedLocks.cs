using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using EFT.Hideout;
using EFT.UI;
using HarmonyLib;
using System.Text.Json.Serialization;
using SPTushonka.Common.Http;
using UnityEngine;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    /// <summary>One lock someone holds in the shared hideout, as the server says in its presence answer.</summary>
    internal sealed class SharedLockInfo
    {
        public string Kind, Name, ById;
    }

    /// <summary>
    /// One editor at a time in the shared hideout. Before decorating, building rooms, moving an area or editing the floor plan (Hideout Extensions),
    /// or working on a station (its panel opening, or its upgrade or install), the game asks the server for a lock on that thing:
    /// "decor", "extensions" or "area:" and the station's number. If someone else has it, nothing starts and a notice says who's at
    /// it. Everything's asked for and answered off the main thread. Out of date (someone else has changed the hideout since it was
    /// loaded), the hideout is reloaded first. A lock is given back when the thing closes (found by looking, a few times a
    /// second), and the server drops it anyway if this game goes quiet or leaves. Only in the shared hideout: your own is never locked.
    /// </summary>
    internal static class SharedLocks
    {
        private sealed class Answer
        {
            public bool Ok, NotInside;
            public string Holder, Kind, Why;
            public long Version;
            // The latest change by anyone else.
            public long Other;
        }

        // What this game holds, by kind, and when it last asked for it; and the stations' locks kept a while after an action.
        private static readonly Dictionary<string, float> held = new Dictionary<string, float>();
        private static readonly Dictionary<string, float> holdUntil = new Dictionary<string, float>();
        private static readonly HashSet<string> asking = new HashSet<string>();
        // When decorating or the floor plan was last seen open.
        private static readonly Dictionary<string, float> lastOpen = new Dictionary<string, float>();
        // The others' locks, as the server last said.
        internal static List<SharedLockInfo> Others = new List<SharedLockInfo>();
        // The station whose panel is open now (-1: none).
        private static int panelArea = -1;
        private static bool bypass;
        private static float nextCheck;
        private static Type extensionsPlan, extensionsIcons;

        internal static bool Holding(string kind) => held.ContainsKey(kind);

        internal static string AreaKind(int type) => "area:" + type;

        // ---- asking ----

        private static Answer Ask(string route, string kind)
        {
            string said = RequestHandler.PostJson(route, Json.Write(new { Kind = kind }));
            return string.IsNullOrEmpty(said) ? null : Json.Read<Answer>(said);
        }

        /// <summary>
        /// Takes the lock (never blocking a frame), then runs <paramref name="granted"/> on the main thread; if someone else has it,
        /// says who's at it and runs <paramref name="refused"/>. Outside the shared hideout it just runs <paramref name="granted"/>.
        /// The lock comes first, so nobody else can change the thing while this game catches up with what they've done (the lock's
        /// answer says their latest change, which the position poll can be a second behind with). If the hideout had to be loaded
        /// again for that, the lock is asked for again once it's on the screen and <paramref name="afterReload"/> runs in place of
        /// <paramref name="granted"/> (the scene it was for has gone), so the player needn't ask twice.
        /// </summary>
        internal static async void Want(string kind, Action granted, Action refused = null, Action afterReload = null)
        {
            if (!SharedHideout.In) { granted?.Invoke(); return; }
            if (held.ContainsKey(kind)) { held[kind] = Time.realtimeSinceStartup; granted?.Invoke(); return; }
            if (!asking.Add(kind)) return;
            bool taken = false;
            try
            {
                if (!await Take(kind, refused)) return;
                taken = true;
                // Someone's changed the hideout and this game doesn't show it yet: it's shown first (live; loaded again only if that
                // can't be done, or it's decorating or the floor plan after a layout file changed).
                var fresh = await SharedHideout.ReloadIfStale(kind);
                if (!SharedHideout.In) return;
                if (fresh == SharedHideout.Freshness.Busy) { refused?.Invoke(); return; }
                bool reloaded = fresh == SharedHideout.Freshness.Reloaded;
                if (reloaded)
                {
                    // What was asked for waits until the hideout's on the screen, and the lock's asked for again: it can lapse while
                    // the hideout loads (nothing's sent meanwhile), and be someone else's by then.
                    await SharedHideout.WaitForHideout();
                    taken = false;
                    if (!await Take(kind, refused)) return;
                    taken = true;
                }
                held[kind] = Time.realtimeSinceStartup;
                Plugin.Log.LogInfo($"[siege] shared: took the {kind} lock{(reloaded ? " after the reload" : "")}.");
                if (reloaded && afterReload != null) afterReload();
                else granted?.Invoke();
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"[siege] shared: couldn't take the {kind} lock: " + e.Message);
                refused?.Invoke();
            }
            finally
            {
                asking.Remove(kind);
                // Taken but not kept (busy, gone wrong): given back now rather than left to lapse with the others shut out.
                if (taken && !held.ContainsKey(kind) && SharedHideout.In) GiveBack(kind);
            }
        }

        // The server asked for the lock. False if it's someone else's (they're named) or there's no answer, and refused is run.
        private static async Task<bool> Take(string kind, Action refused)
        {
            var answer = await Task.Run(() => Ask(SiegeIds.RouteSharedLock, kind));
            if (!SharedHideout.In) return false;
            if (answer == null)
            {
                Plugin.Log.LogWarning($"[siege] shared: no answer to the {kind} lock.");
                Tell(Loc.T("shared.lock.failed"));
                refused?.Invoke();
                return false;
            }
            if (answer.NotInside) { SharedHideout.NotInAnyMore(); return false; }
            if (!answer.Ok)
            {
                Plugin.Log.LogInfo($"[siege] shared: the {kind} lock is {answer.Holder}'s: not starting.");
                Tell(Says(kind, answer.Holder));
                refused?.Invoke();
                return false;
            }
            // The latest change by anyone else: caught up with before this game starts on the thing.
            SharedLive.Heard(answer.Other);
            return true;
        }

        private static void GiveBack(string kind) => Task.Run(() =>
        {
            try { Ask(SiegeIds.RouteSharedUnlock, kind); }
            catch (Exception e) { Plugin.Log.LogWarning($"[siege] shared: couldn't give up the {kind} lock (the server drops it by itself): " + e.Message); }
        });

        /// <summary>Gives a lock back (asking the server off the main thread).</summary>
        internal static void Release(string kind)
        {
            if (!held.Remove(kind)) return;
            holdUntil.Remove(kind);
            Plugin.Log.LogInfo($"[siege] shared: gave up the {kind} lock.");
            // What changed at the station while it was held is shown now.
            SharedLive.Released(kind);
            if (SharedHideout.In) GiveBack(kind);
        }

        // "SharedTwo is decorating": for a notification.
        private static string Says(string kind, string name)
        {
            if (kind == "decor") return Loc.T("shared.lock.decor", name);
            if (kind == "extensions") return Loc.T("shared.lock.extensions", name);
            return Loc.T("shared.lock.area", name, AreaOf(kind));
        }


        private static string AreaOf(string kind) => kind.StartsWith("area:") && int.TryParse(kind.Substring(5), out int type) ? SharedHideout.AreaName(type) : kind;

        private static void Tell(string text)
        {
            try { EFT.Communications.NotificationManager.DisplayWarningNotification(text); }
            catch (Exception) { SharedHideout.Say(text); }
        }

        /// <summary>The presence answer's list of who holds what.</summary>
        internal static void Heard(List<SharedLockInfo> locks, string mine)
        {
            Others = (locks ?? new List<SharedLockInfo>()).Where(l => l.ById != mine).ToList();
        }

        // ---- giving them back ----

        // Every frame: the ones that aren't needed any more (decor mode shut, the panel closed) are given back.
        internal static void Update()
        {
            if (!SharedHideout.In)
            {
                if (held.Count > 0 || Others.Count > 0) { held.Clear(); holdUntil.Clear(); lastOpen.Clear(); Others = new List<SharedLockInfo>(); panelArea = -1; }
                return;
            }
            float now = Time.realtimeSinceStartup;
            if (held.Count == 0 || now < nextCheck) return;
            nextCheck = now + .5f;
            foreach (string kind in held.Keys.ToList())
                if (now - held[kind] >= 3f && !Needed(kind, now)) Release(kind);
        }

        private static bool Needed(string kind, float now)
        {
            if (kind == "decor" || kind == "extensions")
            {
                if (kind == "decor" ? SiegeDecor.DecorOn : ExtensionsOpen()) { lastOpen[kind] = now; return true; }
                // Kept until what was saved has gone to the server too (let go first, someone else could start on the layout before
                // it got there, and save over it), but not for more than a few seconds after it's shut.
                return SharedLayouts.Sending && lastOpen.TryGetValue(kind, out float was) && now - was < 10f;
            }
            if (holdUntil.TryGetValue(kind, out float until) && now < until) return true;
            return kind == AreaKind(panelArea);
        }

        // Hideout Extensions' floor plan editor, or its build panel, is open, or an area's being moved on the overview.
        private static bool ExtensionsOpen()
        {
            try
            {
                if (!extensionsLooked)
                {
                    // Found once: it's asked twice a second while a lock's held.
                    extensionsLooked = true;
                    extensionsPlan = AccessTools.TypeByName("HideoutExtensions.FloorPlanEditor");
                    extensionsIcons = AccessTools.TypeByName("HideoutExtensions.OverviewIcons");
                    extensionsEditing = extensionsPlan == null ? null : AccessTools.Property(extensionsPlan, "Editing");
                    extensionsIconsOpen = extensionsIcons == null ? null : AccessTools.Field(extensionsIcons, "open");
                }
                if (extensionsEditing?.GetValue(null) is true) return true;
                if (extensionsMoving?.GetValue(null) is true) return true;
                return extensionsIconsOpen?.GetValue(null) != null;
            }
            catch (Exception) { return false; }
        }

        private static PropertyInfo extensionsMoving, extensionsEditing;
        private static FieldInfo extensionsIconsOpen;
        private static bool extensionsLooked;

        // Hideout Extensions asks before an area (or another mod's thing) is picked up on the overview to be moved: only with the
        // extensions lock, so one player at a time moves things, and the others see the move once it's put down. Held, it goes
        // ahead; otherwise the lock's asked for and the move starts once it's given (or someone else is named, and it doesn't).
        private static bool BeforeMove(string name, Action start)
        {
            if (!SharedHideout.In) return true;
            if (held.ContainsKey("extensions")) { held["extensions"] = Time.realtimeSinceStartup; return true; }
            Want("extensions", start);
            return false;
        }

        private static void HookMoves()
        {
            var api = SiegeRooms.Api();
            if (api == null) return;
            try
            {
                var field = api.GetField("BeforeMove", BindingFlags.Public | BindingFlags.Static);
                extensionsMoving = api.GetProperty("Moving", BindingFlags.Public | BindingFlags.Static);
                if (field == null || field.FieldType != typeof(Func<string, Action, bool>))
                {
                    Plugin.Log.LogWarning("[siege] shared: this Hideout Extensions can't say when an area's picked up: moving areas isn't locked in the shared hideout (update it).");
                    return;
                }
                field.SetValue(null, (Func<string, Action, bool>)BeforeMove);
                Plugin.Log.LogInfo("[siege] shared: moving an area takes the extensions lock in the shared hideout.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] shared: couldn't lock moving areas: " + e.Message); }
        }

        // ---- Hideout Interiors and Hideout Extensions, by name ----

        internal static void Patch()
        {
            Hook("HideoutInteriors.Interiors", "OpenDecor", null, "decor", "decor mode");
            Hook("HideoutExtensions.FloorPlanEditor", "Open", Type.EmptyTypes, "extensions", "the floor plan");
            Hook("HideoutExtensions.OverviewIcons", "Open", null, "extensions", "the build panel");
            HookMoves();
        }

        private static void Hook(string typeName, string method, Type[] args, string kind, string what)
        {
            try
            {
                var type = AccessTools.TypeByName(typeName);
                var target = type == null ? null : args == null ? AccessTools.Method(type, method) : AccessTools.Method(type, method, args);
                if (target == null)
                {
                    if (type != null) Plugin.Log.LogWarning($"[siege] shared: {typeName} has changed (no {method}): {what} won't be locked.");
                    return;
                }
                kinds[Key(target)] = kind;
                new OpeningPatch(target).Enable();
                Plugin.Log.LogInfo($"[siege] shared: {what} takes the {kind} lock in the shared hideout.");
            }
            catch (Exception e) { Plugin.Log.LogWarning($"[siege] shared: couldn't lock {what}: " + e.Message); }
        }

        private static readonly Dictionary<string, string> kinds = new Dictionary<string, string>();

        private static string Key(MethodBase m) => m.DeclaringType.FullName + "." + m.Name;

        // The opening of decor mode, the floor plan or the build panel: only with the lock. Held, or outside the shared hideout, it goes
        // ahead; otherwise it waits for the answer and then opens as it would have.
        private static bool Opening(MethodBase __originalMethod, object[] __args)
        {
            if (!SharedHideout.In || bypass || !kinds.TryGetValue(Key(__originalMethod), out string kind) || held.ContainsKey(kind)) return true;
            // The icon the build panel hangs off may be gone by the time the answer comes.
            var args = __args.ToArray();
            Want(kind, () =>
            {
                if (args.Any(a => a is UnityEngine.Object o && o == null)) return;
                bypass = true;
                try { __originalMethod.Invoke(null, args); }
                catch (Exception e) { Plugin.Log.LogWarning($"[siege] shared: couldn't open it after taking the lock: {e.InnerException?.Message ?? e.Message}"); }
                finally { bypass = false; }
            });
            return false;
        }

        private sealed class OpeningPatch : TargetedPatch
        {
            internal OpeningPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static bool Prefix(MethodBase __originalMethod, object[] __args) => Opening(__originalMethod, __args);
        }

        // ---- stations ----

        internal static void AreaOpened(AreaScreenSubstrate screen, AreaData area)
        {
            if (!SharedHideout.In || area == null) return;
            int type = (int)area.Template.Type;
            if (panelArea >= 0 && panelArea != type) Release(AreaKind(panelArea));
            panelArea = type;
            Want(AreaKind(type), null, () =>
            {
                // Someone else has it: the panel closes again (if a reload hasn't already taken it away).
                if (panelArea == type) panelArea = -1;
                if (screen == null) return;
                try { screen.CloseSelf(); }
                catch (Exception e) { Plugin.Log.LogWarning("[siege] shared: couldn't close the station's panel: " + e.Message); }
            }, () => SharedHideout.ReopenArea(type));
        }

        internal static void AreaClosed()
        {
            if (panelArea < 0) return;
            string kind = AreaKind(panelArea);
            panelArea = -1;
            Release(kind);
        }

        // An upgrade or install that's pressed without the lock waits for it and then goes ahead.
        internal static bool Upgrading(AreaData area, ref Il2CppSystem.Threading.Tasks.Task result)
        {
            if (!SharedHideout.In || bypass || area == null) return true;
            int type = (int)area.Template.Type;
            string kind = AreaKind(type);
            if (held.ContainsKey(kind)) { holdUntil[kind] = Time.realtimeSinceStartup + 20f; return true; }
            result = Il2CppSystem.Threading.Tasks.Task.CompletedTask;
            int level = area.CurrentLevel;
            Want(kind, () =>
            {
                holdUntil[kind] = Time.realtimeSinceStartup + 20f;
                // Someone else's change to it was shown first (built or upgraded just now): what was pressed was for the level
                // that was there, so it's not taken on to the next one.
                if (area.CurrentLevel != level)
                {
                    Plugin.Log.LogInfo($"[siege] shared: {SharedHideout.AreaName(type)} went from level {level} to {area.CurrentLevel} while its lock was asked for: not upgrading it.");
                    Tell(Loc.T("shared.lock.changed", SharedHideout.AreaName(type)));
                    return;
                }
                bypass = true;
                try { _ = area.UpgradeAction(); }
                finally { bypass = false; }
            }, null, () => SharedHideout.ReopenArea(type));
            return false;
        }
    }

    // A station's panel opening or closing: its lock taken or given back.
    internal sealed class SharedAreaOpenPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(AreaScreenSubstrate), nameof(AreaScreenSubstrate.SelectArea));

        [PatchPostfix]
        private static void Postfix(AreaScreenSubstrate __instance, AreaData areaData) => SharedLocks.AreaOpened(__instance, areaData);
    }

    internal sealed class SharedAreaClosePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(AreaScreenSubstrate), nameof(AreaScreenSubstrate.Close));

        [PatchPostfix]
        private static void Postfix() => SharedLocks.AreaClosed();
    }

    internal sealed class SharedAreaUpgradePatch : ModulePatch
    {
        // For calls of our own, such as the retry once the lock's held: the button has its own copy (below).
#pragma warning disable SPT0001
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(AreaData), nameof(AreaData.UpgradeAction));
#pragma warning restore SPT0001

        [PatchPrefix]
        private static bool Prefix(AreaData __instance, ref Il2CppSystem.Threading.Tasks.Task __result) => SharedLocks.Upgrading(__instance, ref __result);
    }

    // The hideout screen's build button has its own copy of UpgradeAction.
    internal sealed class SharedAreaUpgradeButtonPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(HideoutScreenOverlay), nameof(HideoutScreenOverlay.ActionButtonClickedHandler));

        [PatchPrefix]
        private static bool Prefix(AreaData areaData)
        {
            Il2CppSystem.Threading.Tasks.Task ignored = null;
            return !SiegeAreas.Upgrades(areaData) || SharedLocks.Upgrading(areaData, ref ignored);
        }
    }
}
