using System.Text.Json;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Routers;
using SPTarkov.Server.Core.Utils;

namespace HideoutSiege.Server;

/// <summary>Something a siege broke that stays broken until it's repaired: where, and what.</summary>
public sealed class SiegeDamage
{
    // "frontdoor", "wall" or "defence".
    public string Kind { get; set; } = "";
    public string Name { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    // For a defence: which (Hideout Interiors' key for it), so it sits out until it's rebuilt.
    public string Key { get; set; } = "";
}

public record SiegeDamageData : IRequestData
{
    public List<SiegeDamage>? Damage { get; init; }
}

public record SiegeShuttersData : IRequestData
{
    public bool Down { get; init; }
}

public record SiegeEmptyProjectsData : IRequestData
{
    // The language the asking game is in.
    public string? Language { get; init; }
}

/// <summary>
/// What you build for the siege in the hideout, the way the front door's upgrades are built: the front door's upgrades,
/// the Security station's unlocks, and repairs to what a siege broke. Each one is started from its place in the hideout
/// with the game's own improvement request, takes its items from the stash, and is done after a while.
/// </summary>
public static class SiegeProjects
{
    private const string Roubles = "5449016a4bdc2d6f028b456f", Nails = "590c31c586f774245e3141b2", Bolts = "57347c5b245977448d35f6e1",
        Screws = "59e35ef086f7741777737012", Toolset = "590c2e1186f77425357b6124", Wires = "5c06779c86f77426e00dd782",
        Capacitors = "5c06782b86f77426df5407d2", Circuit = "590a3b0486f7743954552bdb", PowerCord = "59e36c6f86f774176c10a2a7",
        MilitaryCable = "5d0375ff86f774186372f685", MetalParts = "61bf7b6302b3924be92fa8c3", Motor = "5d1b2fa286f77425227d1674",
        CarBattery = "5733279d245977289b77ec24", PowerSupply = "57347c2e24597744902c94a1", Bulb = "5d1b392c86f77425243e98fe",
        Tape = "5734795124597738002c6176", Hose = "59e35cbb86f7741778269d83", Gauge = "5d1b327086f7742525194449",
        MilitaryBoard = "5d0376a486f7747d8050965c", Rechargeable = "590a358486f77429692b2790";

    public const string Door = "door", Security = "security", Repair = "repair";
    // What "Repair everything" repairs: every kind of damage there is.
    public const string Everything = "all";

    // The Security station's unlocks: what each level of it lets you build for the siege. They're the siege's own, not
    // the game's Security levels. "After" is one that has to be built first.
    public static readonly DoorUpgrade[] Unlocks =
    [
        new("6a5e6e1e00000000000e0001", "Intrusion alarm", "Sensors on the front door, the Emergency Wall and your inner doors: an alarm and a marker when they come through one.",
            1, [(Roubles, 40000), (Wires, 2), (Capacitors, 1), (Circuit, 1)], 3600) { Place = Security },
        new("6a5e6e1e00000000000e0002", "Reinforced locks", "Bolted plates on your inner doors: each takes two charges to bring down.",
            1, [(Bolts, 3), (Screws, 2), (MetalParts, 2)], 3600) { Place = Security },
        new("6a5e6e1e00000000000e0003", "Extra barricades", "More to build defences with: 6 more defence points.",
            1, [(Roubles, 30000), (Nails, 3), (Bolts, 2)], 2700) { Place = Security },
        new("6a5e6e1e00000000000e0004", "CCTV", "Cameras you place with Hideout Interiors, and monitors to watch them on. They need power, and they can be shot out.",
            2, [(Roubles, 80000), (Circuit, 2), (PowerCord, 2), (MilitaryCable, 1)], 7200) { Place = "area" },
        new("6a5e6e1e00000000000e0005", "Sentry overhaul", "Your automated sentries reach out to 32 metres, and settle on a target twice as fast.",
            2, [(Roubles, 60000), (MetalParts, 3), (Motor, 1), (Gauge, 1)], 7200) { Place = Security },
        new("6a5e6e1e00000000000e0006", "Camera alarm", "Your cameras sound the alarm when one sees any of them, and your shutters come down by themselves.",
            2, [(Wires, 2), (Capacitors, 2), (Bulb, 2)], 5400) { Place = "area" },
        new("6a5e6e1e00000000000e0007", "Security shutters", "A steel shutter on every doorway in your hideout. They drop by themselves when an alarm goes off (a camera seeing one of them, or the front door going), and they have to blow one to get through. Open them at the shutter or the Security station's console.",
            3, [(Roubles, 150000), (MetalParts, 4), (Motor, 2), (Bolts, 4)], 10800) { Place = "area" },
        new("6a5e6e1e00000000000e0008", "Emergency power", "A battery bank that runs two of your systems for 5 minutes once the generator's off: lights, cameras or shutters. Choose at the generator.",
            3, [(Roubles, 120000), (CarBattery, 2), (PowerSupply, 1), (MilitaryCable, 1)], 10800) { Place = Security },
        new("6a5e6e1e00000000000e0009", "Advanced breach detection", "You're told where each wave's coming in before it does, and marked the moment one of them heads off to blow something.",
            3, [(MilitaryBoard, 1), (Circuit, 2), (Rechargeable, 2)], 7200) { Place = Security, Room = SiegeRooms.Surveillance, After = "6a5e6e1e00000000000e0001" },
        new("6a5e6e1e00000000000e000b", "Night vision cameras", "Your cameras see in the dark: a key switches their picture to night vision, at the monitor and on the tablet. For when they've cut the power.",
            2, [(Roubles, 90000), (Circuit, 2), (Bulb, 2), (Capacitors, 2)], 7200) { Place = "area" },
        new("6a5e6e1e00000000000e000c", "Thermal cameras", "Your cameras see heat: anyone a camera has in sight shows white-hot, through smoke and in the dark.",
            3, [(Roubles, 200000), (MilitaryBoard, 1), (MilitaryCable, 2), (Gauge, 1)], 10800) { Place = "area" },
        // Not an unlock: an order for the tablet. Retired (the radio's crafted now, and Mechanic sends the first): offered
        // nowhere, kept so one ordered before still comes.
        new("6a5e6e1e00000000000e000a", "Order a security tablet", "A tablet for a special slot, sent by message when it's ready. In a raid it shows when the next invasion's due; in a siege, your cameras from anywhere.",
            1, [(Roubles, 50000), (Circuit, 1), (Wires, 1)], 1800) { Place = "retired", Order = true },
    ];

    // Repairs: what a siege broke. Their cost depends on how much there is.
    public static readonly DoorUpgrade[] Repairs =
    [
        new("6a5e6e1e00000000000f0001", "Repair the front door", "It's hanging off its hinges since they blew it: until it's repaired, your door's upgrades don't hold.",
            0, [(Bolts, 2), (Nails, 2)], 1800) { Place = Repair, Repairs = "frontdoor" },
        new("6a5e6e1e00000000000f0002", "Patch the wall", "Where they blew their way in: until it's patched, it's a hole they can walk through.",
            0, [(Nails, 2), (Screws, 1), (Tape, 1)], 1800) { Place = Repair, Repairs = "wall" },
        new("6a5e6e1e00000000000f0003", "Rebuild your defences", "What they blew up: until it's rebuilt, it isn't there.",
            0, [(Nails, 1), (Bolts, 1)], 1200) { Place = Repair, Repairs = "defence" },
        // The rest together, for what's broken (Surveillance offers it, beside the Security station's): as long as the longest.
        new("6a5e6e1e00000000000f0004", "Repair everything", "Everything a siege broke, in one go: the front door, the walls they came through and the defences they blew up.",
            0, [], 1800) { Place = Repair, Repairs = Everything },
    ];

    public static IEnumerable<DoorUpgrade> All => DoorUpgrades.All.Concat(Unlocks).Concat(Repairs);

    public static DoorUpgrade? Find(MongoId id) => All.FirstOrDefault(u => u.Key == id);

    public static bool Has(PmcData pmc, string id) => Unlocks.FirstOrDefault(u => u.Id == id) is { } u && DoorUpgrades.Built(pmc, u);

    /// <summary>
    /// A repair's cost: the base, once for each thing broken (a door or a wall is one), at most 6 times. Repairing everything
    /// costs what the others would for what's broken, added together.
    /// </summary>
    public static (string Template, int Count)[] Cost(DoorUpgrade project, List<SiegeDamage> damage)
    {
        if (project.Repairs is null) return project.Cost;
        if (project.Repairs == Everything)
            return Repairs.Where(r => r.Repairs != Everything && damage.Any(d => d.Kind == r.Repairs)).SelectMany(r => Cost(r, damage))
                .GroupBy(c => c.Template).Select(g => (g.Key, g.Sum(c => c.Count))).ToArray();
        int times = Math.Clamp(damage.Count(d => d.Kind == project.Repairs), 1, 6);
        return project.Cost.Select(c => (c.Template, c.Count * times)).ToArray();
    }

    /// <summary>Why it can't be started yet, or null.</summary>
    public static string? Locked(PmcData pmc, DoorUpgrade project, List<SiegeDamage> damage, string language = "en")
    {
        if (project.Soon) return SiegeLang.In(language, "locked.soon");
        if (project.Place == Door) return DoorUpgrades.Locked(pmc, project, language);
        if (project.Repairs is not null)
        {
            bool everything = project.Repairs == Everything;
            if (!damage.Any(d => everything || d.Kind == project.Repairs)) return SiegeLang.In(language, "locked.nothingToRepair");
            // Not paid for twice: everything while one of the rest is under way, or one of them while everything is.
            if (Repairs.Any(r => r != project && (everything || r.Repairs == Everything) && DoorUpgrades.Progress(pmc, r) != null && !DoorUpgrades.Built(pmc, r)))
                return SiegeLang.In(language, "locked.repairing");
            return null;
        }
        if (project.After is { } after && !DoorUpgrades.Built(pmc, Unlocks.First(u => u.Id == after)))
            return SiegeLang.In(language, "locked.after", Unlocks.First(u => u.Id == after).NameIn(language).ToLowerInvariant());
        if (project.Room is { } room && SiegeRooms.Present && !SiegeRooms.Built(pmc, room))
            return SiegeLang.In(language, "locked.room", SiegeRooms.RoomName(room, language));
        int security = pmc.Hideout?.Areas?.FirstOrDefault(a => a.Type == SPTarkov.Server.Core.Models.Enums.Hideout.HideoutAreas.Security)?.Level ?? 0;
        if (security < project.Security) return SiegeLang.In(language, "locked.security", project.Security);
        return null;
    }

    /// <summary>
    /// Finished repairs: what they repaired is fixed, and they're taken off the profile's improvements so the next time it
    /// breaks it can be repaired again. True if anything changed.
    /// </summary>
    public static bool Settle(PmcData pmc, List<SiegeDamage> damage)
    {
        bool changed = false;
        foreach (var repair in Repairs)
        {
            if (!DoorUpgrades.Built(pmc, repair)) continue;
            damage.RemoveAll(d => repair.Repairs == Everything || d.Kind == repair.Repairs);
            pmc.Hideout!.Improvements!.Remove(repair.Key);
            changed = true;
        }
        return changed;
    }
}

/// <summary>/hideoutsiege/projects: every project, its cost and state, and what's broken. /hideoutsiege/damage: a siege's.</summary>
[Injectable]
public sealed class ProjectsRouter(JsonUtil json, ProfileHelper profiles, SiegeStore store) : StaticRouter(json, [
    // A headless hosting a siege asks for whoever it's hosting for.
    new RouteAction<SiegeEmptyProjectsData>(SiegeIds.RouteProjects, (_, data, session, _, _) =>
    {
        SiegeLang.Said(session.ToString(), data.Language);
        return new ValueTask<string>(Describe(profiles, store, new MongoId(SiegeOwners.Of(session.ToString())), SiegeLang.Of(session.ToString())));
    }),
    // From the tablet out on a raid: whether the shutters come down if they come while you're out.
    new RouteAction<SiegeShuttersData>(SiegeIds.RouteShutters, (_, data, session, _, _) =>
    {
        store.SetShuttersDown(session.ToString(), data.Down);
        return new ValueTask<string>("{}");
    }),
    new RouteAction<SiegeDamageData>(SiegeIds.RouteDamage, (_, data, session, _, _) =>
    {
        // Only for the hideout's owner's own siege: not a practice, not a friend's, not one of your own in the shared hideout.
        string id = session.ToString();
        if (!SiegeOwners.IsGuest(id) && !SiegePlayModes.Spares(id)) store.AddDamage(SharedHideout.StateId(SiegeOwners.Of(id)), data.Damage ?? []);
        return new ValueTask<string>("{}");
    }),
])
{
    private static string Describe(ProfileHelper profiles, SiegeStore store, MongoId session, string language)
    {
        PmcData? pmc = profiles.GetPmcProfile(session);
        SiegeAreas.Give(pmc);
        string kept = SharedHideout.StateId(session.ToString());
        var damage = store.Damage(kept);
        if (pmc != null && SiegeProjects.Settle(pmc, damage)) store.SetDamage(kept, damage);
        if (pmc != null) SiegeTabletItem.Instance?.Deliver(pmc, session);
        var list = SiegeProjects.All.Select(u =>
        {
            var progress = pmc != null ? DoorUpgrades.Progress(pmc, u) : null;
            string state = pmc != null && DoorUpgrades.Built(pmc, u) ? "built" : progress != null ? "building" : "none";
            return new Dictionary<string, object?>
            {
                ["id"] = u.Id, ["name"] = u.NameIn(language), ["description"] = u.DescriptionIn(language), ["security"] = u.Security, ["seconds"] = u.TakesSeconds,
                ["place"] = SiegeRooms.PlaceOf(u), ["repairs"] = u.Repairs, ["order"] = u.Order,
                ["cost"] = SiegeProjects.Cost(u, damage).Select(c => new Dictionary<string, object> { ["template"] = c.Template, ["count"] = c.Count }).ToList(),
                ["state"] = state, ["completeAt"] = progress?.ImproveCompleteTimestamp ?? 0,
                ["locked"] = pmc != null && state == "none" ? SiegeProjects.Locked(pmc, u, damage, language) : null,
            };
        }).ToList();
        return JsonSerializer.Serialize(new Dictionary<string, object> { ["upgrades"] = list, ["damage"] = damage, ["points"] = pmc != null ? SiegeBudget.Points(pmc) : 0, ["rooms"] = SiegeRooms.Present, ["barracks"] = SiegeAreas.Level(pmc, SiegeAreas.Barracks) >= 1 });
    }
}

/// <summary>Defence points: how much you can build with Hideout Interiors' Defences, by your Security level and unlocks.</summary>
public static class SiegeBudget
{
    public static int Points(PmcData pmc)
    {
        int security = pmc.Hideout?.Areas?.FirstOrDefault(a => a.Type == SPTarkov.Server.Core.Models.Enums.Hideout.HideoutAreas.Security)?.Level ?? 0;
        int points = Math.Clamp(security, 0, 3) switch { 0 => 12, 1 => 16, 2 => 22, _ => 28 };
        if (SiegeProjects.Has(pmc, "6a5e6e1e00000000000e0003")) points += 6;
        return points;
    }
}
