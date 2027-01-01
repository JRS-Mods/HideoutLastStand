using System.Text.Json;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Routers;
using SPTarkov.Server.Core.Services.Modding.Custom;
using SPTarkov.Server.Core.Utils;

namespace HideoutSiege.Server;

/// <summary>One kind of round and how many of it there are.</summary>
public sealed class SiegeSentryRounds
{
    public string Template { get; set; } = "";
    public int Count { get; set; }
}

/// <summary>One sentry item in the stash, and the rounds in its grid.</summary>
public sealed class SiegeSentryLoaded
{
    public string Id { get; set; } = "";
    public List<SiegeSentryRounds> Rounds { get; set; } = [];
}

public record SiegeSentryUse
{
    public string Id { get; init; } = "";
    // Whose case it is (the player who put the sentry down); empty is the hideout owner's.
    public string? Placer { get; init; }
    public List<SiegeSentryRounds>? Used { get; init; }
}

/// <summary>A siege asking what's in the sentries: with the decoration ids of the ones placed, so each gets its placer's case.</summary>
public record SiegeSentryAskData : IRequestData
{
    public List<string>? Decor { get; init; }
}

/// <summary>A game says a sentry was put down in the hideout it's in, and that some are gone.</summary>
public record SiegeSentryPlacedData : IRequestData
{
    public string? Id { get; init; }
    public List<string>? Gone { get; init; }
}

public record SiegeSentryUsedData : IRequestData
{
    public List<SiegeSentryUse>? Guns { get; init; }
}

/// <summary>
/// The automated sentry: an NSV Utes you buy from Prapor at loyalty level 2. As an item it's a small case with room for one
/// big 7.62x54R box (a PK 100-round box or a PKTM 250-round belt, which traders and the flea sell) and nothing else; in the
/// siege each one placed in the hideout fires the rounds in its box, top first, and what it fired comes out of the box
/// afterwards. It's the Magazine case underneath, so it looks like one in the stash.
/// </summary>
[Injectable(InjectionType.Singleton, TypePriority = OnLoadOrder.Preload + 61)]
public sealed class SiegeSentryItem(CustomItemService items, TemplateTable templates, TradersTable traders, LocaleTable locales, ProfileHelper profiles, SiegeStore store, ISptLogger<SiegeSentryItem> logger) : IOnLoad
{
    private const string MagazineCase = "5c127c4486f7745625356c13", SimpleContainer = "5795f317245977243854e041", Containers = "5b5f6fa186f77409407a7eb7",
        Prapor = "54cb50c76803fa8b248b4571", Roubles = "5449016a4bdc2d6f028b456f", Caliber = "Caliber762x54R";
    // A box is a magazine of that calibre holding at least this many: the PK box (100) and the PKTM belt (250), and other mods'.
    // The grid stays three across and two down, as it was when it held loose rounds, so a case with some still in it loads.
    private const int Price = 150000, LoyaltyLevel = 2, Rows = 2, Columns = 3, BoxAtLeast = 100;

    public static SiegeSentryItem? Instance { get; private set; }

    // The rounds it can fire, and the boxes that go in its case.
    private readonly HashSet<string> ammo = [], boxes = [];
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> lastFired = new();

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        Instance = this;
        try
        {
            // Every round of the right calibre the game has, and every big box for them, found now so other mods' are in too.
            foreach (var template in templates.Items.Values)
                if (template.Parent == BaseClasses.AMMO && template.Properties?.Caliber == Caliber) ammo.Add(template.Id.ToString());
            var fits = new HashSet<MongoId>();
            foreach (var template in templates.Items.Values)
            {
                if (template.Parent != BaseClasses.MAGAZINE || template.Properties?.Cartridges?.FirstOrDefault() is not { } feed) continue;
                if ((feed.MaxCount ?? 0) < BoxAtLeast) continue;
                if (feed.Properties?.Filters?.FirstOrDefault()?.Filter is not { } takes || !takes.Any(t => ammo.Contains(t.ToString()))) continue;
                fits.Add(template.Id);
                boxes.Add(template.Id.ToString());
            }
            var words = new Dictionary<string, LocaleDetails>();
            foreach (string language in locales.Global.Keys.Append("en").Distinct(StringComparer.OrdinalIgnoreCase))
                words[language] = new LocaleDetails
                {
                    Name = SiegeLang.In(language, "sentry.name"), ShortName = SiegeLang.In(language, "sentry.shortName"),
                    Description = SiegeLang.In(language, "sentry.description"),
                };
            var made = items.CreateItemFromClone(new NewItemFromCloneDetails
            {
                ItemTplToClone = new MongoId(MagazineCase), ParentId = new MongoId(SimpleContainer), NewId = new MongoId(SiegeIds.SentryTemplate),
                NewItemName = "item_container_hideoutsiege_sentry", HandbookParentId = Containers, HandbookPriceRoubles = Price,
                AddToFleaPriceDb = false, AddToWeaponShelf = false, Locales = words,
            });
            if (made.Success != true) { logger.Warning("Hideout Last Stand: couldn't add the automated sentry: " + string.Join("; ", made.Errors ?? [])); return Task.CompletedTask; }
            if (templates.Items.TryGetValue(new MongoId(SiegeIds.SentryTemplate), out var ours) && ours.Properties is { } own)
            {
                own.CanSellOnRagfair = false;
                // One grid, three cells across and two down, for a 7.62x54R box and nothing else: one box fits.
                if (own.Grids?.FirstOrDefault() is { Properties: { } grid })
                {
                    grid.CellsH = Columns;
                    grid.CellsV = Rows;
                    grid.Filters = [new GridFilter { Filter = fits, ExcludedFilter = [] }];
                }
                else logger.Warning("Hideout Last Stand: the automated sentry's case has no grid to fill.");
            }
            logger.Info($"Hideout Last Stand: the automated sentry is in the game ({boxes.Count} kinds of 7.62x54R box fit it, {ammo.Count} kinds of round).");
            Sell();
        }
        catch (Exception e) { logger.Warning("Hideout Last Stand: couldn't add the automated sentry: " + e.Message); }
        return Task.CompletedTask;
    }

    // On Prapor's shelf at loyalty level 2, as many as you like.
    private void Sell()
    {
        if (!traders.TryGetValue(new MongoId(Prapor), out var prapor) || prapor.Assort is not { } assort) { logger.Warning("Hideout Last Stand: Prapor has no assort to put the automated sentry in."); return; }
        var offer = new MongoId(SiegeIds.SentryOffer);
        if (assort.Items.Any(i => i.Id == offer)) return;
        assort.Items.Add(new Item
        {
            Id = offer, Template = new MongoId(SiegeIds.SentryTemplate), ParentId = "hideout", SlotId = "hideout",
            Upd = new Upd { UnlimitedCount = true, StackObjectsCount = 9999999 },
        });
        assort.BarterScheme[offer] = [[new BarterScheme { Template = new MongoId(Roubles), Count = Price }]];
        assort.LoyalLevelItems[offer] = LoyaltyLevel;
        logger.Info($"Hideout Last Stand: Prapor sells the automated sentry for {Price} roubles at loyalty level {LoyaltyLevel}.");
    }

    // The sentries in this profile's stash, in the order the profile has them.
    private static List<Item> InStash(PmcData pmc)
    {
        var all = pmc.Inventory?.Items;
        if (all is null) return [];
        string stash = pmc.Inventory!.Stash?.ToString() ?? "";
        var byId = new Dictionary<string, Item>();
        foreach (var item in all) byId[item.Id.ToString()] = item;
        bool Held(Item item)
        {
            for (int depth = 0; depth < 12 && item.ParentId is not null; depth++)
            {
                if (item.ParentId == stash) return true;
                if (!byId.TryGetValue(item.ParentId, out var up)) return false;
                item = up;
            }
            return false;
        }
        return all.Where(i => i.Template.ToString() == SiegeIds.SentryTemplate && Held(i)).ToList();
    }

    // Where a round sits in its box: the game fires the last one first.
    private static int Place(object? location) => location switch
    {
        int i => i,
        long l => (int)l,
        double d => (int)d,
        JsonElement { ValueKind: JsonValueKind.Number } e => e.GetInt32(),
        _ => 0,
    };

    // The boxes in a sentry's case, and the rounds in each, the one fired first (the top) first.
    private List<(Item Box, List<Item> Rounds)> BoxesIn(List<Item> all, string gun) =>
        all.Where(i => i.ParentId == gun && boxes.Contains(i.Template.ToString()))
            .Select(box => (box, all.Where(r => r.ParentId == box.Id.ToString() && ammo.Contains(r.Template.ToString()))
                .OrderByDescending(r => Place(r.Location)).ToList()))
            .ToList();

    // Each sentry in this profile's stash and what's in it (nothing if there's no such profile), in the order it fires them.
    private List<SiegeSentryLoaded> GunsOf(string profile, out PmcData? pmc)
    {
        pmc = profiles.GetPmcProfile(new MongoId(profile));
        var guns = new List<SiegeSentryLoaded>();
        if (pmc?.Inventory?.Items is { } all)
            foreach (var gun in InStash(pmc))
            {
                var loaded = new SiegeSentryLoaded { Id = gun.Id.ToString() };
                foreach (var (_, rounds) in BoxesIn(all, gun.Id.ToString()))
                    foreach (var round in rounds)
                    {
                        int count = (int)(round.Upd?.StackObjectsCount ?? 1);
                        var same = loaded.Rounds.FirstOrDefault(r => r.Template == round.Template.ToString());
                        if (same is null) loaded.Rounds.Add(new SiegeSentryRounds { Template = round.Template.ToString(), Count = count });
                        else same.Count += count;
                    }
                guns.Add(loaded);
            }
        return guns;
    }

    /// <summary>
    /// For this player's siege (a headless's is the player's it's hosting for): each sentry in the stash and what's in it. Given
    /// the ids of the sentries placed, also who placed each one (where it isn't the owner) and what's in that player's cases.
    /// </summary>
    public string Loaded(string session, List<string>? decor = null)
    {
        string owner = SiegeOwners.Of(session);
        var guns = GunsOf(owner, out var pmc);
        bool overhaul = pmc is not null && SiegeProjects.Has(pmc, SiegeUnlockIds.SentryOverhaul);
        var placed = new Dictionary<string, string>();
        var cases = new Dictionary<string, List<SiegeSentryLoaded>>();
        if (decor is { Count: > 0 })
        {
            string key = SharedHideout.StateId(owner);
            var record = store.SentryPlacers(key);
            foreach (string id in decor)
            {
                if (!record.TryGetValue(id, out var who) || who == owner) continue;
                if (!cases.ContainsKey(who))
                {
                    var theirs = GunsOf(who, out var theirPmc);
                    if (theirPmc is null) { logger.Warning($"[siege] sentry: {id} was placed by {who}, who has no profile here: it uses {owner}'s case."); continue; }
                    cases[who] = theirs;
                }
                placed[id] = who;
            }
            logger.Info($"[siege] sentry: {decor.Count} placed in {key}'s hideout, {placed.Count} by someone but {owner}" + (cases.Count > 0 ? ": " + string.Join(", ", cases.Select(c => $"{c.Key} has {c.Value.Count} cases")) : "") + ".");
        }
        logger.Info($"Hideout Last Stand: {owner} has {guns.Count} automated sentries with {guns.Sum(g => g.Rounds.Sum(r => r.Count))} rounds.");
        return JsonSerializer.Serialize(new { Guns = guns, Overhaul = overhaul, Owner = owner, Placed = placed, Cases = cases });
    }

    /// <summary>A game says a sentry (a decoration, by its id) was put down in its hideout just now, and/or that some are gone.</summary>
    public void Placed(string session, string? decor, List<string>? gone)
    {
        string key = SharedHideout.StateId(session);
        if (!string.IsNullOrEmpty(decor))
        {
            store.SentryPlaced(key, decor, session);
            logger.Info($"[siege] sentry: {session} put sentry {decor} down in {key}'s hideout.");
        }
        if (gone is { Count: > 0 })
        {
            int n = store.SentriesGone(key, gone);
            if (n > 0) logger.Info($"[siege] sentry: {n} sentries are gone from {key}'s hideout: their records are too.");
        }
    }

    /// <summary>After a siege: what each sentry fired comes out of its case.</summary>
    public void Fired(string session, List<SiegeSentryUse> used)
    {
        string owner = SiegeOwners.Of(session);
        if (SiegeOwners.IsGuest(session) || SiegePlayModes.Spares(owner)) return;
        // A siege's report comes once; the same one sent again (a retry) mustn't take the rounds twice.
        long now = Environment.TickCount64;
        if (lastFired.TryGetValue(owner, out long was) && now - was < 120000)
        {
            logger.Warning($"[siege] sentry: {owner}'s sentries were already reported {(now - was) / 1000} s ago: this report's ignored.");
            return;
        }
        lastFired[owner] = now;
        var record = store.SentryPlacers(SharedHideout.StateId(owner));
        int taken = 0;
        foreach (var gun in used)
        {
            // The rounds come out of the case of whoever the sentry used: the owner's, or a player who put one down here.
            string who = string.IsNullOrEmpty(gun.Placer) || gun.Placer == owner || !record.ContainsValue(gun.Placer) ? owner : gun.Placer;
            var pmc = profiles.GetPmcProfile(new MongoId(who));
            if (pmc?.Inventory?.Items is not { } all) continue;
            // Only a sentry that's still the player's, in the stash.
            if (!InStash(pmc).Any(g => g.Id.ToString() == gun.Id)) continue;
            int before = taken;
            var inCase = BoxesIn(all, gun.Id);
            foreach (var spent in gun.Used ?? [])
            {
                // From the top of the box down, as the gun fired them.
                int left = Math.Max(0, spent.Count);
                foreach (var stack in inCase.SelectMany(b => b.Rounds).Where(r => r.Template.ToString() == spent.Template).ToList())
                {
                    if (left <= 0) break;
                    int have = (int)(stack.Upd?.StackObjectsCount ?? 1);
                    int take = Math.Min(have, left);
                    left -= take;
                    taken += take;
                    if (take >= have) { all.Remove(stack); foreach (var b in inCase) b.Rounds.Remove(stack); }
                    else stack.Upd!.StackObjectsCount = have - take;
                }
            }
            // What's left in each box, numbered again from the bottom up with no gaps, as the game keeps a box's rounds.
            foreach (var (_, rounds) in inCase)
                for (int i = 0; i < rounds.Count; i++) rounds[rounds.Count - 1 - i].Location = new ItemLocationOrIndex(i);
            if (who != owner) logger.Info($"[siege] sentry: {taken - before} rounds from a sentry in {owner}'s siege taken out of {who}'s case.");
        }
        logger.Info($"Hideout Last Stand: {owner}'s automated sentries fired {taken} rounds: taken out of their cases.");
    }
}

/// <summary>The unlock ids the sentry needs from the Security station's list.</summary>
public static class SiegeUnlockIds
{
    public const string SentryOverhaul = "6a5e6e1e00000000000e0005";
}

/// <summary>/hideoutsiege/sentry: what's in each sentry in the stash. /hideoutsiege/sentryused: what a siege fired.</summary>
[Injectable]
public sealed class SentryRouter(JsonUtil json) : StaticRouter(json, [
    new RouteAction<SiegeSentryAskData>(SiegeIds.RouteSentry, (_, data, session, _, _) => new ValueTask<string>(SiegeSentryItem.Instance?.Loaded(session.ToString(), data.Decor) ?? "{}")),
    new RouteAction<SiegeSentryPlacedData>(SiegeIds.RouteSentryPlaced, (_, data, session, _, _) =>
    {
        SiegeSentryItem.Instance?.Placed(session.ToString(), data.Id, data.Gone);
        return new ValueTask<string>("{}");
    }),
    new RouteAction<SiegeSentryUsedData>(SiegeIds.RouteSentryUsed, (_, data, session, _, _) =>
    {
        SiegeSentryItem.Instance?.Fired(session.ToString(), data.Guns ?? []);
        return new ValueTask<string>("{}");
    }),
]);
