using System.Reflection;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Generators.Loot;
using SPTarkov.Server.Core.Models.Eft.Common;

namespace HideoutSiege.Server;

/// <summary>
/// Keeps other server mods from choking on the siege's map. Mods that keep their own table per map know nothing of "Suburbs",
/// throw on it, and either stop the siege starting or leave it with no bots. Optional mods are found by name, so nothing here
/// matters if one isn't installed, and a mod that changes shape only loses its own fix.
/// </summary>
[Injectable(TypePriority = OnLoadOrder.PostLoad + 50)]
public sealed class SiegeCompat(ISptLogger<SiegeCompat> logger) : IOnLoad
{
    // The siege is fought indoors at close quarters, so where a mod wants a real map, it gets Factory.
    private const string StandIn = "factory4_day";

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        log = logger;
        var harmony = new Harmony("jrs.hideoutsiege.server.compat");
        // The siege has no loot of its own (its multipliers are 0 anyway), so the game's loot generation is skipped for it
        // outright, and with it every loot mod hooked in there: LotsofLoot threw "the given key 'suburbs' was not present".
        Patch(harmony, "loot mods", typeof(LocationLootGenerator), nameof(LocationLootGenerator.GenerateLocationLoot), nameof(NoLootForSiege), Priority.First);
        // APBS picks bots' weapons by map and throws "Map 'Suburbs' not found", so no bot spawned and the siege stood empty.
        Patch(harmony, "APBS's map weights", AccessTools.TypeByName("ProgressiveBotSystem.Models.MapRangeWeights"), "get_Item", nameof(ApbsMap));
        // Vagabond: you're somewhere on the map, and every raid moves you. The siege is in your hideout, so it mustn't:
        // it isn't one of Vagabond's maps, and ending a raid there left you on a map called "Nil" with nowhere to go.
        // It also shuts every location but the one you're on, the siege's among them.
        Patch(harmony, "Vagabond's raid start", AccessTools.TypeByName("Vagabond.Server.Patches.RaidJoinPatch"), "HandleRaidEntry", nameof(VagabondEntry));
        Patch(harmony, "Vagabond's raid end", AccessTools.TypeByName("Vagabond.Server.Patches.RaidEndPatch"), "HandleRaidEnd", nameof(VagabondEnd));
        Patch(harmony, "Vagabond's found-in-raid items", AccessTools.TypeByName("Vagabond.Server.Patches.RaidEndPatch"), "HandleFirItems", nameof(VagabondFir));
        var locations = AccessTools.TypeByName("Vagabond.Server.Patches.ChooseRaidLocationsPatch");
        var rewrite = locations is null ? null : AccessTools.Method(locations, "RewriteResponse");
        if (rewrite != null)
        {
            try { harmony.Patch(rewrite, postfix: new HarmonyMethod(typeof(SiegeCompat), nameof(VagabondLocations))); logger.Info("Hideout Last Stand: Vagabond found: the siege is kept out of its travels."); }
            catch (Exception e) { logger.Warning("Hideout Last Stand: couldn't keep the siege open with Vagabond: " + e.Message); }
        }
        // PIT Fireteams: how each teammate came out of the raid (killed: his kit's lost, his health set back; alive: what he
        // used kept off him). A practice risks nothing, theirs included, so none of it's kept from one: teammates killed in a
        // practice came to the next siege with no gun (a player's report).
        Patch(harmony, "PIT Fireteams' teammates' raid outcomes", AccessTools.TypeByName("pitTeam.Server.Services.FriendlyTeammateService"), "PersistDeathEscapeOutcomes", nameof(PitOutcomes));
        // Fika + PIT Fireteams: PIT's recruits come in as friend requests, which Fika's own list doesn't hold. Accepting or
        // declining one, Fika looked it up with Single() and threw "Sequence contains no matching element", and the throw
        // stopped the request before PIT's handler (which runs after it) got it: so they could be neither accepted nor
        // declined. Not finding one is now just "no such request" to Fika, and PIT's handler does the rest.
        var fikaRequests = AccessTools.TypeByName("FikaServer.Services.Cache.FriendRequestsService");
        var hasRequest = fikaRequests?.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(m => m.Name == "HasFriendRequest" && m.GetParameters().Length == 3);
        if (hasRequest != null)
        {
            try { harmony.Patch(hasRequest, finalizer: new HarmonyMethod(typeof(SiegeCompat), nameof(FikaNoSuchRequest))); }
            catch (Exception e) { logger.Warning("Hideout Last Stand: couldn't fix Fika's friend requests for PIT's recruits: " + e.Message); }
        }
        return Task.CompletedTask;
    }

    private static Exception? FikaNoSuchRequest(Exception? __exception, ref bool __result)
    {
        if (__exception is not InvalidOperationException) return __exception;
        __result = false;
        return null;
    }

    private void Patch(Harmony harmony, string what, Type? type, string method, string prefix, int priority = Priority.Normal)
    {
        if (type == null) return;
        try
        {
            MethodInfo? target = AccessTools.Method(type, method);
            if (target == null) { logger.Warning($"Hideout Last Stand: {type.Name}.{method} has moved, so {what} aren't handled in the siege."); return; }
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(SiegeCompat), prefix) { priority = priority });
        }
        catch (Exception e) { logger.Warning($"Hideout Last Stand: couldn't handle {what} in the siege: {e.Message}"); }
    }

    private static ISptLogger<SiegeCompat>? log;

    private static bool PitOutcomes(SPTarkov.Server.Core.Models.Common.MongoId sessionId, MethodBase __originalMethod, ref object? __result)
    {
        string session = sessionId.ToString();
        if (!SiegeStolen.InSiegeRaid(session) || !SiegePlayModes.Spares(session)) return true;
        try { __result = Activator.CreateInstance(((MethodInfo)__originalMethod).ReturnType); }
        catch (Exception) { return true; }
        log?.Info($"[siege] A practice: {session}'s PIT Fireteams teammates come out of it as they went in.");
        return false;
    }

    private static bool IsSiege(string? location) => string.Equals(location, SiegeIds.LocationId, StringComparison.OrdinalIgnoreCase);

    private static bool NoLootForSiege(string locationId, ref List<SpawnpointTemplate> __result)
    {
        if (!IsSiege(locationId)) return true;
        __result = [];
        return false;
    }

    private static void ApbsMap(ref string __0)
    {
        if (IsSiege(__0)) __0 = StandIn;
    }

    // Players whose siege is ending, so Vagabond's found-in-raid pass after it is skipped too.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> siegeEnding = new();

    private static bool VagabondEntry(object request)
    {
        string? location = Traverse.Create(request).Property("Location").GetValue<string>();
        return !IsSiege(location);
    }

    private static bool VagabondEnd(SPTarkov.Server.Core.Models.Common.MongoId sessionId, string locationName)
    {
        if (!IsSiege(locationName)) return true;
        siegeEnding[sessionId.ToString()] = true;
        return false;
    }

    private static bool VagabondFir(SPTarkov.Server.Core.Models.Common.MongoId sessionId) => !siegeEnding.TryRemove(sessionId.ToString(), out _);

    // Vagabond shuts every location but your map's: the siege's stays open, as it's in your hideout, not on a map.
    private static void VagabondLocations(object response)
    {
        try
        {
            if (Traverse.Create(response).Property("Locations").GetValue() is not System.Collections.IDictionary all) return;
            foreach (System.Collections.DictionaryEntry entry in all)
                if (entry.Value is SPTarkov.Server.Core.Models.Eft.Common.LocationBase location && IsSiege(location.Id))
                    location.Enabled = true;
        }
        catch (Exception) { }
    }
}
