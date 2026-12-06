using System.Collections.Concurrent;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services.InRaid;
using SPTarkov.Server.Core.Utils.Cloners;

namespace HideoutSiege.Server;

public record SiegeModeData : IRequestData
{
    // "" for a real invasion, "practice" or "endless".
    public string? Mode { get; init; }
    // Practice or endless in the shared hideout (the player's inside it), not their own.
    public bool? InShared { get; init; }
}

/// <summary>
/// The sieges you start yourself rather than an invasion. Practice: try your defences with nothing at risk; whatever
/// happens, you come out with exactly what you went in with, and it's no win or loss. Endless: wave after wave until you
/// go down or leave in a break; you risk what you carry as in any raid, but nothing's taken from your stash, it doesn't
/// count towards your invasions, and your best is kept.
/// </summary>
[Injectable(InjectionType.Singleton, TypePriority = OnLoadOrder.PostLoad + 53)]
public sealed class SiegePlayModes(ICloner cloner, SPTarkov.Server.Core.Helpers.Profile.ProfileHelper profiles, ISptLogger<SiegePlayModes> logger) : IOnLoad
{
    public const string Practice = "practice", Endless = "endless", Shared = "shared";
    private static SiegePlayModes? instance;
    private readonly ICloner clone = cloner;
    private readonly ISptLogger<SiegePlayModes> log = logger;
    // The mode of each player's own siege, as their game said when they started it.
    private static readonly ConcurrentDictionary<string, string> modes = new();
    // Whose siege of their own is of the shared hideout, not their own (they're inside it as it starts).
    private static readonly ConcurrentDictionary<string, bool> inShared = new();
    // What each player had as a siege started, to put back after a practice.
    private static readonly ConcurrentDictionary<string, (List<Item> Items, BotBaseHealth? Health)> before = new();

    public static void Set(string session, string? mode, bool shared = false)
    {
        // The shared hideout's siege counts only for someone who is inside it.
        modes[session] = mode is Practice or Endless || (mode == Shared && SharedHideout.IsInside(session)) ? mode : "";
        // So does a practice or endless of it.
        inShared[session] = shared && modes[session] is Practice or Endless && SharedHideout.IsInside(session);
        instance?.log.Info($"Hideout Last Stand: {session} starts {(modes[session] == "" ? "the defence" : "a siege of their own: " + modes[session])}{(inShared[session] ? ", in the shared hideout" : "")}.");
    }

    /// <summary>The mode of the siege this player's in: their own, or the one they're helping in (or hosting, for a headless).</summary>
    public static string Of(string session) => modes.TryGetValue(SiegeOwners.Of(SiegeOwners.SiegeOf(session)), out var mode) ? mode : "";

    public static bool IsPractice(string session) => Of(session) == Practice;
    public static bool IsEndless(string session) => Of(session) == Endless;
    /// <summary>A siege of the shared hideout: everyone inside defends it, and what it costs is the shared hideout's, not anyone's stash.</summary>
    public static bool IsShared(string session) => Of(session) == Shared;
    /// <summary>Practice or endless: nothing's taken from the stash, and it doesn't count towards invasions.</summary>
    public static bool OwnSiege(string session) => Of(session) != "";

    /// <summary>A practice or endless of the shared hideout: the player stays inside it for the raid.</summary>
    public static bool OwnInShared(string session) => inShared.TryGetValue(SiegeOwners.Of(SiegeOwners.SiegeOf(session)), out bool yes) && yes && OwnSiege(session) && !IsShared(session);

    /// <summary>A siege of the shared hideout, its invasion or someone's own siege of it: the player's inside it for the raid.</summary>
    public static bool InSharedHideout(string session) => IsShared(session) || OwnInShared(session);

    /// <summary>
    /// Nothing that's the hideout's is spent or damaged: a practice, or a siege of your own in the shared hideout (its
    /// defences, its sentries' rounds and the others' guns aren't yours to lose).
    /// </summary>
    public static bool Spares(string session) => IsPractice(session) || OwnInShared(session);

    /// <summary>A practice whose start was noted: once it's over, the inventory is put back as it was then.</summary>
    public static bool WillPutBack(string session) => IsPractice(session) && before.ContainsKey(session);

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        instance = this;
        var harmony = new Harmony("jrs.hideoutsiege.server.modes");
        var type = typeof(LocationLifecycleService);
        void Patch(string method, string? prefix, string? postfix)
        {
            var target = AccessTools.Method(type, method);
            if (target is null) { log.Warning($"Hideout Last Stand: couldn't find {method}, so practice sieges aren't safe: avoid them."); return; }
            harmony.Patch(target, prefix is null ? null : new HarmonyMethod(typeof(SiegePlayModes), prefix), postfix is null ? null : new HarmonyMethod(typeof(SiegePlayModes), postfix));
        }
        Patch("StartLocalRaidAsync", nameof(RaidStarting), null);
        Patch("HandleInsuredItemLostEvent", nameof(InsuranceLost), null);
        Patch("HandlePostRaidPmc", null, nameof(AfterPmcRaid));
        return Task.CompletedTask;
    }

    // Every siege, whatever its mode: a friend's game only says whose siege it's in once they're in it.
    private static void RaidStarting(MongoId sessionId, StartLocalRaidRequestData request)
    {
        if (instance is null || !string.Equals(request?.Location, SiegeIds.LocationId, StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            var pmc = instance.Pmc(sessionId);
            if (pmc?.Inventory?.Items is null) return;
            before[sessionId.ToString()] = (instance.clone.Clone(pmc.Inventory.Items)!, instance.clone.Clone(pmc.Health));
        }
        catch (Exception e) { instance.log.Warning("Hideout Last Stand: couldn't note what you went into the siege with: " + e.Message); }
    }

    private PmcData? Pmc(MongoId session) => profiles.GetPmcProfile(session);

    // Nothing's lost in a practice, so nothing's insured as lost.
    private static bool InsuranceLost(MongoId sessionId, string locationName) =>
        !(string.Equals(locationName, SiegeIds.LocationId, StringComparison.OrdinalIgnoreCase) && IsPractice(sessionId.ToString()));

    private static void AfterPmcRaid(MongoId sessionId, SptProfile fullServerProfile, string locationName)
    {
        if (!string.Equals(locationName, SiegeIds.LocationId, StringComparison.OrdinalIgnoreCase)) return;
        string id = sessionId.ToString();
        if (!before.TryRemove(id, out var had) || !IsPractice(id)) return;
        var pmc = fullServerProfile.CharacterData?.PmcData;
        if (pmc?.Inventory is null) return;
        pmc.Inventory.Items = had.Items;
        if (had.Health is not null) pmc.Health = had.Health;
        instance?.log.Info($"Hideout Last Stand: practice over: {id} has what they went in with ({had.Items.Count} things), and their health as it was.");
    }
}
