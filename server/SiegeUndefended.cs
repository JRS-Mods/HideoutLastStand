using System.Collections.Concurrent;
using HarmonyLib;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Services.InRaid;
using ItemHelper = SPTarkov.Server.Core.Helpers.Items.ItemHelper;

namespace HideoutSiege.Server;

/// <summary>What they can carry off: the stash, the weapon racks and the mannequins.</summary>
public static class SiegeLoot
{
    private const string WeaponRack = "24", SecondRack = "25", GearStands = "26";

    public sealed record Candidate(Item Item, double Worth, HashSet<string> Ids);

    /// <summary>
    /// Everything they could take, most valuable first, each with whatever's fitted to it: in the stash, on the weapon racks
    /// and on the mannequins, money included. Not a case with things in it, and nothing in blacklist.json (nor anything with
    /// something listed fitted to it).
    /// </summary>
    public static List<Candidate> Candidates(PmcData pmc, ItemHelper itemHelper, HandbookHelper handbook)
    {
        var items = pmc.Inventory?.Items;
        if (items is null) return [];
        string stash = pmc.Inventory!.Stash?.ToString() ?? "";
        var children = items.Where(i => i.ParentId is not null).ToLookup(i => i.ParentId!);
        var byId = new Dictionary<string, Item>();
        foreach (var item in items) byId[item.Id.ToString()] = item;
        var displayed = new HashSet<string>();
        var areas = pmc.Inventory.HideoutAreaStashes;
        if (areas is not null)
        {
            foreach (string rack in new[] { WeaponRack, SecondRack })
                if (areas.TryGetValue(rack, out var id))
                    displayed.UnionWith(children[id.ToString()].Select(i => i.Id.ToString()));
            if (areas.TryGetValue(GearStands, out var stands))
                foreach (var stand in children[stands.ToString()])
                    displayed.UnionWith(children[stand.Id.ToString()].Select(i => i.Id.ToString()));
        }
        bool InStash(Item item)
        {
            for (int depth = 0; depth < 12 && item.ParentId is not null; depth++)
            {
                if (item.ParentId == stash) return true;
                if (!byId.TryGetValue(item.ParentId, out var up)) return false;
                item = up;
            }
            return false;
        }
        IEnumerable<Item> Fitted(Item item) => children[item.Id.ToString()].SelectMany(c => new[] { c }.Concat(Fitted(c)));
        double Value(Item item) => handbook.GetTemplatePrice(item.Template) * (item.Upd?.StackObjectsCount ?? 1) + Fitted(item).Sum(c => handbook.GetTemplatePrice(c.Template));
        var listed = SiegeBlacklist.Current(itemHelper);

        return items
            .Where(i => (i.Location?.Value is not null && InStash(i)) || displayed.Contains(i.Id.ToString()))
            .Where(i => !children[i.Id.ToString()].Any(c => c.Location?.Value is not null))
            .Where(i => !listed(i.Template) && !Fitted(i).Any(c => listed(c.Template)))
            .Select(i => new Candidate(i, Value(i), new HashSet<string>(new[] { i.Id.ToString() }.Concat(Fitted(i).Select(c => c.Id.ToString())))))
            .Where(c => c.Worth > 0)
            .OrderByDescending(c => c.Worth)
            .ToList();
    }

    /// <summary>Takes them out of the profile, with what's fitted to them.</summary>
    public static void Remove(PmcData pmc, IEnumerable<Candidate> picked)
    {
        var gone = new HashSet<string>(picked.SelectMany(p => p.Ids));
        pmc.Inventory?.Items?.RemoveAll(i => gone.Contains(i.Id.ToString()));
    }
}

/// <summary>
/// A hideout nobody defends. Turn the defence down (Decline on the alert), or be out on a raid when the countdown runs out,
/// and they walk in and help themselves: a share of what your stash, racks and mannequins are worth, most valuable first.
/// Nobody's hurt and nothing's wrecked. A better Security station keeps more of it safe.
/// </summary>
[Injectable(InjectionType.Singleton, TypePriority = OnLoadOrder.PostLoad + 52)]
public sealed class SiegeUndefended(ItemHelper itemHelper, HandbookHelper handbook, MailSendService mail, ProfileHelper profiles, SiegeStore store, SiegeStolen stolen, ISptLogger<SiegeUndefended> logger) : IOnLoad
{
    private static SiegeUndefended? instance;
    // When each player's raid started: if the invasion came after that, it came while they were out.
    private static readonly ConcurrentDictionary<string, long> raidStarted = new();
    // What a Decline offered, by player: their game takes these out, then says which it managed.
    private readonly ConcurrentDictionary<string, List<SiegeLoot.Candidate>> offered = new();
    private readonly ConcurrentDictionary<string, List<Item>> offeredTrees = new();
    // Never more than this many things, however little each is worth.
    private const int MostThings = 15;

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private static readonly bool Vagabond = AccessTools.TypeByName("Vagabond.Server.VagabondLoader") != null;

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        instance = this;
        var harmony = new Harmony("jrs.hideoutsiege.server.undefended");
        var type = typeof(LocationLifecycleService);
        void Patch(string method, string? prefix, string? postfix)
        {
            var target = AccessTools.Method(type, method);
            if (target is null) { logger.Warning($"Hideout Last Stand: couldn't find {method}, so an invasion during a raid costs nothing."); return; }
            harmony.Patch(target, prefix is null ? null : new HarmonyMethod(typeof(SiegeUndefended), prefix), postfix is null ? null : new HarmonyMethod(typeof(SiegeUndefended), postfix));
        }
        Patch("StartLocalRaidAsync", nameof(RaidStarting), null);
        Patch("HandlePostRaidPmc", null, nameof(AfterPmcRaid));
        Patch("HandlePostRaidPlayerScavAsync", nameof(BeforeScavRaidSettled), null);
        return Task.CompletedTask;
    }

    private static void RaidStarting(MongoId sessionId) => raidStarted[sessionId.ToString()] = Now;

    private static void AfterPmcRaid(MongoId sessionId, SptProfile fullServerProfile, string locationName)
    {
        if (string.Equals(locationName, SiegeIds.LocationId, StringComparison.OrdinalIgnoreCase)) return;
        instance?.RaidOver(sessionId, fullServerProfile.CharacterData?.PmcData);
    }

    // A scav run: the PMC's stash is the server's own, saved as the run's settled.
    private static void BeforeScavRaidSettled(MongoId sessionId, PmcData pmcProfile) => instance?.RaidOver(sessionId, pmcProfile);

    private void RaidOver(MongoId session, PmcData? pmc)
    {
        string id = session.ToString();
        if (!raidStarted.TryRemove(id, out long started) || SiegeOwners.IsHeadless(id) || pmc is null) return;
        try
        {
            // With Vagabond you can only defend from home, so a raid while they're in is one you left it to them.
            if (!store.CameWhileAway(id, started, Vagabond)) return;
            var taken = Pick(pmc, SiegeKinds.Away, session.ToString());
            stolen.Keep(id, pmc, taken);
            SiegeLoot.Remove(pmc, taken);
            Settle(session, pmc, taken, SiegeKinds.Away);
        }
        catch (Exception e) { logger.Warning("Hideout Last Stand: couldn't settle an invasion while you were out: " + e); }
    }

    /// <summary>How much of what it's all worth they take: the setting, less a quarter of it for each Security level.</summary>
    public static double Share(double percent, int security) => Math.Clamp(percent, 0, 100) / 100.0 * (1 - .25 * Math.Clamp(security, 0, 3));

    private static int Level(PmcData pmc, HideoutAreas area) => pmc.Hideout?.Areas?.FirstOrDefault(a => a.Type == area)?.Level ?? 0;

    // The most valuable things that fit within their share, best first; something too valuable to fit is left.
    // Out on a raid with your shutters built and set to come down (from the tablet): they take half as much.
    private double ShareFor(PmcData pmc, string kind, string id)
    {
        double share = Share(store.UndefendedPercent, Level(pmc, HideoutAreas.Security));
        if (kind == SiegeKinds.Away && store.ShuttersDown(id) && SiegeProjects.Has(pmc, "6a5e6e1e00000000000e0007")) share *= .5;
        return share;
    }

    private List<SiegeLoot.Candidate> Pick(PmcData pmc, string kind, string id)
    {
        var all = SiegeLoot.Candidates(pmc, itemHelper, handbook);
        double budget = all.Sum(c => c.Worth) * ShareFor(pmc, kind, id), spent = 0;
        var picked = new List<SiegeLoot.Candidate>();
        var ids = new HashSet<string>();
        foreach (var c in all)
        {
            if (picked.Count >= MostThings) break;
            // Part of one already taken (the rounds in a loaded gun), or holding one: taken once, not twice.
            if (spent + c.Worth > budget || c.Ids.Overlaps(ids)) continue;
            picked.Add(c);
            ids.UnionWith(c.Ids);
            spent += c.Worth;
        }
        return picked;
    }

    private void Settle(MongoId session, PmcData pmc, List<SiegeLoot.Candidate> taken, string kind)
    {
        int security = Level(pmc, HideoutAreas.Security);
        double share = ShareFor(pmc, kind, session.ToString());
        var report = new SiegeDefeatReport
        {
            Kind = kind, Share = share, Security = security, MostTaken = MostThings,
            Taken = taken.Select(t => new SiegeTaken { Name = SiegeLang.Item(session.ToString(), t.Item.Template, itemHelper.GetItemName(t.Item.Template)), Worth = Math.Round(t.Worth) }).ToList(),
        };
        store.Undefended(session.ToString(), report);
        string id = session.ToString();
        string what = taken.Count == 0 ? SiegeLang.T(id, "mail.nothingWorth") : string.Join(", ", report.Taken.Select(t => t.Name));
        string how = SiegeLang.T(id, kind == SiegeKinds.Declined ? "mail.letIn" : "mail.away");
        mail.SendDirectNpcMessageToPlayer(session, "54cb50c76803fa8b248b4571", MessageType.MessageWithItems,
            SiegeLang.T(id, "mail.undefended", how, what), new List<Item>(), 604800);
        logger.Info($"Hideout Last Stand: hideout {(kind == SiegeKinds.Declined ? "given up" : "raided while away")}, {share:P0} of it at Security {security}: {what}.");
    }

    /// <summary>Decline, step one: what they'll take, for the player's game to take out of the stash.</summary>
    public object Offer(string session)
    {
        if (!store.IsInvaded(session)) return new { Ids = Array.Empty<string>(), Invaded = false };
        var pmc = profiles.GetPmcProfile(new MongoId(session));
        if (pmc is null) return new { Ids = Array.Empty<string>(), Invaded = false };
        var picked = Pick(pmc, SiegeKinds.Declined, session);
        offered[session] = picked;
        // What each is, with what's on it, for keeping the guns once they're gone.
        offeredTrees[session] = pmc.Inventory!.Items!.Where(i => picked.Any(p => p.Ids.Contains(i.Id.ToString()))).ToList();
        return new { Ids = picked.Select(p => p.Item.Id.ToString()).ToList(), Invaded = true };
    }

    /// <summary>Decline, step two: the game's taken these out. That's what was taken, and the invasion's over.</summary>
    public void Taken(string session, List<string>? removed)
    {
        if (!offered.TryRemove(session, out var picked) || !store.IsInvaded(session)) return;
        var gone = new HashSet<string>(removed ?? []);
        var pmc = profiles.GetPmcProfile(new MongoId(session));
        if (pmc is null) return;
        var taken = picked.Where(p => gone.Contains(p.Item.Id.ToString())).ToList();
        // The game's taken them out of the stash already: what they were is in what was offered.
        stolen.KeepTrees(session, taken, offeredTrees.TryRemove(session, out var trees) ? trees : null);
        Settle(new MongoId(session), pmc, taken, SiegeKinds.Declined);
    }
}

public static class SiegeKinds
{
    // A lost siege has no kind: it's the one with the fight.
    public const string Declined = "declined", Away = "away";
}

public record SiegeDeclineData : IRequestData
{
    // What the player's game managed to take out of the stash.
    public List<string>? Removed { get; init; }
}
