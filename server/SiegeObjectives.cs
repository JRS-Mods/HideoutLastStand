using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Services.InRaid;
using ItemHelper = SPTarkov.Server.Core.Helpers.Items.ItemHelper;

namespace HideoutSiege.Server;

/// <summary>One siege, or one they walked into unopposed, for the threat board.</summary>
public sealed class SiegeRecord
{
    public long When { get; set; }
    // "held", "lost", "declined", "away".
    public string Result { get; set; } = "";
    public int Tier { get; set; }
    public int Waves { get; set; }
    public int Kills { get; set; }
    public int Breaches { get; set; }
    // Who led the last wave.
    public string Leader { get; set; } = "";
    public List<string> Objectives { get; set; } = [];
}

/// <summary>
/// What a siege's objectives pay. Held, each one met pays in roubles by message, more the tougher the siege: the generator
/// kept running, the Intelligence Center kept from them, the thief stopped, a prisoner taken. Holding the Intelligence
/// Center or taking a prisoner also tells you who leads the next attack. If the thief got away, he's taken the most
/// valuable thing in your stash, win or lose.
/// </summary>
[Injectable(InjectionType.Singleton, TypePriority = OnLoadOrder.PostLoad + 55)]
public sealed class SiegeObjectives(ItemHelper itemHelper, HandbookHelper handbook, MailSendService mail, SiegeStore store, SiegeStolen stolen, ISptLogger<SiegeObjectives> logger) : IOnLoad
{
    private static SiegeObjectives? instance;
    private readonly ItemHelper items = itemHelper;
    private readonly HandbookHelper prices = handbook;
    private readonly MailSendService post = mail;
    private readonly SiegeStore siegeStore = store;
    private readonly SiegeStolen kept = stolen;
    private readonly ISptLogger<SiegeObjectives> log = logger;
    private const string Roubles = "5449016a4bdc2d6f028b456f", Prapor = "54cb50c76803fa8b248b4571";

    // What each objective pays at threat level 1; twice that at 2, and so on.
    private static readonly Dictionary<string, int> Pay = new()
    {
        ["generator"] = 15000, ["intel"] = 15000, ["theft"] = 25000, ["prisoner"] = 20000,
    };

    private static readonly Dictionary<string, string> Names = new()
    {
        ["generator"] = "mail.objective.generator", ["intel"] = "mail.objective.intel",
        ["theft"] = "mail.objective.theft", ["prisoner"] = "mail.objective.prisoner", ["recovered"] = "mail.objective.recovered",
    };

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        instance = this;
        var end = AccessTools.Method(typeof(LocationLifecycleService), "HandlePostRaidPmc");
        if (end is not null) new Harmony("jrs.hideoutsiege.server.objectives").Patch(end, postfix: new HarmonyMethod(typeof(SiegeObjectives), nameof(AfterPmcRaid)));
        return Task.CompletedTask;
    }

    /// <summary>A siege's result: what its objectives paid, and the thief's haul to take when the raid's settled.</summary>
    public void Settle(MongoId owner, SiegeResultData result, IEnumerable<string>? payees = null, string? stateId = null)
    {
        // The shared hideout's: each player who was in it is paid; there's no thief (nobody's stash is theirs to rob).
        var met = result.Objectives ?? [];
        if (result.Victory)
        {
            int tier = Math.Clamp(result.Tier, 1, 4);
            int roubles = met.Where(Pay.ContainsKey).Sum(o => Pay[o] * tier);
            if (roubles > 0)
            {
                foreach (string who in payees ?? [owner.ToString()])
                {
                    var money = new Item { Id = new MongoId(), Template = new MongoId(Roubles), Upd = new Upd { StackObjectsCount = roubles } };
                    string what = string.Join(", ", met.Where(Names.ContainsKey).Select(o => SiegeLang.T(who, Names[o])));
                    post.SendDirectNpcMessageToPlayer(new MongoId(who), Prapor, MessageType.MessageWithItems,
                        SiegeLang.T(who, "mail.objectives", what), [money], 604800);
                    log.Info($"Hideout Last Stand: objectives met ({what}): {roubles:N0} roubles by message to {who}.");
                }
            }
        }
        if (met.Contains("intel") || met.Contains("prisoner")) siegeStore.LearnNext(stateId ?? owner.ToString());
        if (result.Theft && stateId is null) siegeStore.SetPendingTheft(owner.ToString(), true);
    }

    private static void AfterPmcRaid(MongoId sessionId, SptProfile fullServerProfile, string locationName)
    {
        if (instance is null || !string.Equals(locationName, SiegeIds.LocationId, StringComparison.OrdinalIgnoreCase)) return;
        string id = sessionId.ToString();
        if (SiegeOwners.IsGuest(id) || !instance.siegeStore.SetPendingTheft(id, false)) return;
        var pmc = fullServerProfile.CharacterData?.PmcData;
        if (pmc is null) return;
        try
        {
            var best = SiegeLoot.Candidates(pmc, instance.items, instance.prices).Take(1).ToList();
            if (best.Count == 0) return;
            instance.kept.Keep(id, pmc, best);
            SiegeLoot.Remove(pmc, best);
            string name = SiegeLang.Item(id, best[0].Item.Template, instance.items.GetItemName(best[0].Item.Template));
            instance.post.SendDirectNpcMessageToPlayer(sessionId, Prapor, MessageType.MessageWithItems,
                SiegeLang.T(id, "mail.thief", name), [], 604800);
            instance.log.Info($"Hideout Last Stand: the thief got away with the {name}.");
        }
        catch (Exception e) { instance.log.Warning("Hideout Last Stand: couldn't settle the thief: " + e.Message); }
    }
}
