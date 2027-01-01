using System;
using System.Reflection;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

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
            Patch("SAIN's location check", "SAIN.Components.LocationClass", "parseLocation", t => new SainLocationPatch(t));
            Patch("ORBIT's bot brain", "Orbit.Brain.OrbitBrainLayer", "IsActive", t => new OrbitLayerPatch(t));
            // ORBIT also puts bots to "sleep" and moves them itself, by its own map of waypoints. The hideout has none (its
            // grid is 1x1), so a sleeping attacker's every route was swapped for one from ORBIT's waypoint 12 m off, and he
            // stood still with a route to you. And it skips the legs of any bot it counts as its own.
            Patch("ORBIT's sleeping bots", "Orbit.Systems.NativeGhostSystem", "CanSleep", t => new OrbitNoSleepPatch(t));
            Patch("ORBIT's bot legs", "Orbit.Core.BotRoster", "IsOrbitActive", t => new OrbitNotActivePatch(t));
            // That check is small enough to be folded into ORBIT's own patch, out of reach of the one above: so its patch too.
            Patch("ORBIT's skipped steps", "Orbit.Patches.ManualFixedUpdateSkipPatch", "PatchPrefix", t => new OrbitLegsRunPatch(t));
            // SAIN skips the game's walking for any bot it counts as in a fight, as its own fighting moves it. But the siege's
            // layer is above SAIN's, so while it's walking an attacker to you, SAIN's isn't running and nothing moved him: he
            // stood with a route to you and never took a step (most of those "isn't getting anywhere"). Its legs run then.
            Patch("SAIN's walking", "SAIN.Patches.Movement.BotMoverManualFixedUpdatePatch", "PatchPrefix", t => new SainLegsPatch(t));
            // SAIN walks a bot itself, from its own part of him that runs whatever his thinking's doing: the siege stopping
            // his thinking to hold him outside didn't stop that (one walked off the stairs 40 times a wave, the one who'd set
            // the charge back down to the door), and it fought the siege's own walk for a breacher (jammed short of the
            // door, again and again: 2026-12-13). Not for anyone the siege is holding or walking.
            Patch("SAIN's own walking", "SAIN.SAINComponent.Classes.Mover.SAINMoverClass", "ManualUpdate", t => new SainMoverHeldPatch(t));
            SainForSmugglers();
            // PIT Fireteams: your AI teammates fight beside you. None of the attackers can be talked round into one of
            // them, or made a friendly encounter: they're all here for your hideout.
            // (Two of them: one bot, or a group of them.)
            Patch("PIT Fireteams' friendly encounters", "pitTeam.Modules.FriendlyEncounterPopulation", "CanAdmit", t => new PitNoFriendsPatch(t), args: new[] { typeof(EFT.BotOwner), typeof(int).MakeByRefType(), typeof(int).MakeByRefType(), typeof(int).MakeByRefType() });
            Patch("PIT Fireteams' friendly groups", "pitTeam.Modules.FriendlyEncounterPopulation", "CanAdmit", t => new PitNoFriendlyGroupPatch(t), args: new[] { typeof(System.Collections.Generic.IList<EFT.BotOwner>), typeof(int).MakeByRefType(), typeof(int).MakeByRefType(), typeof(int).MakeByRefType() });
            Patch("PIT Fireteams' allegiance", "pitTeam.Modules.AllegiancePmcFriendship", "IsSelectedFriendly", t => new PitNoFriendsPatch(t));
            Patch("PIT Fireteams' recruiting", "pitTeam.Modules.AllegiancePmcFriendship", "CanRecruit", t => new PitNoFriendsPatch(t));
        }

        private static bool huntPatched;

        /// <summary>
        /// MoreBotsAPI's hunt manager isn't set up for the hideout, so its look at each new bot threw, and that bot never came
        /// in (PIT Fireteams' teammates and attackers alike). In a siege, what it throws there is let go.
        /// </summary>
        internal static void QuietHunts()
        {
            if (huntPatched) return;
            huntPatched = true;
            var target = AccessTools.Method(AccessTools.TypeByName("MoreBotsAPI.Components.HuntManager"), "OnBotCreated");
            if (target == null) return;
            try
            {
                new HuntsInSiegePatch(target).Enable();
                Plugin.Log.LogInfo("[compat] Handling MoreBotsAPI's hunt manager in a siege.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[compat] Couldn't handle MoreBotsAPI's hunt manager: " + e.Message); }
        }

        private static Exception HuntsInSiege(Exception __exception) => __exception != null && SiegeLauncher.InSiege ? null : __exception;

        private sealed class HuntsInSiegePatch : TargetedPatch
        {
            internal HuntsInSiegePatch(MethodBase target) : base(target) { }

            [PatchFinalizer]
            private static Exception Finalizer(Exception __exception) => HuntsInSiege(__exception);
        }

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
                    var json = Json.Parse(reply.Result);
                    ok = json is System.Text.Json.Nodes.JsonArray || (json as System.Text.Json.Nodes.JsonObject)?["data"] is System.Text.Json.Nodes.JsonArray;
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

        private sealed class PitNoFriendsPatch : TargetedPatch
        {
            internal PitNoFriendsPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static bool Prefix(EFT.BotOwner __0, ref bool __result) => PitNoFriends(__0, ref __result);
        }

        private static bool PitNoFriendlyGroup(System.Collections.Generic.IList<EFT.BotOwner> __0, ref bool __result)
        {
            if (__0 == null) return true;
            foreach (var bot in __0)
                if (SiegeMoves.Attacker(bot)) { __result = false; return false; }
            return true;
        }

        private sealed class PitNoFriendlyGroupPatch : TargetedPatch
        {
            internal PitNoFriendlyGroupPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static bool Prefix(System.Collections.Generic.IList<EFT.BotOwner> __0, ref bool __result) => PitNoFriendlyGroup(__0, ref __result);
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
            // Tushonka Territories looks the raid's map up in its own table of maps as the raid is created, and the siege's
            // isn't in it: "Specified argument was out of the range of valid values", and Fika dropped the raid. Its own
            // "no state for this map" path leaves its spawner switched off, which its other patches already allow for.
            Patch("Tushonka Territories' spawns", "TerritoryClient.Spawns.TerritoriesSpawnScenario", "Init", t => new TerritoriesNoSpawnsPatch(t));
            // Its kill counter would send the siege's kills to its server as a battle on a map it doesn't have, which throws
            // there; and one left running by a raid that never loaded made the next raid's start log an error.
            Patch("Tushonka Territories' kill counter", "TerritoryClient.Services.KillCounter", "StartRaid", t => new TerritoriesNoCountPatch(t));
            // HollywoodFX and HollywoodGraphics both work on a bloom effect that a raid's camera has and the hideout's hasn't:
            // the screen went black behind the security camera, with an error every frame. The siege's camera is given one
            // (SiegeBloom), and both mods then run in a siege as in any raid.
            bool hollywoodFx = AccessTools.TypeByName("HollywoodFX.Plugin") != null;
            bool hollywoodGraphics = AccessTools.TypeByName("HollywoodGraphics.GraphicsControllerInitPatch") != null;
            if (hollywoodFx || hollywoodGraphics) SiegeBloom.Hook();
            // HollywoodGraphics sets the bloom up as a raid starts, which is how it's known to be wanted on screen: it stands
            // down by itself when Amands Graphics is installed.
            Patch("HollywoodGraphics' camera effects", "HollywoodGraphics.GraphicsControllerInitPatch", "Postfix", t => new HollywoodBloomWantedPatch(t));
            // Extra Lives gives you your lives as a raid starts, but not in the hideout, which it knows by its scene
            // (bunker_2). The siege is played in that scene, so you went in with none (or what an earlier raid left you),
            // and died as if it weren't installed. A siege is a raid, so it's not the hideout to it: your lives are set as
            // in any raid, and going down is its own downed and revive as in any raid.
            Patch("Extra Lives' lives in a siege", "ExtraLives.Patches.RaidStartPatch", "IsInHideout", t => new ExtraLivesNotHideoutPatch(t));
            // Fika tells everyone else "X started a raid on Suburbs", the siege's map. It says what it is instead.
            Patch("Fika's raid notice", "Fika.Core.Networking.Websocket.Notifications.StartRaidNotification", "get_Description", t => new FikaRaidNoticePatch(t));
            Patch("Fika's raid notice from a headless", "Fika.Core.Networking.Websocket.FikaNotificationManager", "WebSocket_OnMessage", t => new FikaRaidNoticeRequesterPatch(t));
            // Fika's online players list offers to join a raid only on a map you could pick yourself (by level and quests). The
            // siege's is kept off the map list, so it never offered one: it does now, as for any raid.
            Patch("Fika's join from the players list", "Fika.Core.UI.Custom.MainMenuUIScript", "HasLocationAccess", t => new FikaJoinSiegePatch(t));
        }

        private static bool FikaJoinSiege(object[] args, ref bool result)
        {
            if (args == null || args.Length == 0 || args[0] == null || !IsSiegeMap(Traverse.Create(args[0]).Field("Location").GetValue<string>())) return true;
            result = true;
            return false;
        }

        private sealed class FikaJoinSiegePatch : TargetedPatch
        {
            internal FikaJoinSiegePatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static bool Prefix(object[] __args, ref bool __result) => FikaJoinSiege(__args, ref __result);
        }

        // A headless's siege is the hideout of whoever asked for it, a name Fika's game doesn't keep from the notice.
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> headlessFor = new();

        private static void FikaRaidNoticeRequester(string data)
        {
            if (data == null || data.IndexOf("headlessRequesterName", StringComparison.Ordinal) < 0) return;
            try
            {
                using var json = System.Text.Json.JsonDocument.Parse(data);
                var root = json.RootElement;
                if (root.TryGetProperty("isHeadlessRaid", out var headless) && headless.ValueKind == System.Text.Json.JsonValueKind.True
                    && root.TryGetProperty("nickname", out var nickname) && root.TryGetProperty("headlessRequesterName", out var requester)
                    && !string.IsNullOrEmpty(requester.GetString()))
                    headlessFor[nickname.GetString() ?? ""] = requester.GetString();
            }
            catch (Exception) { }
        }

        private sealed class FikaRaidNoticeRequesterPatch : TargetedPatch
        {
            internal FikaRaidNoticeRequesterPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static void Prefix(string data) => FikaRaidNoticeRequester(data);
        }

        private static void FikaRaidNotice(object notice, ref string result)
        {
            var fields = Traverse.Create(notice);
            if (!IsSiegeMap(fields.Field("Location").GetValue<string>())) return;
            string name = fields.Field("Nickname").GetValue<string>() ?? "";
            // The server's name for a headless needn't start "headless_" (it can be "Headless"): whatever it is, it's in the list.
            if (headlessFor.TryGetValue(name, out string who)) name = who;
            else if (name.StartsWith("headless_", StringComparison.Ordinal)) name = "Headless Client";
            // Fika's own green for a name, and blue for a map.
            result = Loc.T("fika.startedDefense", $"<color=#32a852>{name}</color>", $"<color=#51c6db>{Loc.T("fika.hideout")}</color>");
        }

        private sealed class FikaRaidNoticePatch : TargetedPatch
        {
            internal FikaRaidNoticePatch(MethodBase target) : base(target) { }

            [PatchPostfix]
            private static void Postfix(object __instance, ref string __result) => FikaRaidNotice(__instance, ref __result);
        }

        private static bool ExtraLivesNotHideout(ref bool __result)
        {
            if (!SiegeLauncher.InSiege) return true;
            __result = false;
            return false;
        }

        private sealed class ExtraLivesNotHideoutPatch : TargetedPatch
        {
            internal ExtraLivesNotHideoutPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static bool Prefix(ref bool __result) => ExtraLivesNotHideout(ref __result);
        }

        private static void HollywoodBloomWanted() => SiegeBloom.Wanted();

        private sealed class HollywoodBloomWantedPatch : TargetedPatch
        {
            internal HollywoodBloomWantedPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static void Prefix() => HollywoodBloomWanted();
        }

        private static bool IsSiegeMap(string locationId) => string.Equals(locationId, SiegeIds.LocationId, StringComparison.OrdinalIgnoreCase);

        private static bool TerritoriesNoSpawns(JsonType.LocationSettings.Location ____location) => !IsSiegeMap(____location?.Id);

        private sealed class TerritoriesNoSpawnsPatch : TargetedPatch
        {
            internal TerritoriesNoSpawnsPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static bool Prefix(JsonType.LocationSettings.Location ____location) => TerritoriesNoSpawns(____location);
        }

        private static bool TerritoriesNoCount(string __0) => !IsSiegeMap(__0);

        private sealed class TerritoriesNoCountPatch : TargetedPatch
        {
            internal TerritoriesNoCountPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static bool Prefix(string __0) => TerritoriesNoCount(__0);
        }

        private static void Patch(string what, string typeName, string method, Func<MethodBase, ModulePatch> patch, string fallbackTypeName = null, Type[] args = null)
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
                patch(target).Enable();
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

        private sealed class SainLocationPatch : TargetedPatch
        {
            internal SainLocationPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static bool Prefix(ref object __result, MethodBase __originalMethod) => SainLocation(ref __result, __originalMethod);
        }

        // ORBIT plans routes across zones the hideout doesn't have, and its bots would stand idle. Bots stay under SAIN or the game's own AI here.
        private static bool OrbitLayer(ref bool __result)
        {
            if (!SiegeLauncher.Selected) return true;
            __result = false;
            return false;
        }

        private sealed class OrbitLayerPatch : TargetedPatch
        {
            internal OrbitLayerPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static bool Prefix(ref bool __result) => OrbitLayer(ref __result);
        }

        private static bool OrbitNoSleep(ref bool __result)
        {
            if (!SiegeLauncher.Selected) return true;
            __result = false;
            return false;
        }

        private sealed class OrbitNoSleepPatch : TargetedPatch
        {
            internal OrbitNoSleepPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static bool Prefix(ref bool __result) => OrbitNoSleep(ref __result);
        }

        private static bool SainLegs(object __0, ref bool __result)
        {
            if (!SiegeLauncher.Selected || !(__0 is BotMover mover) || !SiegePush.Walking(mover._owner)) return true;
            __result = true;
            return false;
        }

        private sealed class SainLegsPatch : TargetedPatch
        {
            internal SainLegsPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static bool Prefix(object __0, ref bool __result) => SainLegs(__0, ref __result);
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

        private sealed class SainMoverHeldPatch : TargetedPatch
        {
            internal SainMoverHeldPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static bool Prefix(object __instance) => SainMoverHeld(__instance);
        }

        // ORBIT's prefix says whether the game's own step runs: in a siege, always.
        private static bool OrbitLegsRun(ref bool __result)
        {
            if (!SiegeLauncher.Selected) return true;
            __result = true;
            return false;
        }

        private sealed class OrbitLegsRunPatch : TargetedPatch
        {
            internal OrbitLegsRunPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static bool Prefix(ref bool __result) => OrbitLegsRun(ref __result);
        }

        private static bool OrbitNotActive(ref bool __result)
        {
            if (!SiegeLauncher.Selected) return true;
            __result = false;
            return false;
        }

        private sealed class OrbitNotActivePatch : TargetedPatch
        {
            internal OrbitNotActivePatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static bool Prefix(ref bool __result) => OrbitNotActive(ref __result);
        }
    }
}
