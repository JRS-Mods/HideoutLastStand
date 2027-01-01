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
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Services;
using SPTarkov.Server.Core.Services.InRaid;
using ItemHelper = SPTarkov.Server.Core.Helpers.Items.ItemHelper;

namespace HideoutSiege.Server;

/// <summary>
/// Dying in the siege costs more than the kit you had on you. While you were down they went through your stash and took
/// the most valuable things they found, and you come round badly hurt, so you'll want to heal before your next raid. A
/// better Security station keeps more of your stash safe; a better Medstation leaves you less badly hurt. It's done as the
/// raid's result is saved, so the game shows it the moment you're back in the menu.
/// </summary>
[Injectable(TypePriority = OnLoadOrder.PostLoad + 51)]
public sealed class SiegeDefeat(ItemHelper itemHelper, HandbookHelper handbook, MailSendService mail, SiegeStore store, SiegeStolen stolen, ISptLogger<SiegeDefeat> logger) : IOnLoad
{
    private static SiegeDefeat? instance;
    private void Warn(string text) => logger.Warning(text);

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        instance = this;
        var target = AccessTools.Method(typeof(LocationLifecycleService), "HandlePostRaidPmc");
        if (target is null) { logger.Warning("Hideout Last Stand: couldn't find where raids end, so dying in a siege costs only what you carried."); return Task.CompletedTask; }
        new Harmony("jrs.hideoutsiege.server.defeat").Patch(target, postfix: new HarmonyMethod(typeof(SiegeDefeat), nameof(AfterPmcRaid)));
        return Task.CompletedTask;
    }

    private static void AfterPmcRaid(MongoId sessionId, SptProfile fullServerProfile, bool isDead, string locationName)
    {
        if (!isDead || !string.Equals(locationName, SiegeIds.LocationId, StringComparison.OrdinalIgnoreCase)) return;
        // The shared hideout's siege: whoever dies loses what they carried and comes round hurt, and their own hideout isn't
        // touched. If the shared hideout fell, each who defended it also loses things from their stash, racks and mannequins:
        // that's done once their own hideout and racks are back (SharedHideout.RaidOver and TakeSharedLoss).
        if (SiegePlayModes.IsShared(sessionId.ToString()))
        {
            try { instance?.HurtHelper(fullServerProfile.CharacterData?.PmcData); }
            catch (Exception e) { instance?.Warn("Hideout Last Stand: couldn't settle a death in the shared hideout's siege: " + e); }
            return;
        }
        // A siege you started yourself: practice puts everything back, and endless costs only what you carried.
        if (SiegePlayModes.OwnSiege(sessionId.ToString())) return;
        // It's the hideout of whoever started the defence: a friend who died helping loses what they carried and comes
        // round as badly hurt, but nothing's taken from their stash and nothing of theirs is wrecked.
        if (SiegeOwners.IsGuest(sessionId.ToString()))
        {
            try { instance?.HurtHelper(fullServerProfile.CharacterData?.PmcData); }
            catch (Exception e) { instance?.Warn("Hideout Last Stand: couldn't settle a friend's death: " + e); }
            return;
        }
        try { instance?.Punish(sessionId, fullServerProfile.CharacterData?.PmcData); }
        catch (Exception e) { instance?.Warn("Hideout Last Stand: couldn't settle your defeat: " + e); }
    }

    /// <summary>
    /// How many things they take: more the tougher they were (the threat level, 1 to 4), fewer with a better Security
    /// station (one fewer at level 1 or 2, two fewer at 3), never fewer than two.
    /// </summary>
    public static int MostTaken(int tier, int security) => Math.Max(2, 2 + Math.Clamp(tier, 1, 4) - (Math.Clamp(security, 0, 3) + 1) / 2);

    // How much health you come round with: more with a better Medstation of your own.
    private static double HealthLeft(int medstation) => .12 + .08 * medstation;

    private void HurtHelper(PmcData? pmc)
    {
        if (pmc is null) return;
        double health = HealthLeft(Level(pmc, HideoutAreas.MedStation));
        Hurt(pmc, health);
        logger.Info($"Hideout Last Stand: died helping in someone else's siege: what was carried is lost, and health is left at {health:P0}. Their stash and hideout aren't touched.");
    }

    private void Punish(MongoId session, PmcData? pmc)
    {
        if (pmc?.Inventory?.Items is null) return;
        int security = Level(pmc, HideoutAreas.Security), medstation = Level(pmc, HideoutAreas.MedStation);
        int tier = store.LastTier(session.ToString());
        // Easy one fewer (never under one), Hard one more, Hardcore two more.
        int take = Math.Max(1, MostTaken(tier, security) + store.LastDifficulty(session.ToString()) - 1);
        double health = HealthLeft(medstation);

        bool stashSafe = !store.StealOnDefeat, levelsSafe = !store.DowngradeOnDefeat;
        var taken = Steal(session.ToString(), pmc, take);
        string id = session.ToString();
        var wrecked = Wreck(pmc, SiegeLang.Of(id));
        Hurt(pmc, health);
        store.RecordDefeat(session.ToString(), new SiegeDefeatReport
        {
            Taken = taken.Select(t => new SiegeTaken { Name = t.Name, Worth = Math.Round(t.Worth) }).ToList(),
            Wrecked = wrecked, Tier = tier, MostTaken = take, StashSafe = stashSafe, LevelsSafe = levelsSafe,
            Health = health, Energy = LeftOver, Hydration = LeftOver, Security = security, Medstation = medstation,
        });

        string what = taken.Count == 0 ? SiegeLang.T(id, "mail.nothingWorth") : string.Join(", ", taken.Select(t => t.Name));
        string broke = wrecked.Count == 0 ? "" : SiegeLang.T(id, "mail.wrecked", string.Join(SiegeLang.T(id, "mail.and"), wrecked.Select(w => SiegeLang.T(id, "mail.wreckedPart", w.Name, w.Was, w.Now))));
        mail.SendDirectNpcMessageToPlayer(session, "54cb50c76803fa8b248b4571", MessageType.MessageWithItems,
            stashSafe ? SiegeLang.T(id, "mail.overrunSpared", broke) : SiegeLang.T(id, "mail.overrun", what, broke),
            new List<Item>(), 604800);
        logger.Info($"Hideout Last Stand: lost at tier {tier}. " + (stashSafe ? "Nothing taken from the stash (StealFromStashOnDefeat is off)." : $"Taken from the stash, racks and mannequins ({take} at most): {what}.")
            + (levelsSafe ? " Nothing knocked down a level (DowngradeStationsOnDefeat is off)." : broke) + $" Health left at {health:P0}.");
    }

    // ---- the shared hideout overrun: each who defended it pays ---------------------------------------------------------

    /// <summary>What each defender of a fallen shared hideout loses: how many things, and what's put on their report.</summary>
    internal sealed record SharedLoss(int Take, int Tier, int Security, List<SiegeWrecked> Wrecked);

    // Owed by each defender, until it's taken (once: whichever of the siege's result and their raid ending comes second).
    private static readonly ConcurrentDictionary<string, SharedLoss> sharedLosses = new();

    /// <summary>The shared hideout fell: each of these players owes this loss.</summary>
    internal static void SharedLost(IEnumerable<string> players, SharedLoss loss)
    {
        foreach (string p in players) sharedLosses[p] = loss;
    }

    /// <summary>
    /// Takes what this player owes for a fallen shared hideout, if they owe anything (their own hideout and racks must be back
    /// in their profile: it's their stash, racks and mannequins that pay). True if something was owed.
    /// </summary>
    internal static bool TakeSharedLoss(string session, PmcData? pmc)
    {
        if (instance is null || pmc?.Inventory?.Items is null || !sharedLosses.TryRemove(session, out var loss)) return false;
        try { instance.SettleShared(session, pmc, loss); }
        catch (Exception e) { instance.Warn("Hideout Last Stand: couldn't settle the shared hideout's fall for " + session + ": " + e); }
        return true;
    }

    // As a defeat of their own takes, by the shared hideout's Security, but picked at random from among their most valuable
    // (three times as many as are taken) rather than the very most valuable.
    private void SettleShared(string session, PmcData pmc, SharedLoss loss)
    {
        var taken = Steal(session, pmc, loss.Take, loss.Take * 3);
        int medstation = Level(pmc, HideoutAreas.MedStation);
        store.RecordDefeat(session, new SiegeDefeatReport
        {
            Taken = taken.Select(t => new SiegeTaken { Name = t.Name, Worth = Math.Round(t.Worth) }).ToList(),
            Wrecked = loss.Wrecked, Tier = loss.Tier, MostTaken = loss.Take, StashSafe = !store.StealOnDefeat, LevelsSafe = !store.DowngradeOnDefeat,
            Health = HealthLeft(medstation), Energy = LeftOver, Hydration = LeftOver, Security = loss.Security, Medstation = medstation,
        });
        string what = taken.Count == 0 ? SiegeLang.T(session, "mail.nothingWorth") : string.Join(", ", taken.Select(t => t.Name));
        string broke = loss.Wrecked.Count == 0 ? "" : SiegeLang.T(session, "mail.wreckedShared", string.Join(SiegeLang.T(session, "mail.and"), loss.Wrecked.Select(w => SiegeLang.T(session, "mail.wreckedPart", w.Name, w.Was, w.Now))));
        mail.SendDirectNpcMessageToPlayer(new MongoId(session), "54cb50c76803fa8b248b4571", MessageType.MessageWithItems,
            store.StealOnDefeat ? SiegeLang.T(session, "mail.overrunShared", what, broke) : SiegeLang.T(session, "mail.overrunSharedSpared", broke), new List<Item>(), 604800);
        logger.Info($"Hideout Last Stand: the shared hideout fell at tier {loss.Tier}; {session} defended it and lost ({loss.Take} at most, picked at random from their most valuable): {what}.");
    }

    /// <summary>The shared hideout is overrun: one thing of it knocked down a level (as for anyone's own).</summary>
    internal static List<SiegeWrecked> WreckShared(Hideout hideout, string language) => instance?.Wreck(new PmcData { Hideout = hideout }, language) ?? [];

    private static int Level(PmcData pmc, HideoutAreas area) => pmc.Hideout?.Areas?.FirstOrDefault(a => a.Type == area)?.Level ?? 0;

    // What they can knock down a level: only stations that hold nothing, make nothing and give no bonus a profile keeps
    // (so nothing's lost but the level), and the front door's own upgrades. Never below level 1.
    private static readonly (HideoutAreas Area, string Name)[] Wreckable =
    {
        (HideoutAreas.Security, "area.security"), (HideoutAreas.Vents, "area.vents"), (HideoutAreas.Illumination, "area.illumination"),
    };

    // One thing, picked at random from what they could get at: you rebuild it as you built it. Nothing, if the server's set
    // so (DowngradeStationsOnDefeat).
    private List<SiegeWrecked> Wreck(PmcData pmc, string language)
    {
        if (!store.DowngradeOnDefeat) return [];
        var choices = new List<(SiegeWrecked What, Action Do)>();
        int door = DoorUpgrades.Level(pmc);
        if (door > 0 && pmc.Hideout?.Improvements is not null)
        {
            var top = DoorUpgrades.All[door - 1];
            string was = SiegeLang.In(language, door == 1 ? "door.reinforced" : "door.barred"), now = SiegeLang.In(language, door == 1 ? "door.plain" : "door.reinforced");
            choices.Add((new SiegeWrecked { Name = SiegeLang.In(language, "area.frontDoor"), Was = was, Now = now }, () => pmc.Hideout.Improvements.Remove(top.Key)));
        }
        foreach (var (type, name) in Wreckable)
        {
            var area = pmc.Hideout?.Areas?.FirstOrDefault(a => a.Type == type);
            if (area?.Level is not int level || level < 2 || area.Constructing == true) continue;
            choices.Add((new SiegeWrecked { Name = SiegeLang.In(language, name), Was = SiegeLang.In(language, "area.level", level), Now = SiegeLang.In(language, "area.level", level - 1) }, () => area.Level = level - 1));
        }
        if (choices.Count == 0) return [];
        // Requests are answered side by side: not an instance's own Random (it isn't safe across threads).
        var (what, wreck) = choices[Random.Shared.Next(choices.Count)];
        wreck();
        return [what];
    }

    // The most valuable things in the stash, on the weapon racks and on the mannequins: they take the best of them, or with
    // fromTop, `count` of the best `fromTop` picked at random.
    private List<(string Name, double Worth)> Steal(string session, PmcData pmc, int count, int fromTop = 0)
    {
        // The server's set that losing takes nothing (StealFromStashOnDefeat).
        if (!store.StealOnDefeat) return [];
        // A loaded gun and the rounds in it are each on the list: whichever comes first is taken, not both.
        var pool = new List<SiegeLoot.Candidate>();
        var ids = new HashSet<string>();
        int want = Math.Max(count, fromTop);
        foreach (var c in SiegeLoot.Candidates(pmc, itemHelper, handbook))
        {
            if (pool.Count >= want) break;
            if (c.Ids.Overlaps(ids)) continue;
            pool.Add(c);
            ids.UnionWith(c.Ids);
        }
        // Requests are answered side by side, so not the instance's own Random.
        var picked = fromTop > count ? pool.OrderBy(_ => Random.Shared.Next()).Take(count).ToList() : pool;
        stolen.Keep(session, pmc, picked);
        SiegeLoot.Remove(pmc, picked);
        return picked.Select(p => (SiegeLang.Item(session, p.Item.Template, itemHelper.GetItemName(p.Item.Template)), p.Worth)).ToList();
    }

    // How much energy and water you come round with.
    private const double LeftOver = .3;

    private static void Hurt(PmcData pmc, double share)
    {
        var parts = pmc.Health?.BodyParts;
        if (parts is not null)
            foreach (var part in parts.Values)
                if (part.Health?.Maximum is double max) part.Health.Current = Math.Max(1, Math.Round(max * share));
        if (pmc.Health?.Hydration?.Maximum is double water) pmc.Health.Hydration.Current = Math.Round(water * LeftOver);
        if (pmc.Health?.Energy?.Maximum is double energy) pmc.Health.Energy.Current = Math.Round(energy * LeftOver);
    }
}
