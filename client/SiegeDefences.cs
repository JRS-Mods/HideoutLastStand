using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Comfort.Common;
using Diz.Resources;
using EFT;
using EFT.Hideout;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.UI;
using System.Text.Json.Serialization;
using SPTushonka.Common.Http;
using UnityEngine;
using Object = UnityEngine.Object;
using System.Reflection;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    /// <summary>Loads what the sentries are made of, while the screen's black.</summary>
    internal static class SiegeDefences
    {
        internal static bool Loaded { get; private set; }

        internal static async void Load()
        {
            Loaded = false;
            try
            {
                var factory = Singleton<ItemFactory>.Instance;
                var keys = new List<ResourceKey> { new ResourceKey { path = SiegeGun.Bundle } };
                foreach (string template in new[] { SiegeGun.BeltTemplate, SiegeGun.RoundTemplate })
                    keys.Add(factory.CreateItem(MongoID.Generate(), template, null).Prefab);
                await Singleton<ObjectsFactory>.Instance.LoadBundlesAndCreatePools(ObjectsFactory.PoolsCategory.Raid, ObjectsFactory.AssemblyType.Local, keys.ToIl2CppList(), Diz.Jobs.JobYieldPriority.General, null, ObjectsFactory.DefaultCancellationToken).AsManaged();
                Loaded = true;
                Plugin.Log.LogInfo("[siege] The sentries are loaded.");
                SiegeGun.SpawnIfWaiting();
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't load the sentries: " + e); }
        }

        // How the hideout's concrete takes a bullet, copied once from its walls.
        private static EFT.Ballistics.BallisticCollider bulletSample;

        /// <summary>A box that stops bullets like the hideout's walls (with its own surface's hits and dust). False if there's nothing to copy.</summary>
        internal static bool BulletBox(Transform parent, Vector3 centre, Vector3 size, EFT.Ballistics.MaterialType surface)
        {
            if (bulletSample == null)
                bulletSample = UnityEngine.Object.FindObjectsOfType<EFT.Ballistics.BallisticCollider>()
                    .FirstOrDefault(b => b.name.StartsWith("Hideout_Wall_", StringComparison.Ordinal) && b.name.IndexOf("BALLISTIC", StringComparison.Ordinal) >= 0);
            if (bulletSample == null) return false;
            var go = new GameObject("Hideout Siege bullet surface") { layer = bulletSample.gameObject.layer };
            go.SetActive(false);
            go.transform.SetParent(parent, false);
            var box = go.AddComponent<BoxCollider>();
            box.center = centre;
            box.size = size;
            var hit = go.AddComponent<EFT.Ballistics.BallisticCollider>();
            hit._presetId = bulletSample._presetId;
            hit.HitType = bulletSample.HitType;
            hit.TypeOfMaterial = surface;
            hit.PenetrationLevel = 100f;
            hit.PenetrationChance = 0f;
            hit.RicochetChance = bulletSample.RicochetChance;
            hit.FragmentationChance = bulletSample.FragmentationChance;
            hit.TrajectoryDeviationChance = bulletSample.TrajectoryDeviationChance;
            hit.TrajectoryDeviation = bulletSample.TrajectoryDeviation;
            go.SetActive(true);
            return true;
        }

        internal static void Reset()
        {
            Loaded = false;
            bulletSample = null;
            SiegeSandbags.Reset();
            SiegeWireTrap.Reset();
            SiegeDecor.Reset();
            SiegeRebuild.Reset();
            SiegeCctv.Reset();
            SiegeShutters.Reset();
            SiegePower.Reset();
            SiegeGun.Reset();
            SiegeStations.Reset();
            SiegeMannequins.Reset();
            SiegeMoves.Reset();
            SiegeStash.Reset();
            SiegeAsk.Reset();
        }
    }

    /// <summary>The Medstation and Nutrition Unit each work once per break for each player, and better the more they're upgraded.</summary>
    internal static class SiegeStations
    {
        private static readonly float[] Healing = { 0f, .4f, .7f, 1f }, Feeding = { 0f, 30f, 60f, 100f };
        private static readonly Dictionary<EAreaType, int> lastUsed = new Dictionary<EAreaType, int>();

        internal static bool Works(EAreaType type) => type == EAreaType.MedStation || type == EAreaType.Kitchen || type == EAreaType.Stash;

        internal static AvailableInteractionState ActionsFor(Component part, GamePlayerOwner owner)
        {
            var area = part.GetComponentInParent<HideoutArea>();
            if (area == null || !Works(area.AreaTemplate.Type)) return null;
            var type = area.AreaTemplate.Type;
            if (type == EAreaType.Stash) return SiegeStash.ActionsFor(owner);
            HideoutCopy.Levels().TryGetValue(type, out int level);
            if (level < 1) return null;
            level = Mathf.Min(level, Healing.Length - 1);
            string name = type == EAreaType.MedStation ? Loc.T("prompt.medstation") : Loc.T("prompt.kitchen");
            if (SiegeState.Phase != SiegePhase.Prep && SiegeState.Phase != SiegePhase.Intermission)
                return new AvailableInteractionState { Error = Loc.T("prompt.betweenWaves") };
            if (lastUsed.TryGetValue(type, out int wave) && wave == SiegeState.Wave)
                return new AvailableInteractionState { Error = Loc.T("prompt.used") };
            return new AvailableInteractionState
            {
                Actions = new List<InteractionAction>
                {
                    new InteractionAction
                    {
                        Name = name,
                        Action = new System.Action(() =>
                        {
                            lastUsed[type] = SiegeState.Wave;
                            Use(type, level, owner.Player);
                            owner.Player.UpdateInteractionCast();
                        }),
                    },
                }.ToIl2CppList(),
            };
        }

        private static void Use(EAreaType type, int level, Player player)
        {
            var health = player.ActiveHealthController;
            if (health == null) return;
            if (type == EAreaType.Kitchen)
            {
                health.ChangeEnergy(Feeding[level]);
                health.ChangeHydration(Feeding[level]);
                SiegeState.Notify(Loc.T("notice.fed"));
                return;
            }
            Plugin.Instance.StartCoroutine(Heal(health, Healing[level]));
        }

        // Healing takes half what's left of the break (a player's word, 2026-12-13: it was all at once): broken parts mended
        // and what's wrong with you (bleeding, fractures, and the whole body's: pain, tremor, a contusion) gone at the start,
        // then health back a little at a time. A wave that starts first ends it where it's got to.
        private static IEnumerator Heal(EFT.HealthSystem.ActiveHealthController health, float share)
        {
            float left = SiegeState.CountdownUntil - Time.time;
            float takes = Mathf.Clamp(left * .5f, MinHeal, MaxHeal);
            var parts = new List<EBodyPart>();
            var want = new Dictionary<EBodyPart, float>();
            try
            {
                foreach (EBodyPart part in Enum.GetValues(typeof(EBodyPart)))
                {
                    if (part == EBodyPart.Common) continue;
                    if (health.GetBodyPartHealth(part).AtMinimum) health.RestoreBodyPart(part, 0f);
                    health.RemoveNegativeEffects(part);
                    var now = health.GetBodyPartHealth(part);
                    float target = Mathf.Max(now.Current, now.Maximum * share);
                    if (target > now.Current + .01f) { parts.Add(part); want[part] = target; }
                }
                health.RemoveNegativeEffects(EBodyPart.Common);
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] The Medstation couldn't mend you: " + e.Message); }
            Plugin.Log.LogInfo($"[siege] The Medstation: {parts.Count} parts to heal over {takes:F0} s.");
            SiegeState.Notify(Loc.T("notice.patching", Mathf.CeilToInt(takes)), 3f);
            float started = Time.time, done = 0f;
            while (done < 1f)
            {
                yield return new WaitForSeconds(.5f);
                if (health == null || !health.IsAlive) yield break;
                bool fighting = SiegeState.Phase != SiegePhase.Prep && SiegeState.Phase != SiegePhase.Intermission;
                float now = fighting ? 1f : Mathf.Clamp01((Time.time - started) / takes);
                try
                {
                    foreach (var part in parts)
                    {
                        var hp = health.GetBodyPartHealth(part);
                        if (hp.AtMinimum) continue;
                        // Where this part should be by now, from where it started toward where it's going.
                        float should = Mathf.Lerp(hp.Current, want[part], (now - done) / Mathf.Max(.001f, 1f - done));
                        if (should > hp.Current + .01f) health.ChangeHealth(part, should - hp.Current, default);
                    }
                }
                catch (Exception e) { Plugin.Log.LogWarning("[siege] The Medstation's healing stopped: " + e.Message); yield break; }
                done = now;
                if (fighting) { Plugin.Log.LogInfo("[siege] The Medstation's healing cut short by the wave."); yield break; }
            }
            SiegeState.Notify(Loc.T("notice.patched"));
        }

        private const float MinHeal = 8f, MaxHeal = 60f;

        internal static void Reset() => lastUsed.Clear();
    }

    /// <summary>
    /// The automated sentries: the game's own NSV Utes emplacement from the gun's bundle, as in a normal raid, so Operate, the
    /// belt and the networking are all the game's. You buy one for each you want from Prapor and load it with a 7.62x54R box
    /// (a PK 100-round box or a PKTM 250-round belt), at the gun in the hideout or straight into its case in your stash; each
    /// one you place with Hideout Interiors (and turn to face the way it should cover) is there in the siege, firing that box's
    /// rounds, and what it fires comes out of the box afterwards. Only the host says where they go.
    /// </summary>
    internal static class SiegeGun
    {
        internal const string Bundle = "assets/content/weapons/utes/weapon_ckib_nsv_utes_127x108_container.bundle";
        internal const string BeltTemplate = "5cffa483d7ad1a049e54ef1c", RoundTemplate = "5cde8864d7f00c0010373be1";
        private const string GunTemplate = "5cdeb229d7f00c000e7ce174", Asset = "weapon_ckib_nsv_utes_127x108_world", Id = "hideoutsiege_gun";
        // In the prefab its origin is this far above where the tripod's feet stand.
        private const float OriginAboveFloor = .92f;
        // How far it shoots, and what's left of its arc if the model doesn't say.
        internal const float PlainRange = 24f, OverhauledRange = 32f, PlainYaw = 60f;

        private sealed class Case
        {
            public string Id;
            public List<Rounds> Rounds = new List<Rounds>();
        }

        private sealed class Rounds
        {
            public string Template;
            public int Count;
        }

        private sealed class Stock
        {
            public List<Case> Guns = new List<Case>();
            public bool Overhaul;
            // Whose hideout it is, who put each placed one down where that's not the owner (by decoration id), and those players' cases.
            public string Owner = "";
            public Dictionary<string, string> Placed = new Dictionary<string, string>();
            public Dictionary<string, List<Case>> Cases = new Dictionary<string, List<Case>>();
        }

        // One sentry in this siege: whose it is (its kills and shots), and the case it uses (and whose that is).
        private sealed class Slot
        {
            public string Id, Placer, CaseOf;
            public List<Rounds> Rounds = new List<Rounds>();
        }

        // The numbers this game's sentries have (0 first), where each stands and the way it points, until they're set up.
        private static readonly Dictionary<int, (Vector3 Where, Vector3 AimAt)> waiting = new Dictionary<int, (Vector3, Vector3)>();
        private static readonly Dictionary<int, GameObject> spawned = new Dictionary<int, GameObject>();
        private static readonly Dictionary<int, StationaryWeapon> guns = new Dictionary<int, StationaryWeapon>();
        // The host's: what each one's case held (by number), and which item in the stash that is.
        private static Stock stock;
        private static readonly Dictionary<int, Slot> slots = new Dictionary<int, Slot>();
        private static bool reported;

        /// <summary>How far it shoots, with the Security station's overhaul or without.</summary>
        internal static float Range(bool overhauled) => overhauled ? OverhauledRange : PlainRange;

        /// <summary>One of the siege's own sentries (not some other mod's emplacement).</summary>
        internal static bool IsSentry(StationaryWeapon gun) => gun.Id != null && gun.Id.StartsWith(Id, StringComparison.Ordinal);

        /// <summary>How far each way from the way it faces its tripod turns. The turret and the arc drawn in the hideout both use this.</summary>
        // The NSV's own mount only lets a gunner swing it about 20 degrees; the sentry turns its gun itself, so it covers far
        // more: never less than PlainYaw each way.
        internal static float YawLimit(StationaryWeapon gun) => Mathf.Max(PlainYaw, gun != null && gun.YawTolerance > 1f ? gun.YawTolerance - 2f : 0f);

        /// <summary>
        /// Left alone, the NSV rests with its barrel raised. Turns the gun about its hinge so the barrel lies level along this
        /// facing. The barrel is the longest way across the gun's meshes, at the end towards that facing.
        /// </summary>
        internal static void Level(Transform weapon, Vector3 pivot, Vector3 facing, string what)
        {
            facing.y = 0f;
            if (weapon == null || facing.sqrMagnitude < .001f) return;
            facing.Normalize();
            Vector3 min = Vector3.one * float.MaxValue, max = Vector3.one * float.MinValue;
            bool any = false;
            foreach (var r in weapon.GetComponentsInChildren<Renderer>(true))
            {
                var b = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = weapon.InverseTransformPoint(b.center + Vector3.Scale(b.extents, new Vector3(i % 2 * 2 - 1, i / 2 % 2 * 2 - 1, i / 4 * 2 - 1)));
                    min = Vector3.Min(min, corner);
                    max = Vector3.Max(max, corner);
                    any = true;
                }
            }
            if (!any) return;
            Vector3 size = max - min;
            int axis = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
            Vector3 local = Vector3.zero;
            local[axis] = 1f;
            // Its end is the one the way it faces: resting, it's only tipped up a little.
            Vector3 barrel = weapon.TransformDirection(local).normalized;
            if (Vector3.Dot(barrel, facing) < 0f) barrel = -barrel;
            Vector3 right = Vector3.Cross(Vector3.up, facing).normalized;
            if (Mathf.Abs(Vector3.Dot(barrel, right)) > .95f) return;
            Quaternion turn = Quaternion.LookRotation(facing, Vector3.Cross(facing, right)) * Quaternion.Inverse(Quaternion.LookRotation(barrel, Vector3.Cross(barrel, right)));
            weapon.SetPositionAndRotation(pivot + turn * (weapon.position - pivot), turn * weapon.rotation);
            Plugin.Log.LogInfo($"[siege] {what}: its barrel ({barrel:F2}) brought level, {Vector3.Angle(barrel, facing):F0} degrees.");
        }

        // ---- placed with Hideout Interiors ---------------------------------------------------------------------

        internal const string DecorKey = "hideoutsiege.turret";
        // Which way the gun points, in its model's own space (worked out when the pattern's made).
        private static Vector3 decorFacing = Vector3.forward;
        internal static Vector3 DecorFacing => decorFacing;
        // Its arc, as worked out from the model (the same number the turret uses), and whether the overhaul's been built.
        internal static float ArcHalf = PlainYaw;
        internal static bool OverhaulKnown;
        private static GameObject prefab;
        private static bool loading;
        private static int offeredFor = -1;
        private static float nextAsk;
        private static volatile string answer;
        private static bool asking, askFailed;

        /// <summary>
        /// In the menu, where Hideout Interiors is installed: loads the gun's model once (kept for the session) and puts it in
        /// the decor panel, with room for as many as you own (you can only place that many). Asked again now and then, so
        /// buying one at Prapor lets you place it. Called once a second.
        /// </summary>
        internal static async void OfferAsDecor()
        {
            // Not until the menu's up: asking the server while the game's still starting has shown Fika's error screen.
            if (!SiegeDecor.Installed || !Singleton<IEasyAssets>.Instantiated || Singleton<GameWorld>.Instantiated || !SiegeLauncher.MenuReady) return;
            if (prefab == null)
            {
                if (loading) return;
                loading = true;
                try
                {
                    var token = Singleton<IEasyAssets>.Instance.Retain(new[] { Bundle }.ToIl2CppList());
                    await EFT.EasyAssetsExtensions.LoadBundles(token);
                    prefab = Singleton<IEasyAssets>.Instance.GetAsset<GameObject>(Bundle, Asset);
                    if (prefab == null) Plugin.Log.LogWarning("[siege] The sentry's model didn't load, so it's not in the decor panel.");
                }
                catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't load the sentry's model for Hideout Interiors: " + e.Message); }
                return;
            }
            // What the server says is in the stash, read off the main thread and used on it.
            if (answer != null)
            {
                string said = answer;
                answer = null;
                try
                {
                    var reply = Json.Read<Stock>(said);
                    OverhaulKnown = reply.Overhaul;
                    int owned = reply.Guns.Count;
                    if (owned != offeredFor)
                    {
                        offeredFor = owned;
                        // At least one, so there's something to read why not: the name says you've none.
                        SiegeDecor.Offer(DecorKey, owned > 0 ? Loc.T("decor.sentry") : Loc.T("decor.sentryNone"), Math.Max(1, owned), () => DecorPattern(prefab), "Tools");
                        Plugin.Log.LogInfo($"[siege] You own {owned} automated sentries: that's how many you can place.");
                    }
                }
                catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't read what sentries you have: " + e.Message); }
            }
            if (asking || Time.unscaledTime < nextAsk) return;
            nextAsk = Time.unscaledTime + 60f;
            asking = true;
            _ = Task.Run(() =>
            {
                try { answer = RequestHandler.PostJson(SiegeIds.RouteSentry, "{}"); askFailed = false; }
                catch (Exception e)
                {
                    if (!askFailed) Plugin.Log.LogWarning("[siege] Couldn't ask the server what sentries you have: " + e.Message);
                    askFailed = true;
                }
                asking = false;
            });
        }

        // The gun as a thing to look at: its scripts and colliders off before it ever wakes up. It carries the arc's floor fan.
        private static GameObject DecorPattern(GameObject model)
        {
            var holder = new GameObject("Hideout Siege gun pattern holder");
            holder.SetActive(false);
            var copy = Object.Instantiate(model, holder.transform);
            copy.name = "Hideout Siege sentry (decor)";
            var gun = copy.GetComponentInChildren<StationaryWeapon>(true);
            ArcHalf = YawLimit(gun);
            if (gun != null && gun.TripodView != null)
            {
                Vector3 facing = copy.transform.InverseTransformDirection(gun.TripodView.position - gun.OperatorPosition);
                facing.y = 0f;
                if (facing.sqrMagnitude > .001f) decorFacing = facing.normalized;
            }
            if (gun != null && gun.WeaponTransform != null)
                Level(gun.WeaponTransform, gun.Hinge != null ? gun.Hinge.position : gun.WeaponTransform.position, copy.transform.TransformDirection(decorFacing), "The sentry in decor mode");
            for (int pass = 0; pass < 3; pass++)
                foreach (var c in copy.GetComponentsInChildren<Component>(true))
                {
                    if (c == null || c is Transform || c is MeshFilter || c is Renderer || c is LODGroup) continue;
                    if (pass == 0 && !(c is MonoBehaviour)) continue;
                    try { Object.DestroyImmediate(c); } catch (Exception) { }
                }
            copy.AddComponent<SiegeSentryArc>().Facing = decorFacing;
            copy.transform.SetParent(null, false);
            Object.Destroy(holder);
            return copy;
        }

        // Every sentry put in with Hideout Interiors, in this raid's copy of the hideout, in the order they were placed.
        private static List<Transform> Placed() => SiegeDecor.Raw(DecorKey);

        // The ones that are only for show: the real guns take their places.
        private static void HidePlaced()
        {
            foreach (var t in Placed()) t.gameObject.SetActive(false);
        }

        // What the server says is in each sentry in the stash (a Fika headless gets its player's), and who placed the ones placed.
        private static Stock Ask(List<string> decor)
        {
            try { return Json.Read<Stock>(RequestHandler.PostJson(SiegeIds.RouteSentry, Json.Write(new { Decor = decor }))) ?? new Stock(); }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[siege] Couldn't ask the server what's in your sentries, so there are none this siege: " + e.Message);
                return new Stock();
            }
        }

        // Host only: where you put each one with Hideout Interiors, as many as you own. A hideout without one placed has none.
        internal static void Place()
        {
            var raw = Placed();
            if (raw.Count == 0)
            {
                Plugin.Log.LogInfo("[siege] No sentries: you haven't put one in your hideout (Hideout Interiors' Defences tab).");
                return;
            }
            stock = Ask(raw.Select(SiegeDecor.IdOf).Where(id => id != null).ToList());
            var plan = Plan(stock, raw);
            int notOwned = raw.Count - plan.Count;
            if (notOwned > 0) SiegeDecor.NotOwned(Loc.T("decor.sentry"), notOwned);
            // What's over what you own, or your defence points, sits out.
            var mine = SiegeDecor.Placed(DecorKey, plan.Count, plan.ContainsKey);
            Plugin.Log.LogInfo($"[siege] {raw.Count} sentries placed, {plan.Count} with a case to use, {mine.Count} in this siege.");
            int floorMask = EFTHardSettings.Instance.MOVEMENT_MASK;
            for (int i = 0; i < mine.Count; i++)
            {
                var decor = mine[i];
                var slot = plan[decor];
                slots[i] = slot;
                Vector3 feet = Physics.Raycast(decor.position + Vector3.up * .5f, Vector3.down, out var ground, 3f, floorMask, QueryTriggerInteraction.Ignore) ? ground.point : decor.position - Vector3.up * OriginAboveFloor;
                // The way the model faces as it stands there: Hideout Interiors' rings turn it.
                Vector3 facing = decor.rotation * decorFacing;
                facing.y = 0f;
                if (facing.sqrMagnitude < .001f) facing = decor.forward;
                Vector3 aim = feet + facing.normalized * 10f + Vector3.up;
                int rounds = slot.Rounds.Sum(r => r.Count);
                Plugin.Log.LogInfo($"[siege] Sentry {i + 1} (item {slot.Id}, placed by {slot.Placer ?? "?"}, {(slot.CaseOf == slot.Placer ? "its own" : "the owner's")} case) goes where you put it: {feet:F2}, facing {facing.normalized:F2}, {rounds} rounds.");
                Set(i, feet, aim);
                Net.SendGun(i, feet, aim);
            }
            HidePlaced();
        }

        // Each one's placer (the owner if the server doesn't know), and the case it uses: the placer's, else the owner's. The
        // siege and the hideout's Load prompt both pick this way, so the box you load is the one that gun fires.
        private static Dictionary<Transform, Slot> Plan(Stock stock, List<Transform> raw)
        {
            string owner = string.IsNullOrEmpty(stock.Owner) ? null : stock.Owner;
            var used = new Dictionary<string, int>();
            var plan = new Dictionary<Transform, Slot>();
            // Loaded cases first, in stash order (an empty one first in the stash had the sentry stand there with nothing to
            // fire while a loaded one sat unused); empty ones after, so one placed past what's loaded still has its box to load.
            var ordered = new Dictionary<string, List<Case>>();
            List<Case> CasesOf(string who)
            {
                if (ordered.TryGetValue(who ?? "", out var known)) return known;
                var list = who == owner || who == null ? stock.Guns : stock.Cases.TryGetValue(who, out var theirs) ? theirs : null;
                return ordered[who ?? ""] = list?.OrderBy(c => (c.Rounds?.Sum(r => r.Count) ?? 0) > 0 ? 0 : 1).ToList();
            }
            Case Take(string who, out string from)
            {
                from = who;
                var list = CasesOf(who);
                used.TryGetValue(who ?? "", out int n);
                if (list == null || n >= list.Count) return null;
                used[who ?? ""] = n + 1;
                return list[n];
            }
            foreach (var decor in raw)
            {
                string id = SiegeDecor.IdOf(decor), placer = id != null && stock.Placed.TryGetValue(id, out var who) ? who : owner;
                var gun = Take(placer, out string caseOf) ?? (placer != owner ? Take(owner, out caseOf) : null);
                if (gun == null) continue;
                plan[decor] = new Slot { Id = gun.Id, Placer = placer, CaseOf = caseOf, Rounds = gun.Rounds };
            }
            return plan;
        }

        /// <summary>
        /// In the hideout: the id of the case this placed sentry fires from (as the siege picks it), if that case is in your own
        /// stash, and how many rounds it has. Otherwise null, and why not, for the screen.
        /// </summary>
        internal static string CaseFor(Transform decor, string me, out int rounds, out string why)
        {
            rounds = 0;
            why = null;
            var raw = Placed().Where(t => t.position.y > -500f).ToList();
            var asked = Ask(raw.Select(SiegeDecor.IdOf).Where(id => id != null).ToList());
            var plan = Plan(asked, raw);
            if (!plan.TryGetValue(decor, out var slot)) { why = Loc.T("sentry.noCase"); return null; }
            string whose = slot.CaseOf ?? (string.IsNullOrEmpty(asked.Owner) ? me : asked.Owner);
            if (whose != me) { why = Loc.T("sentry.theirCase"); return null; }
            rounds = slot.Rounds.Sum(r => r.Count);
            return slot.Id;
        }

        /// <summary>The line for the screen as the siege starts: each sentry and what it's got. Null if there are none.</summary>
        internal static string StartLine()
        {
            if (stock == null || spawned.Count == 0) return null;
            return string.Join("  ·  ", spawned.Keys.OrderBy(i => i).Select(i => Loc.T("sentry.rounds", i + 1, SiegeTurret.LeftIn(i))));
        }

        internal static void Set(int number, Vector3 where, Vector3 aimAt)
        {
            waiting[number] = (where, aimAt);
            SpawnIfWaiting();
        }

        internal static void SpawnIfWaiting()
        {
            if (waiting.Count == 0 || !SiegeDefences.Loaded) return;
            foreach (int number in waiting.Keys.OrderBy(i => i).ToList())
            {
                var (where, aimAt) = waiting[number];
                waiting.Remove(number);
                if (spawned.ContainsKey(number)) continue;
                try { Spawn(number, where, aimAt); }
                catch (Exception e) { Plugin.Log.LogWarning($"[siege] Couldn't set up sentry {number + 1}: " + e); }
            }
        }

        // Ids everyone makes the same, so each game calls the same thing the same: sentry, kind (gun, belt, round), number, stack.
        private static string ItemId(int kind, int number, int stack) => "6a5e6e1e00000000" + kind.ToString("x2") + number.ToString("x2") + stack.ToString("x2") + "00";

        private static void Spawn(int number, Vector3 where, Vector3 aimAt)
        {
            var world = Singleton<GameWorld>.Instance;
            var model = Singleton<IEasyAssets>.Instance.GetAsset<GameObject>(Bundle, Asset);
            if (model == null) throw new Exception("the gun's bundle has no " + Asset);
            HidePlaced();
            var root = Object.Instantiate(model);
            root.name = "Hideout Siege sentry " + (number + 1);
            root.SetActive(true);
            spawned[number] = root;
            var gun = root.GetComponentInChildren<StationaryWeapon>(true);
            if (gun == null) throw new Exception("the gun has no emplacement");
            string id = Id + number;
            gun.IdEditable = id;

            // The tripod's in front and whoever's firing it is behind: turn it so that line points where it's to face.
            Vector3 facing = gun.TripodView.position - gun.OperatorPosition;
            facing.y = 0f;
            Vector3 wanted = aimAt - where;
            wanted.y = 0f;
            if (facing.sqrMagnitude > .001f && wanted.sqrMagnitude > .001f)
                root.transform.rotation = Quaternion.FromToRotation(facing.normalized, wanted.normalized) * root.transform.rotation;
            root.transform.position = where + Vector3.up * OriginAboveFloor;
            Ground(root, gun, where.y, $"Sentry {number + 1}");

            slots.TryGetValue(number, out var slot);
            var rounds = slot != null ? slot.Rounds : new List<Rounds>();
            var item = MakeItem(number, rounds.Sum(r => r.Count), rounds.FirstOrDefault(r => r.Count > 0)?.Template);
            LootItem.CreateStationaryWeapon(gun, item, item.ShortName, world, id);
            guns[number] = gun;
            var scene = LocationScene.LoadedScenes.FirstOrDefault();
            // The hideout's scene has an empty list of these already, so it's replaced rather than added to: with every sentry.
            if (scene != null)
            {
                Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<StationaryWeapon> all = guns.OrderBy(p => p.Key).Select(p => p.Value).ToArray();
                scene._typeToContainer[Il2CppInterop.Runtime.Il2CppType.Of<StationaryWeapon>()] = new Il2CppSystem.Array(all.Pointer);
            }
            Plugin.Log.LogInfo($"[siege] Sentry {number + 1} at {where:F2}, facing {wanted.normalized:F2}, operator at {gun.OperatorPosition:F2}, {item.GetCurrentMagazine()?.Count} rounds on its belt.");
            try { SiegeTurret.Attach(number, root, gun, aimAt, rounds.Where(r => r.Count > 0).GroupBy(r => r.Template).ToDictionary(g => g.Key, g => g.Sum(r => r.Count)), slot?.Placer); }
            catch (Exception e) { Plugin.Log.LogWarning($"[siege] Sentry {number + 1} can't mind its corner by itself: " + e); }
        }

        // Its feet on the floor: the lowest of its tripod's meshes (everything but the gun itself, which rests tipped up) is
        // brought down or up to the floor. A set height for the model's middle had it standing in the air (2026-12-13).
        private static void Ground(GameObject root, StationaryWeapon gun, float floor, string what)
        {
            try
            {
                float lowest = float.MaxValue;
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null || !r.enabled || r is ParticleSystemRenderer || r is LineRenderer) continue;
                    if (gun.WeaponTransform != null && r.transform.IsChildOf(gun.WeaponTransform)) continue;
                    lowest = Mathf.Min(lowest, r.bounds.min.y);
                }
                if (lowest == float.MaxValue) return;
                float shift = floor - lowest;
                if (Mathf.Abs(shift) < .01f) return;
                if (Mathf.Abs(shift) > .8f) { Plugin.Log.LogWarning($"[siege] {what}: its feet {-shift:F2} m off the floor, too far to trust: left as it is."); return; }
                root.transform.position += Vector3.up * shift;
                Plugin.Log.LogInfo($"[siege] {what}: its feet were {-shift:F2} m off the floor: put down on it.");
            }
            catch (Exception e) { Plugin.Log.LogWarning($"[siege] {what}: couldn't find its feet: " + e.Message); }
        }

        // The gun with a belt for whoever takes it over by hand: full if it has anything in its case, empty if it hasn't.
        private static Weapon MakeItem(int number, int loaded, string template)
        {
            var factory = Singleton<ItemFactory>.Instance;
            var gun = (Weapon)factory.CreateItem(ItemId(0, number, 0), GunTemplate, null);
            var belt = (Magazine)factory.CreateItem(ItemId(1, number, 0), BeltTemplate, null);
            int left = loaded > 0 ? belt.MaxCount : 0, stack = 0;
            while (left > 0)
            {
                var rounds = factory.CreateItem(ItemId(2, number, stack), RoundTemplate, null);
                rounds.StackObjectsCount = Mathf.Min(left, rounds.StackMaxSize);
                left -= rounds.StackObjectsCount;
                stack++;
                var added = belt.Cartridges.Add(rounds, false);
                if (added.Failed) throw new Exception("couldn't load the belt: " + added.Error);
            }
            var fitted = gun.GetMagazineSlot().AddWithoutRestrictions(belt);
            if (fitted.Failed) throw new Exception("couldn't load the gun: " + fitted.Error);
            return gun;
        }

        /// <summary>
        /// As the siege ends: tells the server what each sentry fired, so it comes out of the case. Said once, by the host (a
        /// headless says it for the player it's hosting for).
        /// </summary>
        internal static void ReportUsed()
        {
            if (reported || stock == null) return;
            reported = true;
            var fired = SiegeTurret.Fired();
            if (fired.Count == 0) return;
            try
            {
                var body = new
                {
                    Guns = fired.Where(p => slots.ContainsKey(p.Key)).Select(p => new
                    {
                        Id = slots[p.Key].Id,
                        Placer = slots[p.Key].CaseOf,
                        Used = p.Value.Select(r => new { Template = r.Key, Count = r.Value }).ToList(),
                    }).ToList(),
                };
                RequestHandler.PostJson(SiegeIds.RouteSentryUsed, Json.Write(body));
                Plugin.Log.LogInfo($"[siege] Told the server what the sentries fired: {fired.Sum(p => p.Value.Values.Sum())} rounds from {fired.Count} guns.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't tell the server what the sentries fired: " + e.Message); }
        }

        internal static void Reset()
        {
            waiting.Clear();
            spawned.Clear();
            guns.Clear();
            slots.Clear();
            stock = null;
            reported = false;
        }
    }

    /// <summary>
    /// On a sentry placed in the hideout (not in the siege): draws the arc it can turn and shoot through, a flat translucent
    /// fan on the floor under it, centred on the way it faces. It follows the decor as it's moved or turned.
    /// </summary>
    internal sealed class SiegeSentryArc : MonoBehaviour
    {
        public SiegeSentryArc(System.IntPtr pointer) : base(pointer) { }

        // The way the model faces, in its own space.
        internal Vector3 Facing = Vector3.forward;
        private GameObject fan;
        private Mesh mesh;
        private float builtHalf, builtRange;
        private Vector3 lastPosition, lastFacing;
        private bool placed;
        private float floor;
        private static Material look;
        private static float nextLook;

        /// <summary>
        /// Hideout Interiors strips every script off the copies it puts in, so the pattern's own arc never reaches them: once a
        /// second in the hideout, each placed sentry without one is given its fan.
        /// </summary>
        internal static void HideoutTick()
        {
            if (Time.unscaledTime < nextLook) return;
            nextLook = Time.unscaledTime + 1f;
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (!Interop.IsHideout(world)) return;
            foreach (var t in SiegeDecor.Raw(SiegeGun.DecorKey))
                if (t != null && t.GetComponent<SiegeSentryArc>() == null)
                {
                    // Hideout Interiors only turns plain mesh renderers back on; the gun has skinned ones too.
                    foreach (var r in t.GetComponentsInChildren<Renderer>(true)) r.enabled = true;
                    t.gameObject.AddComponent<SiegeSentryArc>().Facing = SiegeGun.DecorFacing;
                    Plugin.Log.LogInfo($"[siege] A sentry's arc is drawn at {t.position}.");
                }
        }

        private void Update()
        {
            // The pattern Hideout Interiors keeps out of sight is far below the world; and a siege has no fan.
            if (transform.position.y < -500f || SiegeLauncher.InSiege) { Clear(); return; }
            float half = SiegeGun.ArcHalf, range = SiegeGun.Range(SiegeGun.OverhaulKnown);
            if (fan == null || !Mathf.Approximately(half, builtHalf) || !Mathf.Approximately(range, builtRange)) Build(half, range);
            Vector3 flat = transform.rotation * Facing;
            flat.y = 0f;
            if (flat.sqrMagnitude < .001f) flat = transform.forward;
            flat.Normalize();
            if (placed && (transform.position - lastPosition).sqrMagnitude < 1e-6f && (flat - lastFacing).sqrMagnitude < 1e-6f) return;
            if (!placed || (transform.position - lastPosition).sqrMagnitude >= 1e-6f)
            {
                // On the floor under it, where it stands.
                floor = Physics.Raycast(transform.position + Vector3.up * .5f, Vector3.down, out var ground, 3f, EFTHardSettings.Instance.MOVEMENT_MASK, QueryTriggerInteraction.Ignore) ? ground.point.y : transform.position.y - .92f;
            }
            lastPosition = transform.position;
            lastFacing = flat;
            placed = true;
            fan.transform.SetPositionAndRotation(new Vector3(transform.position.x, floor + .03f, transform.position.z), Quaternion.LookRotation(flat, Vector3.up));
        }

        // A triangle fan from the gun out to its range: +z is the way it faces, and it spreads half either side.
        private void Build(float half, float range)
        {
            builtHalf = half;
            builtRange = range;
            placed = false;
            if (fan == null)
            {
                fan = new GameObject("Hideout Siege sentry arc");
                fan.AddComponent<MeshFilter>();
                var render = fan.AddComponent<MeshRenderer>();
                if (look == null)
                {
                    // The particle shaders blend over the floor in the hideout's camera; Sprites/Default drew solid there.
                    var shader = Shader.Find("Legacy Shaders/Particles/Alpha Blended") ?? Shader.Find("Legacy Shaders/Particles/Additive") ?? Shader.Find("Sprites/Default");
                    look = new Material(shader) { name = "Hideout Siege sentry arc" };
                    if (look.HasProperty("_TintColor")) look.SetColor("_TintColor", new Color(.5f, .5f, .5f, .5f));
                    if (look.HasProperty("_Color")) look.SetColor("_Color", Color.white);
                    Plugin.Log.LogInfo($"[siege] The sentry's arc is drawn with {shader?.name ?? "no shader"}.");
                }
                render.sharedMaterial = look;
                render.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                render.receiveShadows = false;
            }
            if (mesh == null) mesh = new Mesh { name = "Hideout Siege sentry arc" };
            int steps = Mathf.Max(2, Mathf.CeilToInt(half * 2f / 5f));
            var points = new List<Vector3> { Vector3.zero };
            var colours = new List<Color> { new Color(1f, .45f, .2f, .6f) };
            for (int i = 0; i <= steps; i++)
            {
                float angle = Mathf.Lerp(-half, half, i / (float)steps) * Mathf.Deg2Rad;
                points.Add(new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * range);
                colours.Add(new Color(1f, .45f, .2f, .3f));
            }
            var triangles = new List<int>();
            // Both ways round, so it shows whichever side the shader the game has culls.
            for (int i = 1; i <= steps; i++) { triangles.Add(0); triangles.Add(i + 1); triangles.Add(i); triangles.Add(0); triangles.Add(i); triangles.Add(i + 1); }
            mesh.Clear();
            mesh.SetVertices(points.ToIl2CppList());
            mesh.SetColors(colours.ToIl2CppList());
            mesh.SetTriangles(triangles.ToArray(), 0);
            mesh.RecalculateBounds();
            fan.GetComponent<MeshFilter>().sharedMesh = mesh;
        }

        private void Clear()
        {
            if (fan != null) Destroy(fan);
            fan = null;
            placed = false;
        }

        private void OnDisable() => Clear();

        private void OnDestroy() => Clear();
    }
}

namespace HideoutSiege
{
    // The game ends a pickup when the item's move reports back. Fika forgets who to report to if the move doesn't finish instantly, as the
    // first gun's doesn't, so you'd stay in the pickup with no mouse look until its 5 second limit. A pickup's over soon after the item's moved.
    internal sealed class PickupEndsPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(EFT.PickUpState), nameof(EFT.PickUpState.ManualAnimatorMoveUpdate));

        private const float Overrun = .3f;

        [PatchPostfix]
        private static void Postfix(EFT.PickUpState __instance)
        {
            if (!SiegeLauncher.InSiege || __instance.MovementContext.PickupAction != null) return;
            if (Time.realtimeSinceStartup - __instance._enterTime < __instance._timeForPikupAnimation + Overrun) return;
            if (__instance.MovementContext.CurrentState == __instance) __instance.MovementContext.ExitOverridenState();
        }
    }

    // The sentries mind themselves: nobody takes one over by hand (the user, 2026-12-13). The game hides the emplacement while
    // someone's on it and shows it again as they leave, which is how one was seen to vanish.
    internal sealed class SentryNoOperatePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(InteractionContextHelper), nameof(InteractionContextHelper.GetAvailableActions), new[] { typeof(GamePlayerOwner), typeof(StationaryWeapon) });

        [PatchPrefix]
        private static bool Prefix(StationaryWeapon stationaryWeapon, ref AvailableInteractionState __result)
        {
            if (!SiegeLauncher.InSiege || stationaryWeapon == null || !SiegeGun.IsSentry(stationaryWeapon)) return true;
            __result = null;
            return false;
        }
    }

    // One press takes everything a mannequin has, instead of one thing at a time.
    internal sealed class TakeLoadoutPatch : ModulePatch
    {
        // The LootItem one is a copy inside this.
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(InteractionContextHelper), nameof(InteractionContextHelper.GetAvailableActions), new[] { typeof(GamePlayerOwner), typeof(IInteractive) });

        [PatchPostfix]
        private static void Postfix(GamePlayerOwner owner, IInteractive interactive, ref AvailableInteractionState __result)
        {
            var lootItem = (interactive as Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase)?.TryCast<LootItem>();
            if (lootItem == null) return;
            if (!SiegeLauncher.InSiege || __result?.Actions == null) return;
            int mannequin = SiegeGear.MannequinOf(lootItem);
            if (mannequin == 0) return;
            __result.Actions.Add(new InteractionAction
            {
                Name = Loc.T("gear.takeMannequin", mannequin),
                Action = new System.Action(() => Plugin.Instance.StartCoroutine(SiegeGear.TakeLoadout(owner.Player, mannequin))),
            });
        }
    }
}
