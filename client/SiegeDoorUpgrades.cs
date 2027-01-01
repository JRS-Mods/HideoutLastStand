using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.Communications;
using EFT.Hideout;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using JsonType;
using System.Text.Json.Serialization;
using SPTushonka.Common.Http;
using UnityEngine;
using Object = UnityEngine.Object;
using System.Reflection;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    /// <summary>What the game's interaction check finds at one of the siege's places in the hideout.</summary>
    internal sealed class SiegeDoorInteractive : InteractableObject
    {
        public SiegeDoorInteractive(System.IntPtr pointer) : base(pointer) { }

        // "door" (just inside the front door) or "security" (at the Security station).
        internal string Place = "door";
    }

    /// <summary>Something a siege broke, as the server keeps it until it's repaired.</summary>
    internal sealed class SiegeDamagePart
    {
        public string Kind, Name, Key;
        public float X, Y, Z;
        [JsonIgnore] internal Vector3 At => new Vector3(X, Y, Z);
    }

    /// <summary>
    /// What you build for the siege in the hideout. At the front door: its upgrades, and its repair once a siege has blown
    /// it. At the Security station: its unlocks, and repairs to the walls and defences they blew up. Your interact key
    /// shows what's next, what it costs (and what you have of each), how long it takes, and why it's locked if it is.
    /// Building takes the items as a hideout upgrade does.
    /// </summary>
    internal static class SiegeDoorUpgrades
    {
        internal sealed class Cost { [JsonPropertyName("template")] public string Template; [JsonPropertyName("count")] public int Count; }

        internal sealed class Upgrade
        {
            [JsonPropertyName("id")] public string Id;
            [JsonPropertyName("name")] public string Name;
            [JsonPropertyName("description")] public string Description;
            [JsonPropertyName("seconds")] public long Seconds;
            [JsonPropertyName("place")] public string Place = "door";
            [JsonPropertyName("repairs")] public string Repairs;
            // One you can have again once it's done (the tablet): asked for, not built.
            [JsonPropertyName("order")] public bool Order;
            [JsonPropertyName("cost")] public List<Cost> Cost = new List<Cost>();
            [JsonPropertyName("state")] public string State;
            [JsonPropertyName("completeAt")] public long CompleteAt;
            [JsonPropertyName("locked")] public string Locked;
        }

        private sealed class Reply
        {
            [JsonPropertyName("upgrades")] public List<Upgrade> Upgrades = new List<Upgrade>();
            [JsonPropertyName("damage")] public List<SiegeDamagePart> Damage = new List<SiegeDamagePart>();
            [JsonPropertyName("points")] public int Points;
            // Whether the siege's rooms can be built.
            [JsonPropertyName("rooms")] public bool Rooms;
            [JsonPropertyName("barracks")] public bool Barracks;
        }

        /// <summary>The Barracks is built (asked of the server, as it's not known outside the hideout).</summary>
        internal static bool BarracksBuilt()
        {
            if (fetchedAt < 0f || Time.unscaledTime - fetchedAt > 30f) Fetch();
            return reply.Barracks;
        }

        private static float fetchedAt = -1f;

        private static Reply reply = new Reply();
        private static readonly List<GameObject> zones = new List<GameObject>();
        private static float nextLook, refetchAt, nextSettle;

        private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        private static bool Fetch()
        {
            try
            {
                reply = Json.Read<Reply>(RequestHandler.PostJson(SiegeIds.RouteProjects, SiegeBackend.Hello)) ?? new Reply();
                fetchedAt = Time.unscaledTime;
                if (Singleton<GameWorld>.Instantiated && Interop.IsHideout(Singleton<GameWorld>.Instance)) SiegeRepairs.Refresh(reply.Upgrades, reply.Damage);
                return true;
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't ask what you've built for the siege: " + e.Message); reply = new Reply(); return false; }
        }

        /// <summary>
        /// For the siege about to start, the playing profile's: the front door's upgrades that hold, the unlocks built, what's
        /// broken and the defence points. Asked of the server; a front door they blew and nobody's repaired holds for nothing.
        /// </summary>
        internal static (int Door, List<string> Unlocks, List<SiegeDamagePart> Damage, int Points) ForSiege()
        {
            Fetch();
            bool doorBroken = reply.Damage.Any(d => d.Kind == "frontdoor");
            int door = doorBroken ? 0 : reply.Upgrades.Where(u => u.Place == "door").TakeWhile(u => u.State == "built" || (u.State == "building" && u.CompleteAt > 0 && u.CompleteAt <= Now)).Count();
            var unlocks = reply.Upgrades.Where(u => u.Place != "door" && u.Place != "repair" && !u.Order && (u.State == "built" || (u.State == "building" && u.CompleteAt > 0 && u.CompleteAt <= Now))).Select(u => u.Id).ToList();
            return (door, unlocks, reply.Damage, reply.Points);
        }

        // ---- the prompts, in the hideout -----------------------------------------------------------------------

        internal static void Patch()
        {
            var actions = AccessTools.Method(typeof(InteractionContextHelper), nameof(InteractionContextHelper.GetAvailableActions), new[] { typeof(GamePlayerOwner), typeof(IInteractive) });
            if (actions == null) { Plugin.Log.LogWarning("[siege] The interaction prompt has moved: nothing can be built for the siege from the hideout."); return; }
            new ActionsPatch(actions).Enable();
        }

        /// <summary>What's broken, as the server last said.</summary>
        internal static List<SiegeDamagePart> Damage => reply.Damage;

        // What was blown and isn't rebuilt isn't in the hideout (SiegeDecor.HideBlown, SiegeShutters.HideBlown).
        private static void HideBlown()
        {
            try
            {
                SiegeDecor.HideBlown(reply.Damage);
                SiegeShutters.HideBlown(reply.Damage);
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't take the blown defences out of the hideout: " + e.Message); }
        }

        // Every couple of seconds while you're in the hideout: the prompts are put in once a visit.
        internal static void Update()
        {
            // Decor mode opened or shut: what's hidden for being blown is shown for it (or hidden again) at once.
            if (zones.Count > 0 && Time.unscaledTime < nextLook && SiegeDecor.DecorChanged) nextLook = 0f;
            if (Time.unscaledTime < nextLook) return;
            nextLook = Time.unscaledTime + 2f;
            // A repair that's finished while you're here: asked again, so the server settles it and what it mended goes (its
            // rubble, and its repair, which was offered again for its cost as if nothing had been done) without leaving the hideout.
            if (refetchAt <= 0f && Time.unscaledTime >= nextSettle && zones.Count > 0
                && reply.Upgrades.Any(u => u.Repairs != null && u.State == "building" && u.CompleteAt > 0 && u.CompleteAt <= Now))
            {
                refetchAt = Time.unscaledTime;
                nextSettle = Time.unscaledTime + 10f;
            }
            // One started from the Surveillance area's screen: the prompts here are told too.
            if (refetchAt <= 0f && zones.Count > 0 && SiegeRepairs.Tick()) refetchAt = Time.unscaledTime + 2f;
            if (refetchAt > 0f && Time.unscaledTime >= refetchAt) { refetchAt = 0f; Fetch(); SiegeScars.Show(reply.Damage); }
            // Some had no floor under them yet (the hideout's still loading its colliders as you come in): again, until they do.
            else if (SiegeScars.Missing) SiegeScars.Show(reply.Damage, true);
            zones.RemoveAll(z => z == null);
            bool hideout = Singleton<GameWorld>.Instantiated && Interop.IsHideout(Singleton<GameWorld>.Instance) && Singleton<HideoutRepresentation>.Instantiated;
            if (zones.Count > 0 && hideout) HideBlown();
            if (zones.Count > 0 || !hideout) return;
            var style = GameObject.Find("STYLE");
            if (style == null) return;
            Fetch();
            // The front door's repair and upgrades are at the Security station, with the rest.
            // In front of the Security station's own things, so its panel's still yours to open.
            var security = Object.FindObjectsOfType<HideoutArea>().FirstOrDefault(a => a.AreaTemplate != null && a.AreaTemplate.Type == EAreaType.Security);
            if (security != null)
            {
                var parts = security.GetComponentsInChildren<Renderer>().Where(r => r.enabled).ToList();
                Vector3 centre = parts.Count > 0 ? parts.Aggregate(parts[0].bounds, (b, r) => { b.Encapsulate(r.bounds); return b; }).center : security.transform.position;
                Zone("security", style.scene, new Vector3(centre.x, security.transform.position.y + 1.6f, centre.z), security.transform.rotation, new Vector3(.5f, .5f, .5f));
            }
            SiegeScars.Show(reply.Damage);
            HideBlown();
            Plugin.Log.LogInfo($"[siege] The siege's builds are in the hideout: {reply.Upgrades.Count(u => Current(u, out _) == "built")} of {reply.Upgrades.Count} built, {reply.Damage.Count} things to repair, {reply.Points} defence points.");
        }

        internal static void Zone(string place, UnityEngine.SceneManagement.Scene scene, Vector3 at, Quaternion facing, Vector3 size, Transform parent = null)
        {
            var zone = new GameObject("Hideout Siege builds: " + place) { layer = LayerMask.NameToLayer("Interactive") };
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(zone, scene);
            zone.transform.SetPositionAndRotation(at, facing);
            if (parent != null) zone.transform.SetParent(parent, true);
            var box = zone.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = size;
            zone.AddComponent<SiegeDoorInteractive>().Place = place;
            // The front door's and the Security station's are made once a visit; a room's or the sentry's go with it.
            if (parent == null) zones.Add(zone);
        }

        private static bool Actions(GamePlayerOwner owner, IInteractive interactive, ref AvailableInteractionState __result)
        {
            if (!(interactive is SiegeDoorInteractive here)) return true;
            try { __result = here.Place == "door" ? AtDoor() : here.Place.StartsWith(RepairPlace) ? AtRepair(here.Place.Substring(RepairPlace.Length)) : AtSecurity(here.Place); }
            catch (Exception e)
            {
                Plugin.Log.LogError("[siege] The siege's build prompt failed: " + e);
                __result = new AvailableInteractionState();
            }
            return false;
        }

        private sealed class ActionsPatch : TargetedPatch
        {
            internal ActionsPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static bool Prefix(GamePlayerOwner owner, IInteractive interactive, ref AvailableInteractionState __result) => Actions(owner, interactive, ref __result);
        }

        private static AvailableInteractionState AtDoor()
        {
            var state = new AvailableInteractionState();
            var repair = reply.Upgrades.FirstOrDefault(u => u.Repairs == "frontdoor");
            if (repair != null && reply.Damage.Any(d => d.Kind == "frontdoor")) Offer(state, repair, true);
            var doors = reply.Upgrades.Where(u => u.Place == "door").ToList();
            Upgrade next = doors.FirstOrDefault(u => Current(u, out _) != "built");
            if (doors.Count == 0) Info(state, Loc.T("build.doorNoServer"));
            else if (next == null) Info(state, Loc.T("build.doorDone"));
            else Offer(state, next, state.Actions.Count == 0);
            state.InitSelected();
            return state;
        }

        // Where a siege broke something ("repair:" and the damage's kind): its repair, right there, as at the Security station.
        internal const string RepairPlace = "repair:";

        private static AvailableInteractionState AtRepair(string kinds)
        {
            var state = new AvailableInteractionState();
            bool any = false, first = true;
            foreach (string kind in kinds.Split('+'))
            {
                var fix = reply.Upgrades.FirstOrDefault(u => u.Repairs == kind);
                if (fix == null || !reply.Damage.Any(d => d.Kind == kind)) continue;
                any = true;
                Offer(state, fix, first);
                first = false;
            }
            if (!any) Info(state, Loc.T(reply.Upgrades.Any(u => u.Place == "repair") ? "build.repaired" : "build.unlocksNoServer"));
            state.InitSelected();
            return state;
        }

        /// <summary>
        /// In the hideout, a door in a doorway where something was blown (the shutter fitted to it): its prompt offers the
        /// repair too, under the door's own. The rubble's spot is against the door, and the door's own reach covers it from the
        /// door's side, so looking down at the rubble there gave only the door's prompt.
        /// </summary>
        internal static void AtDoorway(IInteractive interactive, AvailableInteractionState state)
        {
            if (state?.Actions == null || SiegeLauncher.InSiege || SiegeScars.Zones.Count == 0 || !(interactive is Component door) || door == null) return;
            if (!(interactive is Door) && door.GetType().Name.IndexOf("Door", StringComparison.OrdinalIgnoreCase) < 0) return;
            Vector3 at = door.transform.position;
            var near = SiegeScars.Zones.Where(z => z != null && Mathf.Abs(z.transform.position.y - at.y) < 2f)
                .Select(z => (Zone: z, Far: new Vector2(z.transform.position.x - at.x, z.transform.position.z - at.z).magnitude))
                .Where(z => z.Far < 1.6f).OrderBy(z => z.Far).Select(z => z.Zone).FirstOrDefault();
            if (near == null) return;
            var kinds = near.Place.Substring(RepairPlace.Length).Split('+');
            if (!reply.Damage.Any(d => kinds.Contains(d.Kind))) return;
            foreach (var action in AtRepair(string.Join("+", kinds)).Actions)
                if (!state.Actions.Any(a => a.Name == action.Name)) state.Actions.Add(action);
        }

        // The repairs first (at the Security station), then each unlock built here: what's built, what's being built, and
        // what you can build next. The Surveillance and Shutter control rooms have their own.
        private static AvailableInteractionState AtSecurity(string place = "security")
        {
            var state = new AvailableInteractionState();
            if (place == "security")
            {
                // The front door first: its repair if they blew it, then its next upgrade.
                var fix = reply.Upgrades.FirstOrDefault(u => u.Repairs == "frontdoor");
                if (fix != null && reply.Damage.Any(d => d.Kind == "frontdoor")) Offer(state, fix, false);
                var nextDoor = reply.Upgrades.Where(u => u.Place == "door").FirstOrDefault(u => Current(u, out _) != "built");
                if (nextDoor != null) Offer(state, nextDoor, false);
            }
            if (place == "security")
            {
                // Everything at once when more than one kind's broken (or it's under way), as at Surveillance.
                var all = reply.Upgrades.FirstOrDefault(u => u.Repairs == "all");
                if (all != null && (Current(all, out _) == "building" || (all.Locked == null && reply.Damage.Select(d => d.Kind).Distinct().Count() > 1)))
                    Offer(state, all, false);
                foreach (var repair in reply.Upgrades.Where(u => u.Place == "repair" && u.Repairs != "frontdoor" && u.Repairs != "all" && reply.Damage.Any(d => d.Kind == u.Repairs)))
                    Offer(state, repair, false);
            }
            var unlocks = reply.Upgrades.Where(u => u.Place == place).ToList();
            if (unlocks.Count == 0) Info(state, Loc.T("build.unlocksNoServer"));
            var built = unlocks.Where(u => Current(u, out _) == "built").Select(u => u.Name).ToList();
            if (built.Count > 0) Info(state, Loc.T("build.built", string.Join(", ", built)));
            int offered = 0;
            foreach (var u in unlocks.Where(u => Current(u, out _) != "built"))
            {
                // A few at a time: the list would run off the screen.
                if (Current(u, out _) == "building" || offered < 3 || u.Order) { Offer(state, u, false); if (Current(u, out _) != "building" && !u.Order) offered++; }
            }
            Info(state, Loc.T("build.points", reply.Points));
            state.InitSelected();
            return state;
        }

        // What it is, and either how long it's got left or the button to build it with its cost under it.
        private static void Offer(AvailableInteractionState state, Upgrade next, bool full)
        {
            if (Current(next, out long completeAt) == "building")
            {
                Info(state, completeAt > 0 ? Loc.T("build.beingBuiltLeft", next.Name, Duration(completeAt - Now)) : Loc.T("build.beingBuilt", next.Name));
                return;
            }
            ItemRequirement[] cost = Requirements(next);
            bool can = next.Locked == null && cost.All(r => r.Fulfilled);
            state.Actions.Add(new InteractionAction { Name = next.Repairs != null || next.Order ? next.Name.ToLower() : Loc.T("build.build", next.Name.ToLower()), Disabled = !can, Action = new System.Action(() => Build(next)) });
            if (next.Locked != null) { Info(state, "  " + Loc.T("build.locked", next.Locked)); if (!full) return; }
            Info(state, "  " + string.Join(", ", cost.Select(r => $"{r.ItemName} {Count(r.UserItemsCount)}/{Count(r.IntCount)}")) + "  ·  " + Duration(next.Seconds));
            if (full) Info(state, next.Description);
        }

        // The hideout's own records first (a build that finished since the server last said), then the server's.
        private static string Current(Upgrade upgrade, out long completeAt)
        {
            completeAt = upgrade.CompleteAt;
            // A repair the hideout remembers as done but the server says is wanted again: something's broken it since.
            var records = upgrade.Repairs == null && !upgrade.Order && Singleton<HideoutRepresentation>.Instantiated ? Singleton<HideoutRepresentation>.Instance.ImprovementController?._improvementDataBy : null;
            if (records != null && records.TryGetValue(upgrade.Id, out ImprovementData data))
            {
                completeAt = data.CompleteTimestamp;
                return data.Completed || (data.CompleteTimestamp > 0 && data.CompleteTimestamp <= Now) ? "built" : "building";
            }
            if (upgrade.State == "building" && upgrade.CompleteAt > 0 && upgrade.CompleteAt <= Now) return "built";
            return upgrade.State ?? "none";
        }

        internal static ItemRequirement[] Requirements(Upgrade upgrade)
        {
            var list = upgrade.Cost.Select(c => new ItemRequirement { TemplateId = c.Template, IntCount = c.Count }).ToArray();
            if (Singleton<HideoutRepresentation>.Instantiated)
                foreach (ItemRequirement r in list) r.Test(Singleton<HideoutRepresentation>.Instance.AllStashItems);
            return list;
        }

        private static void Build(Upgrade upgrade)
        {
            try
            {
                HideoutRepresentation hideout = Singleton<HideoutRepresentation>.Instance;
                ItemRequirement[] cost = Requirements(upgrade);
                if (upgrade.Locked != null) { NotificationManager.DisplayWarningNotification(upgrade.Locked); return; }
                if (!cost.All(r => r.Fulfilled)) { NotificationManager.DisplayWarningNotification(Loc.T("build.missing")); return; }
                var handover = hideout.GetItemReferences(cost).Select(r => new ItemToHandover(r.Item, r.Count)).ToList();
                hideout._session.StartImprovement(upgrade.Id, EAreaType.Stash, handover.ToIl2CppList());
                upgrade.State = "building";
                upgrade.CompleteAt = Now + upgrade.Seconds;
                refetchAt = Time.unscaledTime + 3f;
                NotificationManager.DisplayMessageNotification(Loc.T("build.started", upgrade.Name, Duration(upgrade.Seconds)));
                Plugin.Log.LogInfo($"[siege] Started {upgrade.Name.ToLowerInvariant()} with {handover.Count} item stack(s) from the stash.");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("[siege] Couldn't start building it: " + e);
                NotificationManager.DisplayWarningNotification(Loc.T("build.failed"));
            }
        }

        private static void Info(AvailableInteractionState state, string text)
            => state.Actions.Add(new InteractionAction { Name = text, Disabled = true, Action = new System.Action(() => { }) });

        private static string Count(int n) => n >= 10000 ? n.ToString("N0") : n.ToString();

        private static string Duration(long seconds)
        {
            TimeSpan t = TimeSpan.FromSeconds(Math.Max(0, seconds));
            return t.TotalHours >= 1 ? Loc.T("time.hoursMinutes", (int)t.TotalHours, t.Minutes.ToString("00")) : t.TotalMinutes >= 1 ? Loc.T("time.minutes", t.Minutes) : Loc.T("time.seconds", t.Seconds);
        }
    }

    /// <summary>
    /// What a siege broke, still broken in the hideout: scorched and strewn with rubble where they blew the front door or a
    /// wall, and where a defence of yours was blown up. It goes once it's repaired.
    /// </summary>
    internal static class SiegeScars
    {
        private static GameObject root;
        // Parts with no floor found under them the last time, and how many times that's been tried this visit.
        private static int missing, tries;
        private const int Tries = 15;

        /// <summary>Some weren't put down (no floor under them yet) and it's still worth trying again.</summary>
        internal static bool Missing => missing > 0 && tries < Tries && root != null;

        /// <summary>The repair spots at the rubble, as last put down (a door beside one offers its repair too).</summary>
        internal static readonly List<SiegeDoorInteractive> Zones = new List<SiegeDoorInteractive>();

        internal static void Show(List<SiegeDamagePart> damage, bool again = false)
        {
            tries = again ? tries + 1 : 0;
            missing = 0;
            Zones.Clear();
            if (root != null) Object.Destroy(root);
            root = null;
            if (damage == null || damage.Count == 0) return;
            var style = GameObject.Find("STYLE");
            if (style == null) return;
            root = new GameObject("Hideout Siege damage");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, style.scene);
            var look = SiegeBlastLook.Rubble();
            var scorch = new Material(Shader.Find("Sprites/Default")) { color = new Color(.04f, .035f, .03f, .7f) };
            var random = new System.Random(7);
            // Where each repair's put down, and what it's for: one there already, near enough, offers this kind's repair too
            // (the front door's shutter blown in the doorway beside the door: two spots in one and the second was out of reach).
            var zonesAt = new List<(List<string> Kinds, Vector3 At)>();
            var floors = new List<Vector3>();
            foreach (var part in damage)
            {
                // On the floor, or not at all: one left at the height it was broken at hung across the doorway.
                // Hideout Extensions' rooms are floored on the Default layer, not the hideout's floor layers.
                if (!Physics.Raycast(part.At + Vector3.up * .5f, Vector3.down, out var floor, 3f, EFTHardSettings.Instance.MOVEMENT_MASK | 1 << LayerMask.NameToLayer("Default"), QueryTriggerInteraction.Ignore)) { missing++; continue; }
                Vector3 at = floor.point;
                // Its repair, where it is: look down at the rubble and it's there, not only at the Security station. Low over
                // the floor, so a door or a shutter's switch in the doorway it's in is still yours to use. Not where one's
                // already offered (two blown defences side by side).
                var near = zonesAt.FirstOrDefault(z => (z.At - at).sqrMagnitude < 1.5f * 1.5f);
                if (near.Kinds == null) zonesAt.Add((new List<string> { part.Kind }, at));
                else if (!near.Kinds.Contains(part.Kind)) near.Kinds.Add(part.Kind);
                // The front door gets rubble, not a dark patch in front of it.
                if (part.Kind != "frontdoor")
                {
                    var mark = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    Object.Destroy(mark.GetComponent<Collider>());
                    mark.transform.SetParent(root.transform, false);
                    mark.transform.SetPositionAndRotation(at + Vector3.up * .01f, Quaternion.Euler(90f, (float)random.NextDouble() * 360f, 0f));
                    mark.transform.localScale = Vector3.one * (part.Kind == "defence" ? 1.4f : 2.2f);
                    mark.GetComponent<MeshRenderer>().sharedMaterial = scorch;
                }
                for (int i = 0; i < (part.Kind == "defence" ? 6 : 12); i++)
                {
                    var rock = new GameObject("rubble");
                    rock.transform.SetParent(root.transform, false);
                    float angle = (float)random.NextDouble() * Mathf.PI * 2f, r = (float)random.NextDouble() * 1.1f;
                    rock.transform.position = at + new Vector3(Mathf.Cos(angle) * r, .03f, Mathf.Sin(angle) * r);
                    rock.transform.rotation = Quaternion.Euler((float)random.NextDouble() * 360f, (float)random.NextDouble() * 360f, 0f);
                    rock.transform.localScale = Vector3.one * (.06f + (float)random.NextDouble() * .12f);
                    rock.AddComponent<MeshFilter>().sharedMesh = SiegeBlastLook.Rock(i);
                    rock.AddComponent<MeshRenderer>().sharedMaterial = look;
                }
            }
            foreach (var (kinds, at) in zonesAt)
                SiegeDoorUpgrades.Zone(SiegeDoorUpgrades.RepairPlace + string.Join("+", kinds), style.scene, at + Vector3.up * .3f, Quaternion.identity, new Vector3(1.2f, .5f, 1.2f), root.transform);
            Zones.AddRange(root.GetComponentsInChildren<SiegeDoorInteractive>(true));
            if (missing == 0 || tries == 0 || tries >= Tries)
                Plugin.Log.LogInfo($"[siege] {damage.Count} things a siege broke are still broken in the hideout{(missing > 0 ? $" ({missing} with no floor found under them{(tries >= Tries ? ", left out" : " yet")})" : "")}.");
        }
    }
}
