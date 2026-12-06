using System.Reflection;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Services.Modding.Custom;

namespace HideoutSiege.Server;

/// <summary>
/// The security tablet: an item for a special slot, ordered at the Security station and sent by message when it's ready.
/// Carried in a raid, the player's game shows the hideout on it (see the client's SiegeTablet). It's the Signal Jammer's
/// item underneath, so it looks like one in the inventory: a look of its own needs an asset bundle.
/// </summary>
[Injectable(InjectionType.Singleton, TypePriority = OnLoadOrder.Preload + 60)]
public sealed class SiegeTabletItem(CustomItemService items, TemplateTable templates, LocaleTable locales, HideoutTable hideout, MailSendService mail, SiegeStore store, ISptLogger<SiegeTabletItem> logger) : IOnLoad
{
    private const string Jammer = "5ac78a9b86f7741cca0bbd8d", SpecItem = "5447e0e74bdc2d3c308b4567", SpecialEquipment = "5b47574386f77428ca22b345",
        Mechanic = "5a7c2eca46aef81a7ca2145d";

    public static SiegeTabletItem? Instance { get; private set; }

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        Instance = this;
        try
        {
            var words = new Dictionary<string, LocaleDetails>();
            foreach (string language in locales.Global.Keys.Append("en").Distinct(StringComparer.OrdinalIgnoreCase))
                words[language] = new LocaleDetails
                {
                    Name = SiegeLang.In(language, "tablet.name"), ShortName = SiegeLang.In(language, "tablet.shortName"),
                    Description = SiegeLang.In(language, "tablet.description"),
                };
            var made = items.CreateItemFromClone(new NewItemFromCloneDetails
            {
                ItemTplToClone = new MongoId(Jammer), ParentId = new MongoId(SpecItem), NewId = new MongoId(SiegeIds.TabletTemplate),
                NewItemName = "item_spec_hideoutsiege_tablet", HandbookParentId = SpecialEquipment, HandbookPriceRoubles = 40000,
                AddToFleaPriceDb = false, AddToWeaponShelf = false, Locales = words,
            });
            if (made.Success != true) { logger.Warning("Hideout Last Stand: couldn't add the security tablet: " + string.Join("; ", made.Errors ?? [])); return Task.CompletedTask; }
            // Keep the cloned jammer's proven prefab and dimensions. The experimental tablet prefab can fail in the
            // game's icon renderer; falling back also keeps already-issued tablets usable without replacing profile items.
            // It's crafted, not bought: with a handbook price the flea market's made-up sellers would offer it otherwise,
            // and it's not for players to sell there either.
            if (templates.Items.TryGetValue(new MongoId(SiegeIds.TabletTemplate), out var ours) && ours.Properties is { } own) own.CanSellOnRagfair = false;
            // Into every special slot that takes the jammer.
            int slots = 0;
            foreach (var template in templates.Items.Values)
                foreach (var slot in template.Properties?.Slots ?? [])
                    foreach (var filter in slot.Properties?.Filters ?? [])
                        if (filter.Filter is { } allowed && allowed.Contains(new MongoId(Jammer)) && allowed.Add(new MongoId(SiegeIds.TabletTemplate))) slots++;
            Crafts();
            logger.Info($"Hideout Last Stand: the security tablet is in the game ({slots} special slots take it), using the Signal Jammer's model.");
        }
        catch (Exception e) { logger.Warning("Hideout Last Stand: couldn't add the security tablet: " + e.Message); }
        return Task.CompletedTask;
    }

    // Where it's crafted: Surveillance, where it's tuned, and the Intelligence Center, with the game's other electronics.
    private static readonly (string Id, int Area)[] CraftedAt = [("6a5e6e1e00000000001a0001", SiegeAreas.Surveillance), ("6a5e6e1e00000000001a0002", 11)];
    private const string Circuit = "590a3b0486f7743954552bdb", Wires = "5c06779c86f77426e00dd782", Rechargeable = "590a358486f77429692b2790";

    // A craft for the radio at each of those (level 1 of each): a circuit board, a bundle of wires and a rechargeable battery, half an hour.
    private void Crafts()
    {
        var recipes = hideout.Production?.Recipes;
        if (recipes == null) { logger.Warning("Hideout Last Stand: no hideout crafts to add the security radio's to."); return; }
        static Requirement Item(string template) => new() { TemplateId = new MongoId(template), Count = 1, IsEncoded = false, IsFunctional = false, IsSpawnedInSession = false, Type = "Item" };
        foreach (var (id, area) in CraftedAt)
        {
            if (recipes.Any(r => r.Id == new MongoId(id))) continue;
            recipes.Add(new HideoutProduction
            {
                Id = new MongoId(id), AreaType = (SPTarkov.Server.Core.Models.Enums.Hideout.HideoutAreas)area,
                Requirements = [new Requirement { AreaType = area, RequiredLevel = 1, Type = "Area" }, Item(Circuit), Item(Wires), Item(Rechargeable)],
                ProductionTime = 1800, EndProduct = new MongoId(SiegeIds.TabletTemplate), Count = 1, IsEncoded = false, Locked = false,
                NeedFuelForAllProductionTime = false, Continuous = false, ProductionLimitCount = 0, IsCodeProduction = false,
            });
        }
        logger.Info("Hideout Last Stand: the security radio's crafted at Surveillance and the Intelligence Center (level 1 of each).");
    }

    /// <summary>
    /// An order that's ready: the tablet goes out by message, and the order's taken off the profile so another can be made.
    /// True if one was sent.
    /// </summary>
    public bool Deliver(PmcData pmc, MongoId session)
    {
        bool sent = false;
        foreach (var order in SiegeProjects.Unlocks.Where(u => u.Order))
        {
            if (!DoorUpgrades.Built(pmc, order)) continue;
            pmc.Hideout!.Improvements!.Remove(order.Key);
            var tablet = new Item { Id = new MongoId(), Template = new MongoId(SiegeIds.TabletTemplate) };
            mail.SendDirectNpcMessageToPlayer(session, Mechanic, MessageType.MessageWithItems, SiegeLang.T(session.ToString(), "mail.tablet"), [tablet], 604800);
            logger.Info($"Hideout Last Stand: {session}'s security tablet is ready: sent by message.");
            sent = true;
        }
        Tell(pmc, session);
        return sent;
    }

    /// <summary>
    /// Surveillance's first two levels, as each is built: Mechanic writes to say what they give you and where it's worked
    /// from, as none of it's carried (the cameras and monitors are placed with Hideout Interiors, the shutters are
    /// fitted for you). The first comes with a radio for a special slot, unless there's one already.
    /// </summary>
    public void Tell(PmcData pmc, MongoId session)
    {
        string id = session.ToString();
        int level = Math.Min(SiegeAreas.Level(pmc, SiegeAreas.Surveillance), 2);
        if (level == 0) return;
        int told = store.TellSurveillance(id, level);
        for (int l = told + 1; l <= level; l++)
        {
            var with = new List<Item>();
            if (l == 1 && pmc.Inventory?.Items?.Any(i => i.Template == new MongoId(SiegeIds.TabletTemplate)) != true)
                with.Add(new Item { Id = new MongoId(), Template = new MongoId(SiegeIds.TabletTemplate) });
            string key = l == 1 ? (with.Count > 0 ? "mail.surveillance1.radio" : "mail.surveillance1") : "mail.surveillance2";
            mail.SendDirectNpcMessageToPlayer(session, Mechanic, MessageType.MessageWithItems, SiegeLang.T(id, key), with, 604800);
            logger.Info($"Hideout Last Stand: told {id} what Surveillance level {l} gives them{(with.Count > 0 ? ", with a radio" : "")}.");
        }
    }
}

/// <summary>An area's just been finished: if it's a level of Surveillance, Mechanic writes about it then and there.</summary>
[Injectable]
public sealed class SurveillanceBuiltPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(HideoutController), nameof(HideoutController.UpgradeComplete));

    [PatchPostfix]
    public static void Postfix(PmcData pmcData, MongoId sessionID)
    {
        try { SiegeTabletItem.Instance?.Tell(pmcData, sessionID); }
        catch (Exception) { }
    }
}
