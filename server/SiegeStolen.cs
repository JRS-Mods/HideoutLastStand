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
using SPTarkov.Server.Core.Utils.Cloners;
using ItemHelper = SPTarkov.Server.Core.Helpers.Items.ItemHelper;

namespace HideoutSiege.Server;

/// <summary>A gun they took from you, with everything on it, kept by them until one of them brings it back.</summary>
public sealed class SiegeStolenGun
{
    public string Name { get; set; } = "";
    public List<Item> Items { get; set; } = [];
}

/// <summary>
/// What they take, they keep: the guns among it go back with them, and in a later siege one of the attackers comes with
/// one of them slung on his back. Kill him, and it's yours again to take off his body.
/// </summary>
[Injectable(InjectionType.Singleton, TypePriority = OnLoadOrder.PostLoad + 54)]
public sealed class SiegeStolen(ICloner cloner, ItemHelper itemHelper, SiegeStore store, ISptLogger<SiegeStolen> logger) : IOnLoad
{
    private static SiegeStolen? instance;
    private readonly ICloner clone = cloner;
    private readonly ItemHelper items = itemHelper;
    private readonly SiegeStore siegeStore = store;
    private readonly ISptLogger<SiegeStolen> log = logger;
    // Players in a siege now, and whether one of theirs has been handed back to an attacker yet this siege.
    private static readonly ConcurrentDictionary<string, bool> inSiege = new();
    // The id of a stolen gun on an attacker starts with this, so the game can tell which attacker has it.
    public const string Prefix = "5151e9e2";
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
        if (string.Equals(request?.Location, SiegeIds.LocationId, StringComparison.OrdinalIgnoreCase)) inSiege[sessionId.ToString()] = false;
        else inSiege.TryRemove(sessionId.ToString(), out _);
    }

    private static void RaidOver(MongoId sessionId) => inSiege.TryRemove(sessionId.ToString(), out _);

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
        if (!siege || SiegePlayModes.IsPractice(owner)) return;
        string role = botGenerationDetails.Role ?? "";
        if (role.StartsWith("boss", StringComparison.OrdinalIgnoreCase) || role.StartsWith("follower", StringComparison.OrdinalIgnoreCase)) return;
        try { instance.Materials(__result); }
        catch (Exception e) { instance.log.Warning("Hideout Last Stand: couldn't give a bot building materials: " + e.Message); }
        if (!inSiege.TryGetValue(sessionId.ToString(), out bool given) || given) return;
        try { instance.Give(owner, sessionId.ToString(), __result); }
        catch (Exception e) { instance.log.Warning("Hideout Last Stand: couldn't give back a stolen gun: " + e.Message); }
    }

    // Building materials, for rebuilding your defences between waves: a third of them have one in a pocket.
    private static readonly string[] Building = { "590c31c586f774245e3141b2", "57347c5b245977448d35f6e1", "59e35ef086f7741777737012", "5734795124597738002c6176" };
    private readonly Random dice = new();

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
        log.Info($"Hideout Last Stand: a {bot.Info?.Settings?.Role} has your {gun.Name} on his back.");
    }
}
