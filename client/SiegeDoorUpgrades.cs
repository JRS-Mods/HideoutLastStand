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
using Newtonsoft.Json;
using SPT.Common.Http;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HideoutSiege
{
    /// <summary>What the game's interaction check finds at one of the siege's places in the hideout.</summary>
    internal sealed class SiegeDoorInteractive : InteractableObject
    {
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
        internal sealed class Cost { [JsonProperty("template")] public string Template; [JsonProperty("count")] public int Count; }

        internal sealed class Upgrade
        {
            [JsonProperty("id")] public string Id;
            [JsonProperty("name")] public string Name;
            [JsonProperty("description")] public string Description;
            [JsonProperty("seconds")] public long Seconds;
            [JsonProperty("place")] public string Place = "door";
            [JsonProperty("repairs")] public string Repairs;
            // One you can have again once it's done (the tablet): asked for, not built.
            [JsonProperty("order")] public bool Order;
            [JsonProperty("cost")] public List<Cost> Cost = new List<Cost>();
            [JsonProperty("state")] public string State;
            [JsonProperty("completeAt")] public long CompleteAt;
            [JsonProperty("locked")] public string Locked;
        }

        private sealed class Reply
        {
            [JsonProperty("upgrades")] public List<Upgrade> Upgrades = new List<Upgrade>();
            [JsonProperty("damage")] public List<SiegeDamagePart> Damage = new List<SiegeDamagePart>();
            [JsonProperty("points")] public int Points;
            // Whether the siege's rooms can be built.
            [JsonProperty("rooms")] public bool Rooms;
            [JsonProperty("barracks")] public bool Barracks;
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
        private static float nextLook, refetchAt;

        private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        private static bool Fetch()
        {
            try { reply = JsonConvert.DeserializeObject<Reply>(RequestHandler.PostJson(SiegeIds.RouteProjects, SiegeBackend.Hello)) ?? new Reply(); fetchedAt = Time.unscaledTime; return true; }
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

        internal static void Patch(Harmony harmony)
        {
            var actions = AccessTools.Method(typeof(InteractionContextHelper), nameof(InteractionContextHelper.GetAvailableActions), new[] { typeof(GamePlayerOwner), typeof(IInteractive) });
            if (actions == null) { Plugin.Log.LogWarning("[siege] The interaction prompt has moved: nothing can be built for the siege from the hideout."); return; }
            harmony.Patch(actions, prefix: new HarmonyMethod(typeof(SiegeDoorUpgrades), nameof(Actions)));
        }

        // Every couple of seconds while you're in the hideout: the prompts are put in once a visit.
        internal static void Update()
        {
            if (Time.unscaledTime < nextLook) return;
            nextLook = Time.unscaledTime + 2f;
            if (refetchAt > 0f && Time.unscaledTime >= refetchAt) { refetchAt = 0f; Fetch(); SiegeScars.Show(reply.Damage); }
            zones.RemoveAll(z => z == null);
            if (zones.Count > 0 || !Singleton<GameWorld>.Instantiated || !(Singleton<GameWorld>.Instance is HideoutGameWorld) || !Singleton<HideoutRepresentation>.Instantiated) return;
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
            try { __result = here.Place == "door" ? AtDoor() : AtSecurity(here.Place); }
            catch (Exception e)
            {
                Plugin.Log.LogError("[siege] The siege's build prompt failed: " + e);
                __result = new AvailableInteractionState();
            }
            return false;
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
                foreach (var repair in reply.Upgrades.Where(u => u.Place == "repair" && u.Repairs != "frontdoor" && reply.Damage.Any(d => d.Kind == u.Repairs)))
                    Offer(state, repair, false);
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
            state.Actions.Add(new InteractionAction { Name = next.Repairs != null || next.Order ? next.Name.ToLower() : Loc.T("build.build", next.Name.ToLower()), Disabled = !can, Action = () => Build(next) });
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

        private static ItemRequirement[] Requirements(Upgrade upgrade)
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
                hideout._session.StartImprovement(upgrade.Id, EAreaType.Stash, handover);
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
            => state.Actions.Add(new InteractionAction { Name = text, Disabled = true, Action = () => { } });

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

        internal static void Show(List<SiegeDamagePart> damage)
        {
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
            foreach (var part in damage)
            {
                // On the floor, or not at all: one left at the height it was broken at hung across the doorway.
                if (!Physics.Raycast(part.At + Vector3.up * .5f, Vector3.down, out var floor, 3f, EFTHardSettings.Instance.MOVEMENT_MASK, QueryTriggerInteraction.Ignore)) continue;
                Vector3 at = floor.point;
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
            Plugin.Log.LogInfo($"[siege] {damage.Count} things a siege broke are still broken in the hideout.");
        }
    }
}
