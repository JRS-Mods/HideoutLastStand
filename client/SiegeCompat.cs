using System;
using System.Reflection;
using HarmonyLib;

namespace HideoutSiege
{
    /// <summary>
    /// Keeps other bot mods out of each other's way in a siege. Each one is optional and found by name, so nothing here
    /// matters if the mod isn't installed, and a mod that changes shape only loses its own fix.
    /// </summary>
    internal static class SiegeCompat
    {
        private static bool applied;

        private static PropertyInfo vagabondState;
        private static bool vagabondLooked;

        /// <summary>
        /// Vagabond, with its hideout limit on: you're out on the map and can only get into your hideout from its extract.
        /// You can't defend it from out there, only let them in (or be robbed while you're out).
        /// </summary>
        internal static bool AwayFromHideout
        {
            get
            {
                if (!vagabondLooked)
                {
                    vagabondLooked = true;
                    vagabondState = AccessTools.TypeByName("Vagabond.Client.Vagabond")?.GetProperty("State", BindingFlags.Public | BindingFlags.Static);
                    if (vagabondState != null) Plugin.Log.LogInfo("[siege] Vagabond found: you can only defend your hideout when you're at it.");
                }
                if (vagabondState == null) return false;
                try
                {
                    var state = vagabondState.GetValue(null);
                    return state != null && Traverse.Create(state).Property("LimitHideoutAccess").GetValue<bool>() && !Traverse.Create(state).Property("HideoutAccessible").GetValue<bool>();
                }
                catch (Exception) { return false; }
            }
        }

        internal static void Apply()
        {
            if (applied) return;
            applied = true;
            var harmony = new Harmony(Plugin.Id + ".compat");
            Patch(harmony, "SAIN's location check", "SAIN.Components.LocationClass", "parseLocation", nameof(SainLocation));
            Patch(harmony, "ORBIT's bot brain", "Orbit.Brain.OrbitBrainLayer", "IsActive", nameof(OrbitLayer));
            // ORBIT also puts bots to "sleep" and moves them itself, by its own map of waypoints. The hideout has none (its
            // grid is 1x1), so a sleeping attacker's every route was swapped for one from ORBIT's waypoint 12 m off, and he
            // stood still with a route to you. And it skips the legs of any bot it counts as its own.
            Patch(harmony, "ORBIT's sleeping bots", "Orbit.Systems.NativeGhostSystem", "CanSleep", nameof(OrbitNoSleep));
            Patch(harmony, "ORBIT's bot legs", "Orbit.Core.BotRoster", "IsOrbitActive", nameof(OrbitNotActive));
            // That check is small enough to be folded into ORBIT's own patch, out of reach of the one above: so its patch too.
            Patch(harmony, "ORBIT's skipped steps", "Orbit.Patches.ManualFixedUpdateSkipPatch", "PatchPrefix", nameof(OrbitLegsRun));
            // SAIN skips the game's walking for any bot it counts as in a fight, as its own fighting moves it. But the siege's
            // layer is above SAIN's, so while it's walking an attacker to you, SAIN's isn't running and nothing moved him: he
            // stood with a route to you and never took a step (most of those "isn't getting anywhere"). Its legs run then.
            Patch(harmony, "SAIN's walking", "SAIN.Patches.Movement.BotMoverManualFixedUpdatePatch", "PatchPrefix", nameof(SainLegs));
            // SAIN walks a bot itself, from its own part of him that runs whatever his thinking's doing: the siege stopping
            // his thinking to hold him outside didn't stop that (one walked off the stairs 40 times a wave, the one who'd set
            // the charge back down to the door), and it fought the siege's own walk for a breacher (jammed short of the
            // door, again and again: 2026-12-13). Not for anyone the siege is holding or walking.
            Patch(harmony, "SAIN's own walking", "SAIN.SAINComponent.Classes.Mover.SAINMoverClass", "ManualUpdate", nameof(SainMoverHeld));
            SainForSmugglers();
            // PIT Fireteams: your AI teammates fight beside you. None of the attackers can be talked round into one of
            // them, or made a friendly encounter: they're all here for your hideout.
            // (Two of them: one bot, or a group of them.)
            Patch(harmony, "PIT Fireteams' friendly encounters", "pitTeam.Modules.FriendlyEncounterPopulation", "CanAdmit", nameof(PitNoFriends), args: new[] { typeof(EFT.BotOwner), typeof(int).MakeByRefType(), typeof(int).MakeByRefType(), typeof(int).MakeByRefType() });
            Patch(harmony, "PIT Fireteams' friendly groups", "pitTeam.Modules.FriendlyEncounterPopulation", "CanAdmit", nameof(PitNoFriendlyGroup), args: new[] { typeof(System.Collections.Generic.IList<EFT.BotOwner>), typeof(int).MakeByRefType(), typeof(int).MakeByRefType(), typeof(int).MakeByRefType() });
            Patch(harmony, "PIT Fireteams' allegiance", "pitTeam.Modules.AllegiancePmcFriendship", "IsSelectedFriendly", nameof(PitNoFriends));
            Patch(harmony, "PIT Fireteams' recruiting", "pitTeam.Modules.AllegiancePmcFriendship", "CanRecruit", nameof(PitNoFriends));
        }

        private static bool huntPatched;

        /// <summary>
        /// MoreBotsAPI's hunt manager isn't set up for the hideout, so its look at each new bot threw, and that bot never came
        /// in (PIT Fireteams' teammates and attackers alike). In a siege, what it throws there is let go.
        /// </summary>
        internal static void QuietHunts(Harmony harmony)
        {
            if (huntPatched) return;
            huntPatched = true;
            var target = AccessTools.Method(AccessTools.TypeByName("MoreBotsAPI.Components.HuntManager"), "OnBotCreated");
            if (target == null) return;
            try
            {
                harmony.Patch(target, finalizer: new HarmonyMethod(typeof(SiegeCompat), nameof(HuntsInSiege)));
                Plugin.Log.LogInfo("[compat] Handling MoreBotsAPI's hunt manager in a siege.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[compat] Couldn't handle MoreBotsAPI's hunt manager: " + e.Message); }
        }

        private static Exception HuntsInSiege(Exception __exception) => __exception != null && SiegeLauncher.InSiege ? null : __exception;

        private static Func<string, bool> pitFollower;
        private static bool pitLooked;

        // Whether PIT Fireteams is loaded: without it its server routes aren't there, and every ask was an "Unhandled" error
        // in the server's log (every 4 seconds in the hideout). Looked for once PIT would have loaded (it loads after us).
        private static bool? pitInstalled;
        internal static bool PitInstalled
        {
            get
            {
                if (pitInstalled == null && UnityEngine.Time.frameCount >= 30)
                    pitInstalled = AccessTools.TypeByName("pitTeam.Patches.SyntheticTeammateAutoJoinLoader") != null;
                return pitInstalled == true && !pitServerMissing;
            }
        }

        // PIT's client without its server mod (a player's report): every ask still an "Unhandled" error. The first ask that
        // gets no roster back stops them for the session.
        private static bool pitServerMissing;

        /// <summary>A reply to PIT's teammates route: false (and no more asking) if it isn't a roster.</summary>
        internal static bool PitAnswered(System.Threading.Tasks.Task<string> reply)
        {
            bool ok = false;
            try
            {
                if (!reply.IsFaulted && !string.IsNullOrEmpty(reply.Result))
                {
                    var json = Newtonsoft.Json.Linq.JToken.Parse(reply.Result);
                    ok = json.Type == Newtonsoft.Json.Linq.JTokenType.Array || json["data"] is Newtonsoft.Json.Linq.JArray;
                }
            }
            catch (Exception) { }
            if (!ok && !pitServerMissing)
            {
                pitServerMissing = true;
                Plugin.Log.LogWarning("[compat] PIT Fireteams is loaded but its server didn't answer for your teammates (is its server mod installed?): not asking again this session.");
            }
            return ok;
        }

        /// <summary>One of PIT Fireteams' AI teammates (yours or another player's): on your side, defending.</summary>
        internal static bool PitFollower(EFT.IPlayer player)
        {
            if (player == null || !player.IsAI) return false;
            if (!pitLooked)
            {
                pitLooked = true;
                var method = AccessTools.Method(AccessTools.TypeByName("pitTeam.Modules.BossPlayers"), "IsFollowerProfileId", new[] { typeof(string) });
                // Called as a delegate, not through reflection: it's asked whenever a bot meets anyone.
                try { if (method != null && method.IsStatic && method.ReturnType == typeof(bool)) pitFollower = (Func<string, bool>)Delegate.CreateDelegate(typeof(Func<string, bool>), method); }
                catch (Exception e) { Plugin.Log.LogWarning("[compat] PIT Fireteams' teammates can't be told apart: " + e.Message); }
                if (pitFollower != null) Plugin.Log.LogInfo("[compat] PIT Fireteams found: your teammates defend the hideout with you.");
            }
            if (pitFollower == null) return false;
            try { return pitFollower(player.ProfileId); }
            catch (Exception) { return false; }
        }

        /// <summary>Whether a bots' group is PIT Fireteams' teammates.</summary>
        internal static bool PitGroup(BotsGroup group)
        {
            if (group == null) return false;
            for (int i = 0; i < group.MembersCount; i++)
            {
                var member = group.Member(i);
                if (member != null && member.GetPlayer != null && PitFollower(member.GetPlayer)) return true;
            }
            return false;
        }

        private static bool PitNoFriends(EFT.BotOwner __0, ref bool __result)
        {
            if (!SiegeMoves.Attacker(__0)) return true;
            __result = false;
            return false;
        }

        private static bool PitNoFriendlyGroup(System.Collections.Generic.IList<EFT.BotOwner> __0, ref bool __result)
        {
            if (__0 == null) return true;
            foreach (var bot in __0)
                if (SiegeMoves.Attacker(bot)) { __result = false; return false; }
            return true;
        }

        // Smugglers are the game's arenaFighterEvent, which thinks with the PMC brain. SAIN takes that brain's own fighting
        // away from them (as it does for Raiders, who share it) but only gives its own to the ArenaFighter brain, so they
        // were left with neither: one would stand and look at you. This gives them SAIN's, the way SAIN gives it to Raiders.
        private static void SainForSmugglers()
        {
            try
            {
                var add = AccessTools.Method("SAIN.BigBrainHandler+BrainAssignment:AddCustomLayersToRaiders");
                if (add == null)
                {
                    if (AccessTools.TypeByName("SAIN.SAINPlugin") != null) Plugin.Log.LogWarning("[compat] This SAIN has no way to give Smugglers its fighting: they may stand still.");
                    return;
                }
                add.Invoke(null, new object[] { new System.Collections.Generic.List<EFT.WildSpawnType> { EFT.WildSpawnType.arenaFighterEvent } });
                Plugin.Log.LogInfo("[compat] Smugglers fight with SAIN.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[compat] Couldn't give Smugglers SAIN's fighting: " + (e.InnerException ?? e).Message); }
        }

        private static bool earlyApplied;

        /// <summary>For mods that act as the raid is being created, before the siege's map is built: once every plugin is loaded.</summary>
        internal static void ApplyEarly()
        {
            if (earlyApplied) return;
            earlyApplied = true;
            var harmony = new Harmony(Plugin.Id + ".compat.early");
            // Tushonka Territories looks the raid's map up in its own table of maps as the raid is created, and the siege's
            // isn't in it: "Specified argument was out of the range of valid values", and Fika dropped the raid. Its own
            // "no state for this map" path leaves its spawner switched off, which its other patches already allow for.
            Patch(harmony, "Tushonka Territories' spawns", "TerritoryClient.Spawns.TerritoriesSpawnScenario", "Init", nameof(TerritoriesNoSpawns));
            // Its kill counter would send the siege's kills to its server as a battle on a map it doesn't have, which throws
            // there; and one left running by a raid that never loaded made the next raid's start log an error.
            Patch(harmony, "Tushonka Territories' kill counter", "TerritoryClient.Services.KillCounter", "StartRaid", nameof(TerritoriesNoCount));
            // HollywoodFX and HollywoodGraphics both work on a bloom effect that a raid's camera has and the hideout's hasn't:
            // the screen went black behind the security camera, with an error every frame. The siege's camera is given one
            // (SiegeBloom), and both mods then run in a siege as in any raid.
            bool hollywoodFx = AccessTools.TypeByName("HollywoodFX.Plugin") != null;
            bool hollywoodGraphics = AccessTools.TypeByName("HollywoodGraphics.GraphicsControllerInitPatch") != null;
            if (hollywoodFx || hollywoodGraphics) SiegeBloom.Hook(harmony);
            // HollywoodGraphics sets the bloom up as a raid starts, which is how it's known to be wanted on screen: it stands
            // down by itself when Amands Graphics is installed.
            Patch(harmony, "HollywoodGraphics' camera effects", "HollywoodGraphics.GraphicsControllerInitPatch", "Postfix", nameof(HollywoodBloomWanted));
            // Extra Lives gives you your lives as a raid starts, but not in the hideout, which it knows by its scene
            // (bunker_2). The siege is played in that scene, so you went in with none (or what an earlier raid left you),
            // and died as if it weren't installed. A siege is a raid, so it's not the hideout to it: your lives are set as
            // in any raid, and going down is its own downed and revive as in any raid.
            Patch(harmony, "Extra Lives' lives in a siege", "ExtraLives.Patches.RaidStartPatch", "IsInHideout", nameof(ExtraLivesNotHideout));
        }

        private static bool ExtraLivesNotHideout(ref bool __result)
        {
            if (!SiegeLauncher.InSiege) return true;
            __result = false;
            return false;
        }

        private static void HollywoodBloomWanted() => SiegeBloom.Wanted();

        private static bool IsSiegeMap(string locationId) => string.Equals(locationId, SiegeIds.LocationId, StringComparison.OrdinalIgnoreCase);

        private static bool TerritoriesNoSpawns(JsonType.LocationSettings.Location ____location) => !IsSiegeMap(____location?.Id);

        private static bool TerritoriesNoCount(string __0) => !IsSiegeMap(__0);

        private static void Patch(Harmony harmony, string what, string typeName, string method, string prefix, string fallbackTypeName = null, Type[] args = null)
        {
            try
            {
                Type type = AccessTools.TypeByName(typeName);
                if (type == null && fallbackTypeName != null)
                {
                    foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        if (assembly.GetName().Name != "ORBIT") continue;
                        foreach (Type t in AccessTools.GetTypesFromAssembly(assembly))
                            if (t.Name == fallbackTypeName) type = t;
                    }
                }
                if (type == null) return;
                MethodInfo target = AccessTools.Method(type, method, args);
                if (target == null) { Plugin.Log.LogWarning($"[compat] {what}: {typeName}.{method} has moved, so this isn't handled."); return; }
                harmony.Patch(target, new HarmonyMethod(typeof(SiegeCompat), prefix));
                Plugin.Log.LogInfo($"[compat] Handling {what}.");
            }
            catch (Exception e) { Plugin.Log.LogWarning($"[compat] {what}: {e.Message}"); }
        }

        // SAIN logs an error every frame for a map it doesn't know. Factory is its closest match: indoors and close quarters.
        private static bool SainLocation(ref object __result, MethodBase __originalMethod)
        {
            if (!SiegeLauncher.Selected) return true;
            __result = Enum.Parse(((MethodInfo)__originalMethod).ReturnType, "Factory");
            return false;
        }

        // ORBIT plans routes across zones the hideout doesn't have, and its bots would stand idle. Bots stay under SAIN or the game's own AI here.
        private static bool OrbitLayer(ref bool __result)
        {
            if (!SiegeLauncher.Selected) return true;
            __result = false;
            return false;
        }

        private static bool OrbitNoSleep(ref bool __result)
        {
            if (!SiegeLauncher.Selected) return true;
            __result = false;
            return false;
        }

        private static bool SainLegs(object __0, ref bool __result)
        {
            if (!SiegeLauncher.Selected || !(__0 is BotMover mover) || !SiegePush.Walking(mover._owner)) return true;
            __result = true;
            return false;
        }

        private static PropertyInfo sainBotOwner;

        private static bool SainMoverHeld(object __instance)
        {
            if (!SiegeLauncher.Selected || __instance == null || SiegeDirector.Instance == null) return true;
            try
            {
                if (sainBotOwner == null) sainBotOwner = AccessTools.Property(__instance.GetType(), "BotOwner");
                var bot = sainBotOwner?.GetValue(__instance) as EFT.BotOwner;
                if (bot == null) return true;
                // Not those shooting a shutter down: SAIN aims for them.
                return !(SiegeDirector.HeldStill(bot) || SiegePush.Walking(bot));
            }
            catch (Exception) { return true; }
        }

        // ORBIT's prefix says whether the game's own step runs: in a siege, always.
        private static bool OrbitLegsRun(ref bool __result)
        {
            if (!SiegeLauncher.Selected) return true;
            __result = true;
            return false;
        }

        private static bool OrbitNotActive(ref bool __result)
        {
            if (!SiegeLauncher.Selected) return true;
            __result = false;
            return false;
        }
    }
}
