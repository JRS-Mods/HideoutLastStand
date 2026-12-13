using System.Collections.Concurrent;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Generators.Bot;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Bots;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Cloners;
using ItemHelper = SPTarkov.Server.Core.Helpers.Items.ItemHelper;

namespace HideoutSiege.Server;

/// <summary>A gun they took from you, with everything on it, kept by them until one of them brings it back.</summary>
public sealed class SiegeStolenGun
{
    public string Name { get; set; } = "";
    public List<Item> Items { get; set; } = [];
}

/// <summary>The attackers a siege will send, by role and difficulty, as its game says on the loading screen.</summary>
public record SiegeExpectData : IRequestData
{
    public List<SiegeExpectedBot>? Attackers { get; init; }
    /// <summary>Whether this siege brings gas (Manimal's CS Gas): only then do its attackers come with gas and masks.</summary>
    public bool Gas { get; init; }
    /// <summary>Whether this siege cuts the ventilation: its attackers come with smoke grenades.</summary>
    public bool Smoke { get; init; }
}

public record SiegeExpectedBot
{
    public string? Role { get; init; }
    public string? Difficulty { get; init; }
}

[Injectable]
public sealed class SiegeStolenRouter(JsonUtil json) : StaticRouter(json,
[
    new RouteAction<SiegeExpectData>(SiegeIds.RouteStolenExpect, (_, data, session, _, _) =>
    {
        SiegeStolen.Expect(session.ToString(), data.Attackers, data.Gas, data.Smoke);
        return new ValueTask<string>("{}");
    }),
]);

/// <summary>
/// What they take, they keep: the guns among it go back with them, and in a later siege one of the attackers comes with
/// one of them slung on his back. Kill him, and it's yours again to take off his body.
/// </summary>
[Injectable(InjectionType.Singleton, TypePriority = OnLoadOrder.PostLoad + 54)]
public sealed class SiegeStolen(ICloner cloner, ItemHelper itemHelper, SPTarkov.Server.Core.Helpers.Items.PresetHelper presetHelper, SiegeStore store, ISptLogger<SiegeStolen> logger) : IOnLoad
{
    private static SiegeStolen? instance;
    private readonly ICloner clone = cloner;
    private readonly ItemHelper items = itemHelper;
    private readonly SPTarkov.Server.Core.Helpers.Items.PresetHelper presets = presetHelper;
    private readonly SiegeStore siegeStore = store;
    // Players in a siege now, and whether one of theirs has been handed back to an attacker yet this siege.
    private static readonly ConcurrentDictionary<string, bool> inSiege = new();
    // The attackers each siege will send (role, lower case, to the difficulties it comes in), as its game said.
    private static readonly ConcurrentDictionary<string, Dictionary<string, HashSet<string>>> expected = new();
    // The sieges that bring gas, as their games said.
    private static readonly ConcurrentDictionary<string, bool> gassing = new();
    // And those that bring smoke.
    private static readonly ConcurrentDictionary<string, bool> smoking = new();
    // The id of a stolen gun on an attacker starts with this, so the game can tell which attacker has it.
    public const string Prefix = SiegeIds.StolenPrefix;
    private const int MostKept = 5;

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        instance = this;
        var harmony = new Harmony("jrs.hideoutsiege.server.stolen");
        var generate = AccessTools.Method(typeof(BotGenerator), nameof(BotGenerator.PrepareAndGenerateBot));
        if (generate is null) { logger.Warning("Hideout Last Stand: couldn't find where bots are made, so stolen guns never come back."); return Task.CompletedTask; }
        harmony.Patch(generate, postfix: new HarmonyMethod(typeof(SiegeStolen), nameof(Made)));
        var start = AccessTools.Method(typeof(SPTarkov.Server.Core.Services.InRaid.LocationLifecycleService), "StartLocalRaidAsync");
        if (start is not null) harmony.Patch(start, prefix: new HarmonyMethod(typeof(SiegeStolen), nameof(RaidStarting)));
        var end = AccessTools.Method(typeof(SPTarkov.Server.Core.Services.InRaid.LocationLifecycleService), "HandlePostRaidPmc");
        if (end is not null) harmony.Patch(end, postfix: new HarmonyMethod(typeof(SiegeStolen), nameof(RaidOver)));
        return Task.CompletedTask;
    }

    private static void RaidStarting(MongoId sessionId, SPTarkov.Server.Core.Models.Eft.Match.StartLocalRaidRequestData request)
    {
        string session = sessionId.ToString();
        // Who the siege sends is said after this, on its loading screen: none from the one before.
        expected.TryRemove(session, out _);
        gassing.TryRemove(session, out _);
        smoking.TryRemove(session, out _);
        if (string.Equals(request?.Location, SiegeIds.LocationId, StringComparison.OrdinalIgnoreCase)) inSiege[session] = false;
        else inSiege.TryRemove(session, out _);
    }

    /// <summary>Whether this player's raid now (begun, not yet ended) is a siege.</summary>
    public static bool InSiegeRaid(string session) => inSiege.ContainsKey(session);

    private static void RaidOver(MongoId sessionId)
    {
        inSiege.TryRemove(sessionId.ToString(), out _);
        expected.TryRemove(sessionId.ToString(), out _);
        gassing.TryRemove(sessionId.ToString(), out _);
        smoking.TryRemove(sessionId.ToString(), out _);
    }

    /// <summary>The siege's game says who it will send: a stolen gun goes to one of those.</summary>
    public static void Expect(string session, List<SiegeExpectedBot>? attackers, bool gas = false, bool smoke = false)
    {
        if (gas) gassing[session] = true; else gassing.TryRemove(session, out _);
        if (smoke) smoking[session] = true; else smoking.TryRemove(session, out _);
        var roles = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var bot in attackers ?? [])
        {
            if (string.IsNullOrEmpty(bot.Role)) continue;
            if (!roles.TryGetValue(bot.Role, out var difficulties)) roles[bot.Role] = difficulties = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(bot.Difficulty)) difficulties.Add(bot.Difficulty);
        }
        expected[session] = roles;
        instance?.Log($"Hideout Last Stand: {session}'s siege will send {string.Join(", ", roles.Select(r => r.Key + " (" + string.Join("/", r.Value) + ")"))}.");
    }

    // One of the bots the siege will send: its role, and its difficulty if both sides say one.
    private static bool Expected(string session, BotGenerationDetails details)
    {
        if (!expected.TryGetValue(session, out var roles) || string.IsNullOrEmpty(details.Role) || !roles.TryGetValue(details.Role, out var difficulties)) return false;
        return difficulties.Count == 0 || string.IsNullOrEmpty(details.BotDifficulty) || difficulties.Contains(details.BotDifficulty);
    }

    private void Log(string line) => logger.Info(line);
    private void Warn(string line) => logger.Warning(line);

    /// <summary>The guns among what they're taking: kept, with whatever's on them.</summary>
    public void Keep(string owner, PmcData pmc, IEnumerable<SiegeLoot.Candidate> taken)
    {
        var all = pmc.Inventory?.Items;
        if (all is null) return;
        var guns = new List<SiegeStolenGun>();
        foreach (var c in taken)
        {
            if (!items.IsOfBaseclass(c.Item.Template, BaseClasses.WEAPON)) continue;
            var tree = all.Where(i => c.Ids.Contains(i.Id.ToString())).ToList();
            guns.Add(new SiegeStolenGun { Name = items.GetItemName(c.Item.Template), Items = clone.Clone(tree)! });
        }
        if (guns.Count > 0) siegeStore.AddStolen(owner, guns, MostKept);
    }

    /// <summary>For a Decline: the items were taken out by the game already, so what they were comes from before.</summary>
    public void KeepTrees(string owner, List<SiegeLoot.Candidate> taken, List<Item>? trees)
    {
        if (trees is null) return;
        var guns = taken.Where(c => items.IsOfBaseclass(c.Item.Template, BaseClasses.WEAPON))
            .Select(c => new SiegeStolenGun { Name = items.GetItemName(c.Item.Template), Items = clone.Clone(trees.Where(i => c.Ids.Contains(i.Id.ToString())).ToList())! })
            .Where(g => g.Items.Count > 0).ToList();
        if (guns.Count > 0) siegeStore.AddStolen(owner, guns, MostKept);
    }

    // In a siege, the first attacker made (not a boss) comes with one of your stolen guns on his back.
    private static void Made(MongoId sessionId, BotGenerationDetails botGenerationDetails, BotBase __result)
    {
        if (instance is null || __result?.Inventory?.Items is null) return;
        string owner = SiegeOwners.Of(SiegeOwners.SiegeOf(sessionId.ToString()));
        bool siege = string.Equals(botGenerationDetails.Location, SiegeIds.LocationId, StringComparison.OrdinalIgnoreCase) || inSiege.ContainsKey(sessionId.ToString());
        if (!siege) return;
        // Practice changes what's lost, not how they fight: their kit (smoke, flashbangs, meds, gas) comes all the same; a
        // practice siege's attackers threw no smoke at all (2026-12-13). The building materials only in a real one.
        bool practice = SiegePlayModes.IsPractice(owner);
        string role = botGenerationDetails.Role ?? "";
        if (role.StartsWith("boss", StringComparison.OrdinalIgnoreCase) || role.StartsWith("follower", StringComparison.OrdinalIgnoreCase)) return;
        // The map's own snipers (and the like) are made for a siege too, and never come in: a gun given one was never seen.
        if (role.Equals("marksman", StringComparison.OrdinalIgnoreCase) || role.StartsWith("sectant", StringComparison.OrdinalIgnoreCase)
            || role.StartsWith("infected", StringComparison.OrdinalIgnoreCase) || role.StartsWith("shooterBTR", StringComparison.OrdinalIgnoreCase)) return;
        try { if (!practice) instance.Materials(__result); }
        catch (Exception e) { instance.Warn("Hideout Last Stand: couldn't give a bot building materials: " + e.Message); }
        // Manimal's CS Gas installed: they bring gas, and masks to come in through it.
        try { if (gassing.ContainsKey(sessionId.ToString()) && SiegeGas.Installed(instance.items)) { SiegeGas.Equip(instance.items, instance.presets, instance.dice, __result, role); instance.Log("Hideout Last Stand: gas kit for a " + SiegeGas.Said + "."); } }
        catch (Exception e) { instance.Warn("Hideout Last Stand: couldn't give a bot gas: " + e.Message); }
        // The ventilation cut: they bring smoke (after the gas, which would turn it to gas).
        try { if (smoking.ContainsKey(sessionId.ToString())) { SiegeSmokeKit.Equip(instance.items, instance.dice, __result, role); instance.Log("Hideout Last Stand: smoke for a " + SiegeSmokeKit.Said + "."); } }
        catch (Exception e) { instance.Warn("Hideout Last Stand: couldn't give a bot smoke: " + e.Message); }
        // Meds for scavs, flashbangs for clearing rooms, a smoke for the way in (after the gas and the vents' smoke).
        try { SiegeBotKit.Equip(instance.items, instance.dice, __result, role); instance.Log("Hideout Last Stand: kit for a " + SiegeBotKit.Said + "."); }
        catch (Exception e) { instance.Warn("Hideout Last Stand: couldn't give a bot its kit: " + e.Message); }
        // Only to one the siege will send, once its game has said who that is: the game's own spare bots are made in the same
        // batch (the location's marksmen and scavs first), and a gun given to one of them was never seen.
        if (practice || !Expected(sessionId.ToString(), botGenerationDetails)) return;
        // Claimed before it's given: bots made at once could each take a gun otherwise.
        if (!inSiege.TryUpdate(sessionId.ToString(), true, false)) return;
        try { instance.Give(owner, sessionId.ToString(), __result); }
        catch (Exception e) { instance.Warn("Hideout Last Stand: couldn't give back a stolen gun: " + e.Message); }
    }

    // Building materials, for rebuilding your defences between waves: a third of them have one in a pocket.
    private static readonly string[] Building = { "590c31c586f774245e3141b2", "57347c5b245977448d35f6e1", "59e35ef086f7741777737012", "5734795124597738002c6176" };
    // Bots are made in parallel: one shared Random used from several threads at once breaks.
    private readonly Random dice = Random.Shared;

    private void Materials(BotBase bot)
    {
        if (dice.NextDouble() > .33) return;
        var inv = bot.Inventory?.Items;
        string? equipment = bot.Inventory?.Equipment?.ToString();
        var pockets = inv?.FirstOrDefault(i => i.ParentId == equipment && i.SlotId == "Pockets");
        if (inv is null || pockets is null) return;
        string pocketsId = pockets.Id.ToString();
        string? free = new[] { "pocket1", "pocket2", "pocket3", "pocket4" }.FirstOrDefault(slot => !inv.Any(i => i.ParentId == pocketsId && i.SlotId == slot));
        if (free is null) return;
        inv.Add(new Item { Id = new MongoId(), Template = new MongoId(Building[dice.Next(Building.Length)]), ParentId = pocketsId, SlotId = free });
    }

    private void Give(string owner, string session, BotBase bot)
    {
        var gun = siegeStore.TakeStolen(owner);
        if (gun is null || gun.Items.Count == 0) return;
        inSiege[session] = true;
        var equipment = bot.Inventory!.Equipment?.ToString();
        if (equipment is null) return;
        var inv = bot.Inventory.Items!;
        // What's on his back now makes room.
        var slung = inv.FirstOrDefault(i => i.ParentId == equipment && i.SlotId == "SecondPrimaryWeapon");
        if (slung is not null)
        {
            var gone = new HashSet<string> { slung.Id.ToString() };
            bool more = true;
            while (more) { more = false; foreach (var i in inv) if (i.ParentId is not null && gone.Contains(i.ParentId) && gone.Add(i.Id.ToString())) more = true; }
            inv.RemoveAll(i => gone.Contains(i.Id.ToString()));
        }
        // New ids throughout, the gun's own marked as stolen.
        var ids = new Dictionary<string, string>();
        var random = new Random();
        string Fresh(bool root) => (root ? Prefix : "") + string.Concat(Enumerable.Range(0, root ? 16 : 24).Select(_ => "0123456789abcdef"[random.Next(16)]));
        var rootItem = gun.Items.FirstOrDefault(i => !gun.Items.Any(o => o.Id.ToString() == i.ParentId)) ?? gun.Items[0];
        foreach (var i in gun.Items) ids[i.Id.ToString()] = Fresh(i == rootItem);
        foreach (var i in gun.Items)
        {
            var copy = clone.Clone(i)!;
            copy.Id = new MongoId(ids[i.Id.ToString()]);
            if (i == rootItem) { copy.ParentId = equipment; copy.SlotId = "SecondPrimaryWeapon"; copy.Location = null; }
            else if (i.ParentId is not null && ids.TryGetValue(i.ParentId, out var parent)) copy.ParentId = parent;
            inv.Add(copy);
        }
        logger.Info($"Hideout Last Stand: a {bot.Info?.Settings?.Role} ({bot.Info?.Settings?.BotDifficulty}) has your {gun.Name} on his back.");
    }
}
