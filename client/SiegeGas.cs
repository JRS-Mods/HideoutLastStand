using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Unity.IL2CPP;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace HideoutSiege
{
    /// <summary>
    /// Manimal's CS Gas, where it's installed. The gas itself is that mod's: its cloud, and what it does to you (coughing,
    /// streaming eyes, your chest hurting) unless you've a gas mask on. It only ever touches the player whose game it is,
    /// so the rest is here: what it does to bots (sight and aim gone, coughing, the chest), the attackers throwing it
    /// (into a room as they breach it, at whoever's holed up where they can't see), the ones without masks keeping out of
    /// it and the ones with masks coming on through it. The attackers' gas and masks come from the server.
    /// </summary>
    internal static class SiegeGas
    {
        internal const string Grenade = "6a5d6a5f4ed8c025a0a2cff0";
        private const string Guid = "com.manimal.csgas";
        // About as far as a cloud spreads from where it went off (the mod's own is 8 m at most, along open floor).
        internal const float Reach = 7f;

        private static bool looked, installed;
        private static Type cloudType;
        private static MethodInfo insideCloud;
        private static FieldInfo explodedField;
        // CS Gas swaps these for the server's lists once it has them: read each time, not kept.
        private static FieldInfo masksField, respiratorsField;
        private static HashSet<string> masks => masksField?.GetValue(null) as HashSet<string>;
        private static HashSet<string> respirators => respiratorsField?.GetValue(null) as HashSet<string>;

        internal static bool Installed
        {
            get
            {
                if (looked) return installed;
                looked = true;
                installed = IL2CPPChainloader.Instance.Plugins.ContainsKey(Guid);
                if (!installed) return false;
                try
                {
                    cloudType = AccessTools.TypeByName("Manimal.CSGas.Gas.CsGasCloud");
                    insideCloud = AccessTools.Method(cloudType, "IsInsideCloud", new[] { typeof(Vector3) });
                    explodedField = AccessTools.Field(cloudType, "_exploded");
                    var constants = AccessTools.TypeByName("Manimal.CSGas.CSGasConstants");
                    masksField = AccessTools.Field(constants, "FullBlockTpls");
                    respiratorsField = AccessTools.Field(constants, "RespiratorTpls");
                    Plugin.Log.LogInfo($"Manimal's CS Gas found: attackers bring gas and masks ({(insideCloud != null ? "the cloud's own shape" : "round clouds")}).");
                }
                catch (Exception e) { Plugin.Log.LogWarning("Manimal's CS Gas is installed but couldn't be read: " + e.Message); }
                installed = cloudType != null;
                return installed;
            }
        }

        // ---- whether this siege brings it -------------------------------------------------------------------------------

        /// <summary>
        /// Whether a siege on this roll brings gas: not most of them, more often the harder they come (15% at the first tier,
        /// 45% at the fourth). Its attackers bring masks only then. SIEGE_GAS=1 or 0 forces it, for a test.
        /// </summary>
        internal static bool Planned(int? seed, int tier)
        {
            if (!Installed) return false;
            string force = Environment.GetEnvironmentVariable("SIEGE_GAS");
            if (force == "1") return true;
            if (force == "0" || seed == null) return false;
            return new System.Random(seed.Value ^ 0x6A5CA5).NextDouble() < .05 + .1 * Mathf.Clamp(tier, 1, 4);
        }

        /// <summary>Whether the siege starting now brings gas.</summary>
        // Only a siege that cuts the ventilation brings gas (the user, 2026-12-13): it's thrown while the air's bad.
        internal static bool ThisSiege => SiegeEvents.SmokeThisSiege && Planned(HideoutCopy.Seed, DefenceRating.Tier(DefenceRating.Percent(HideoutCopy.Levels())));

        // ---- the clouds ----------------------------------------------------------------------------------------------------

        private static readonly List<Component> clouds = new List<Component>();
        // Every gas grenade that's gone off this siege (each is a smoke grenade with the gas mod's cloud on it), noted as it
        // goes (SmokeExplodedPatch): kept to until it's gone, instead of the whole scene searched twice a second for them.
        private static readonly List<Component> goneOff = new List<Component>();
        private static float nextLook;

        /// <summary>A smoke grenade's gone off: noted if it's the gas mod's.</summary>
        internal static void Exploded(SmokeGrenade grenade)
        {
            if (!Installed || cloudType == null || grenade == null || !SiegeLauncher.InSiege) return;
            var cloud = grenade.GetComponent(cloudType);
            if (cloud != null && !goneOff.Contains(cloud)) goneOff.Add(cloud);
        }

        /// <summary>Gas hangs somewhere in the hideout now.</summary>
        internal static bool Any => clouds.Count > 0;

        /// <summary>Whether there's gas at this spot (a head, say).</summary>
        internal static bool In(Vector3 at)
        {
            for (int i = 0; i < clouds.Count; i++)
            {
                var cloud = clouds[i];
                if (cloud == null) continue;
                if (insideCloud != null)
                {
                    try { if ((bool)insideCloud.Invoke(cloud, new object[] { at })) return true; continue; }
                    catch (Exception) { insideCloud = null; }
                }
                if ((cloud.transform.position - at).sqrMagnitude < Reach * Reach * .5f) return true;
            }
            return false;
        }

        // Asked for each attacker every frame by the layer: worked out a few times a second.
        private static readonly Dictionary<BotOwner, (float Until, bool In)> botIn = new Dictionary<BotOwner, (float, bool)>();

        /// <summary>Whether this bot's head is in gas now.</summary>
        internal static bool In(BotOwner bot)
        {
            if (clouds.Count == 0 || bot == null) return false;
            if (botIn.TryGetValue(bot, out var known) && Time.time < known.Until) return known.In;
            var head = bot.GetPlayer?.PlayerBones?.Head;
            bool inIt = In(head != null ? head.position : bot.Position + Vector3.up * 1.6f);
            botIn[bot] = (Time.time + .3f, inIt);
            return inIt;
        }

        /// <summary>Whether gas is in this spot or will be any moment (it's spreading from a grenade close by).</summary>
        internal static bool Near(Vector3 at, float margin = 1.5f)
        {
            if (In(at)) return true;
            for (int i = 0; i < clouds.Count; i++)
                if (clouds[i] != null && (clouds[i].transform.position - at).sqrMagnitude < (Reach + margin) * (Reach + margin)
                    && !Physics.Linecast(clouds[i].transform.position + Vector3.up * .3f, at + Vector3.up * .3f, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore))
                    return true;
            return false;
        }

        // Somewhere clear of it, away from the nearest cloud: for a bot without a mask caught in it.
        internal static Vector3 Away(Vector3 from)
        {
            var nearest = clouds.Where(c => c != null).OrderBy(c => (c.transform.position - from).sqrMagnitude).FirstOrDefault();
            if (nearest == null) return from;
            Vector3 way = from - nearest.transform.position;
            way.y = 0f;
            if (way.sqrMagnitude < .01f) way = UnityEngine.Random.insideUnitSphere;
            way.y = 0f;
            for (float d = Reach + 2f; d >= 3f; d -= 2f)
            {
                Vector3 spot = nearest.transform.position + way.normalized * d;
                if (NavMesh.SamplePosition(spot, out var hit, 2f, NavMesh.AllAreas) && !Near(hit.position, 0f)) return hit.position;
            }
            return from + way.normalized * 4f;
        }

        // ---- masks ---------------------------------------------------------------------------------------------------------

        private enum Protection { None, Respirator, Full }

        private static Protection Worn(Player player)
        {
            try
            {
                var face = player?.Equipment?.GetSlot(EquipmentSlot.FaceCover)?.ContainedItem;
                if (face == null) return Protection.None;
                string tpl = face.TemplateId.ToString();
                if (masks != null && masks.Contains(tpl)) return Protection.Full;
                if (respirators != null && respirators.Contains(tpl)) return Protection.Respirator;
            }
            catch (Exception) { }
            return Protection.None;
        }

        /// <summary>Wearing a mask the gas doesn't get through.</summary>
        internal static bool Masked(Player player) => Worn(player) == Protection.Full;

        private static bool Carries(Player player, Func<Item, bool> what)
        {
            try { return player.Inventory.Equipment.GetAllItems().Any(what); }
            catch (Exception) { return false; }
        }

        // ---- every frame -----------------------------------------------------------------------------------------------------

        private static string shown = "";
        private static readonly Dictionary<BotOwner, BotSettingsInGameModif> blinded = new Dictionary<BotOwner, BotSettingsInGameModif>();
        private static readonly Dictionary<BotOwner, float> nextCough = new Dictionary<BotOwner, float>();

        internal static void Update()
        {
            if (!Installed) return;
            if (!SiegeLauncher.InSiege)
            {
                // Everything of the siege's let go of (a smoke or a flashbang thrown made no cloud, but its thrower was still held).
                if (clouds.Count > 0 || blinded.Count > 0 || shown != "" || throwing.Count > 0 || holding.Count > 0 || ticked.Count > 0 || noted.Count > 0 || fled.Count > 0 || botIn.Count > 0) Reset();
                return;
            }
            // The attackers' gas, as the host says: everyone hears it, and those without a mask are told to get one on.
            string now = SiegeState.Get("gas");
            if (now != shown)
            {
                bool first = shown == "";
                shown = now;
                if (!first || now != "") Thrown(now);
            }
            if (Time.time < nextLook) return;
            nextLook = Time.time + .5f;
            clouds.Clear();
            botIn.Clear();
            goneOff.RemoveAll(c => c == null);
            foreach (var cloud in goneOff)
                if (cloud.gameObject.activeInHierarchy && Exploded(cloud)) clouds.Add(cloud);
            // Bots are the host's: what the gas does to them is worked out there.
            if (!Net.IsClient) Bots();
        }

        private static bool Exploded(Component cloud)
        {
            try { return explodedField == null || (bool)explodedField.GetValue(cloud); }
            catch (Exception) { return true; }
        }

        /// <summary>Whether he has a gas mask on him somewhere, not on.</summary>
        internal static bool CarriesMask(Player player) => masks != null && Carries(player, i => masks.Contains(i.TemplateId.ToString()));

        private static void Thrown(string now)
        {
            var me = Singleton<GameWorld>.Instance?.MainPlayer;
            if (me == null || me.HealthController == null || !me.HealthController.IsAlive) return;
            if (!SiegeState.TryPoint(now.Split('|'), 1, out var at)) return;
            if (Masked(me)) { SiegeState.Notify(Loc.K("notice.gasThrown"), 3f); return; }
            SiegeState.Notify(Loc.K(CarriesMask(me) ? "notice.gasMaskOn" : "notice.gasGetOut"), 4f);
        }

        // Bots in the gas without a mask: next to blind, their aim all over the place, coughing, and their chest hurting.
        private static void Bots()
        {
            var world = Singleton<GameWorld>.Instance;
            if (world?.AllAlivePlayersList == null) return;
            foreach (var player in world.AllAlivePlayersList)
            {
                if (player == null || !player.IsAI) continue;
                var bot = player.AIData?.BotOwner;
                if (bot == null || bot.IsDead || bot.Settings?.Current == null) continue;
                var protection = Worn(player);
                Vector3 head = player.PlayerBones != null ? player.PlayerBones.Head.position : player.Position + Vector3.up * 1.6f;
                bool gassed = clouds.Count > 0 && protection != Protection.Full && In(head);
                if (!gassed) { Clear(bot); continue; }
                if (!blinded.ContainsKey(bot))
                {
                    try
                    {
                        var change = bot.Settings.FileSettings.Change;
                        // As in smoke, only worse: the gas is in their eyes.
                        var modif = new BotSettingsInGameModif(change.SMOKE_PRECICING * 1.5f, change.SMOKE_ACCURATY * 1.5f, change.SMOKE_LAY_CHANCE, change.SMOKE_VISION_DIST * .5f,
                            change.SMOKE_GAIN_SIGHT * 1.5f, change.SMOKE_SCATTERING * 1.5f, change.SMOKE_HEARING, change.SMOKE_SCATTERING * 1.5f, 1f);
                        bot.Settings.Current.Apply(modif);
                        blinded[bot] = modif;
                        Note(bot, $"is in the gas ({(protection == Protection.Respirator ? "respirator: eyes only" : "no mask")})");
                    }
                    catch (Exception e) { Plugin.Log.LogWarning("[siege] Gas on a bot: " + e.Message); blinded[bot] = null; }
                }
                // A respirator keeps it out of the lungs, not out of the eyes.
                if (protection == Protection.Respirator) continue;
                try
                {
                    player.ActiveHealthController?.ApplyDamage(EBodyPart.Chest, ChestPerTick, new EFT.Ballistics.DamageInfo { DamageType = EDamageType.Undefined, Damage = ChestPerTick });
                    if (!nextCough.TryGetValue(bot, out float at) || Time.time >= at)
                    {
                        nextCough[bot] = Time.time + UnityEngine.Random.Range(3f, 5f);
                        bot.BotTalk?.TrySay(EPhraseTrigger.OnBeingHurt);
                    }
                }
                catch (Exception) { }
            }
            // Those gone (dead, or left) let go.
            foreach (var gone in blinded.Keys.Where(b => b == null || b.IsDead).ToList()) Clear(gone);
        }

        // What the gas does to a bot's chest each half second: about the 2 HP a second it does to you.
        private const float ChestPerTick = 1f;

        private static void Clear(BotOwner bot)
        {
            if (bot == null || !blinded.TryGetValue(bot, out var modif)) { if (bot != null) nextCough.Remove(bot); return; }
            blinded.Remove(bot);
            nextCough.Remove(bot);
            try { if (modif != null && !bot.IsDead) bot.Settings.Current.Dismiss(modif); }
            catch (Exception) { }
        }

        private static readonly Dictionary<BotOwner, float> noted = new Dictionary<BotOwner, float>();

        /// <summary>For the log: what the gas has a bot doing, no more than once every few seconds each.</summary>
        internal static void Note(BotOwner bot, string what)
        {
            if (bot == null || noted.TryGetValue(bot, out float at) && Time.time < at) return;
            noted[bot] = Time.time + 6f;
            Plugin.Log.LogInfo($"[siege] A {bot.Profile.Info.Settings.Role} {what}.");
        }

        // Fled it lately: kept clear of its edge a few seconds more, or his own AI walks him straight back in.
        private static readonly Dictionary<BotOwner, float> fled = new Dictionary<BotOwner, float>();

        internal static void Fled(BotOwner bot) { if (bot != null) fled[bot] = Time.time + 5f; }

        /// <summary>Just out of the gas he fled, and still by it: keep going.</summary>
        internal static bool StillFleeing(BotOwner bot) => bot != null && fled.TryGetValue(bot, out float until) && Time.time < until && Near(bot.Position, 1.5f);

        internal static void Reset()
        {
            noted.Clear();
            fled.Clear();
            foreach (var bot in blinded.Keys.ToList()) Clear(bot);
            blinded.Clear();
            nextCough.Clear();
            clouds.Clear();
            goneOff.Clear();
            botIn.Clear();
            throwing.Clear();
            holding.Clear();
            ticked.Clear();
            shown = "";
        }

        // ---- throwing it -----------------------------------------------------------------------------------------------------

        // Throwing now, until then: the siege's layer holds him still for it, and the throw's driven from here.
        private static readonly Dictionary<BotOwner, float> throwing = new Dictionary<BotOwner, float>();
        private static readonly Dictionary<BotOwner, int> ticked = new Dictionary<BotOwner, int>();

        internal static bool Throwing(BotOwner bot)
        {
            if (bot == null || !throwing.TryGetValue(bot, out float until)) return false;
            if (Time.time < until && !bot.IsDead) return true;
            throwing.Remove(bot);
            return false;
        }

        /// <summary>A gas grenade he has on him, or null.</summary>
        internal static ThrowWeap GasOn(BotOwner bot)
        {
            try { return bot?.GetPlayer?.Inventory?.Equipment?.GetAllItems().OfType<ThrowWeap>().FirstOrDefault(g => g.TemplateId.ToString() == Grenade); }
            catch (Exception) { return null; }
        }

        /// <summary>Whether he could get his gas onto there from where he stands: a clear throw, low enough for the ceiling.</summary>
        internal static AIGreanageThrowData Arc(BotOwner bot, Vector3 target)
        {
            var grenades = bot?.WeaponManager?.Grenades;
            if (grenades == null) return null;
            Vector3 from = bot.GetPlayer.WeaponRoot.position;
            float power = bot.Settings.FileSettings.Grenade.MAX_THROW_POWER / .5f;
            // Indoors: the flattest throws first, a roll along the floor last.
            foreach (var angle in new[] { AIGreandeAng.ang15, AIGreandeAng.ang25, AIGreandeAng.ang35, AIGreandeAng.ang5 })
            {
                try
                {
                    var data = AIGrenadeHelper.CanThrowGrenade2(from, target, power, angle, 2f * 2f, .5f);
                    if (data != null && data.CanThrow) return data;
                }
                catch (Exception) { }
            }
            return null;
        }

        /// <summary>
        /// Somewhere he can get gas to that's as close to there as he can manage: there, or nearer him along the way, the floor
        /// where it lands still within the cloud's reach of the spot.
        /// </summary>
        internal static bool Aim(BotOwner bot, Vector3 at, out Vector3 spot, out AIGreanageThrowData data)
        {
            spot = at;
            data = null;
            Vector3 from = bot.Position;
            Vector3 way = from - at;
            way.y = 0f;
            float far = way.magnitude;
            for (float back = 0f; back <= Mathf.Min(far - 2f, Reach - 2f); back += 1.5f)
            {
                Vector3 p = at + (far > .01f ? way / far : Vector3.zero) * back;
                if (!NavMesh.SamplePosition(p, out var hit, 1.5f, NavMesh.AllAreas)) continue;
                data = Arc(bot, hit.position + Vector3.up * .2f);
                if (data != null) { spot = hit.position; return true; }
            }
            return false;
        }

        /// <summary>
        /// The throw itself: the game's own, with his own grenade, so every game sees it and the gas mod makes the cloud. A
        /// smoke grenade goes the same way (<paramref name="isGas"/> false): the game makes its smoke.
        /// </summary>
        internal static IEnumerator Throw(BotOwner bot, ThrowWeap gas, AIGreanageThrowData data, Vector3 spot, Action<bool> done, bool isGas = true, string what = "smoke")
        {
            var grenades = bot.WeaponManager.Grenades;
            bool ok = false;
            throwing[bot] = Time.time + 7f;
            holding[bot] = gas;
            try
            {
                grenades.SetThrowParams(gas);
                grenades.SetThrowData(data);
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Gas throw couldn't start: " + e.Message); throwing.Remove(bot); holding.Remove(bot); done?.Invoke(false); yield break; }
            float giveUp = Time.time + 6f;
            while (Time.time < giveUp && bot != null && !bot.IsDead)
            {
                Tick(bot, gas);
                // Gone from his kit: it's out of his hand.
                if (!Has(bot, gas)) { ok = true; break; }
                if (data.ThrowComplete && !grenades.ThrowindNow) { ok = !Has(bot, gas); break; }
                yield return null;
            }
            throwing.Remove(bot);
            ticked.Remove(bot);
            holding.Remove(bot);
            if (ok && !isGas) Plugin.Log.LogInfo($"[siege] A {bot.Profile.Info.Settings.Role} threw {what} at {spot:F1}.");
            else if (ok)
            {
                gasCount++;
                SiegeState.Set("gas", System.FormattableString.Invariant($"{gasCount}|{spot.x:F2}|{spot.y:F2}|{spot.z:F2}"));
                Net.Broadcast();
                Plugin.Log.LogInfo($"[siege] A {bot.Profile.Info.Settings.Role} threw gas at {spot:F1}.");
            }
            else
            {
                string why;
                try { why = bot == null || bot.IsDead ? "he's dead" : $"layer {bot.Brain?.ActiveLayerName()}, in hands {bot.GetPlayer.HandsController?.GetType().Name}, throwing now {grenades.ThrowindNow}, step {grenades.GrenadeActionType}, his grenade {(grenades.grenade == gas ? "this one" : grenades.grenade?.ShortName.Localized() ?? "none")}, still on him {Has(bot, gas)}"; }
                catch (Exception e) { why = e.Message; }
                Plugin.Log.LogInfo($"[siege] {(isGas ? "A gas throw" : "Throwing " + what)} at {spot:F1} didn't happen: {why}.");
                try { if (bot != null && !bot.IsDead && bot.GetPlayer.HandsController is IGrenadeController) bot.WeaponManager.Selector.TakePrevWeapon(); }
                catch (Exception) { }
            }
            done?.Invoke(ok);
        }

        private static int gasCount;

        /// <summary>For the layer and the throw, once a frame each: the game's throw, step by step, with the grenade he's throwing.</summary>
        internal static void Tick(BotOwner bot) => Tick(bot, bot != null && holding.TryGetValue(bot, out var held) ? held : GasOn(bot));

        // The grenade each one throwing has in hand (gas or smoke): his own AI can't swap it for another meanwhile.
        private static readonly Dictionary<BotOwner, ThrowWeap> holding = new Dictionary<BotOwner, ThrowWeap>();

        // Whether it's still on him (not yet thrown).
        private static bool Has(BotOwner bot, ThrowWeap grenade)
        {
            try { return bot?.GetPlayer?.Inventory?.Equipment?.GetAllItems().Contains(grenade) == true; }
            catch (Exception) { return false; }
        }

        private static void Tick(BotOwner bot, ThrowWeap gas)
        {
            if (bot == null) return;
            if (ticked.TryGetValue(bot, out int frame) && frame == Time.frameCount) return;
            ticked[bot] = Time.frameCount;
            try
            {
                bot.Mover?.Stop();
                var grenades = bot.WeaponManager.Grenades;
                // Until it's in his hand, it's the gas he's to throw, whatever his own AI last picked.
                if (gas != null && !grenades.ThrowindNow) grenades.SetThrowParams(gas);
                grenades.DoThrow();
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Gas throw: " + e.Message); throwing.Remove(bot); }
        }
    }
}
