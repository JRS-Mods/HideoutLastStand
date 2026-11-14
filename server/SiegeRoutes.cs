using System.Reflection;
using System.Text.Json;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Utils;

namespace HideoutSiege.Server;

public sealed class SiegeConfig
{
    // How often: "Casual" (6 to 12 hours), "Normal" (3 to 8), "Hardcore" (1 to 3), or empty to go by the hours below.
    public string Frequency { get; set; } = "";
    public double MinHoursBetween { get; set; } = 3;
    public double MaxHoursBetween { get; set; } = 8;
    public double HoursAfterDefeat { get; set; } = 2;
    public bool InvadedOnFirstRun { get; set; } = true;
    // Each player's stash box in the siege: how much they can put away for afterwards.
    public int StashBoxColumns { get; set; } = 10;
    public int StashBoxRows { get; set; } = 6;
    // A hideout nobody defends (the defence declined, or the countdown run out during a raid): the share of what the stash,
    // racks and mannequins are worth that they take, before Security (each level keeps a quarter of it safe).
    public double UndefendedSharePercent { get; set; } = 20;
    // Whether an invasion that comes while you're out on a raid costs you that share.
    public bool RaidedWhileAway { get; set; } = true;
}

public sealed class SiegeProfileState
{
    public long NextInvasion { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }
    // The last siege's threat level: who came, and so how much they take if they win.
    public int LastTier { get; set; }
    // And its difficulty: Easy takes one fewer thing, Hard one more, Hardcore two more.
    public int LastDifficulty { get; set; } = 1;
    // The last defeat, for the screen that says what they took: kept until the game's shown it.
    public SiegeDefeatReport? LastDefeat { get; set; }
    // The most waves held in an endless siege.
    public int EndlessBest { get; set; }
    // What sieges have broken that isn't repaired yet.
    public List<SiegeDamage> Damage { get; set; } = [];
    // Guns they've taken, oldest first: one comes back on an attacker's back each siege.
    public List<SiegeStolenGun> Stolen { get; set; } = [];
    // The next invasion's roll, made when it's scheduled, so it can be learned ahead; and the roll you know about.
    public int NextSeed { get; set; }
    public int KnownSeed { get; set; }
    // The thief got away: what he took comes out of the stash once the raid's settled.
    public bool PendingTheft { get; set; }
    // The last sieges, newest last, for the threat board.
    public List<SiegeRecord> History { get; set; } = [];
}

public sealed class SiegeTaken
{
    public string Name { get; set; } = "";
    public double Worth { get; set; }
}

/// <summary>Something of your hideout's they wrecked: what it was, and before and after.</summary>
public sealed class SiegeWrecked
{
    public string Name { get; set; } = "";
    public string Was { get; set; } = "";
    public string Now { get; set; } = "";
}

public sealed class SiegeDefeatReport
{
    // Empty for a lost siege; "declined" or "away" for a hideout nobody defended (nobody hurt, nothing wrecked).
    public string Kind { get; set; } = "";
    // For one nobody defended: the share of what it was all worth they took.
    public double Share { get; set; }
    public List<SiegeTaken> Taken { get; set; } = [];
    public List<SiegeWrecked> Wrecked { get; set; } = [];
    public int Tier { get; set; }
    public int MostTaken { get; set; }
    public double Health { get; set; }
    public double Energy { get; set; }
    public double Hydration { get; set; }
    public int Security { get; set; }
    public int Medstation { get; set; }
    // When it happened: the game shows each defeat once.
    public long When { get; set; }
    public bool Seen { get; set; }
}

public record SiegeResultData : IRequestData
{
    public bool Victory { get; init; }
    public int Tier { get; init; }
    public int Waves { get; init; }
    public int Kills { get; init; }
    // The objectives met ("generator", "intel", "theft", "prisoner", "recovered"), whether the thief got away, who led
    // the last wave and how often they got in.
    public List<string>? Objectives { get; init; }
    public bool Theft { get; init; }
    public string? Leader { get; init; }
    public int Breaches { get; init; }
    // 0 Easy, 1 Normal, 2 Hard, 3 Hardcore (an older game doesn't say: Normal).
    public int Difficulty { get; init; } = 1;
}

public record SiegeEmptyData : IRequestData;

public record SiegeJoinData : IRequestData
{
    // Whose hideout the siege is in, as the player's game knows it.
    public string? Owner { get; init; }
}

/// <summary>
/// Keeps each profile's invasion schedule in the mod's own folder (never in the profile). Holding out pays in what you loot
/// and put away in the siege, not by message.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class SiegeStore(RandomUtil random, ISptLogger<SiegeStore> logger)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string folder = System.IO.Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!;
    private readonly object gate = new();
    private SiegeConfig? config;
    private Dictionary<string, SiegeProfileState>? states;

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private string StatePath => System.IO.Path.Combine(folder, "state.json");

    private SiegeConfig Config
    {
        get
        {
            if (config is not null) return config;
            string path = System.IO.Path.Combine(folder, "config.json");
            try
            {
                if (File.Exists(path)) config = JsonSerializer.Deserialize<SiegeConfig>(File.ReadAllText(path));
                // Written back either way, so settings added since the file was made are in it to change.
                File.WriteAllText(path, JsonSerializer.Serialize(config ?? new SiegeConfig(), Json));
            }
            catch (Exception e) { logger.Warning("Hideout Last Stand: couldn't read config.json, using defaults: " + e.Message); }
            return config ??= new SiegeConfig();
        }
    }

    /// <summary>How big each player's stash box is in the siege: cells across and down.</summary>
    public (int Columns, int Rows) StashBoxSize
    {
        get { lock (gate) return (Math.Clamp(Config.StashBoxColumns, 1, 10), Math.Clamp(Config.StashBoxRows, 1, 100)); }
    }

    private SiegeProfileState Get(string id)
    {
        if (states is null)
        {
            try { states = File.Exists(StatePath) ? JsonSerializer.Deserialize<Dictionary<string, SiegeProfileState>>(File.ReadAllText(StatePath)) : null; }
            catch (Exception e) { logger.Warning("Hideout Last Stand: couldn't read state.json: " + e.Message); }
            states ??= [];
        }
        if (!states.TryGetValue(id, out var state))
        {
            state = new SiegeProfileState { NextInvasion = Config.InvadedOnFirstRun ? 0 : Now + NextGap() };
            states[id] = state;
            Save();
        }
        return state;
    }

    private void Save()
    {
        try { File.WriteAllText(StatePath, JsonSerializer.Serialize(states, Json)); }
        catch (Exception e) { logger.Warning("Hideout Last Stand: couldn't save state.json: " + e.Message); }
    }

    private (double Min, double Max) Hours()
    {
        switch (Config.Frequency?.Trim().ToLowerInvariant())
        {
            case "casual": return (6, 12);
            case "normal": return (3, 8);
            case "hardcore": return (1, 3);
            default: return (Math.Max(0, Config.MinHoursBetween), Math.Max(Config.MinHoursBetween, Config.MaxHoursBetween));
        }
    }

    private int NewSeed() => random.GetInt(1, int.MaxValue - 1);

    /// <summary>You've learned who leads the next attack.</summary>
    public void LearnNext(string id)
    {
        lock (gate)
        {
            var s = Get(id);
            if (s.NextSeed == 0) s.NextSeed = NewSeed();
            s.KnownSeed = s.NextSeed;
            Save();
        }
    }

    /// <summary>Sets whether the thief's haul is waiting to be taken; says whether it was.</summary>
    public bool SetPendingTheft(string id, bool pending)
    {
        lock (gate)
        {
            var s = Get(id);
            bool was = s.PendingTheft;
            s.PendingTheft = pending;
            if (was != pending) Save();
            return was;
        }
    }

    private void Record(SiegeProfileState s, SiegeRecord record)
    {
        record.When = Now;
        s.History.Add(record);
        while (s.History.Count > 30) s.History.RemoveAt(0);
    }

    private long NextGap()
    {
        var (min, max) = Hours();
        return (long)(random.GetDouble(min, max) * 3600);
    }

    public object Status(string id)
    {
        lock (gate)
        {
            var s = Get(id);
            if (s.NextSeed == 0) { s.NextSeed = NewSeed(); Save(); }
            return new { Invaded = Now >= s.NextInvasion, s.NextInvasion, Now, s.Wins, s.Losses, s.EndlessBest, s.NextSeed, Known = s.KnownSeed == s.NextSeed, History = s.History.TakeLast(10).ToList(), Defeat = s.LastDefeat is { Seen: false } ? s.LastDefeat : null };
        }
    }

    public void RecordDefeat(string id, SiegeDefeatReport report)
    {
        lock (gate)
        {
            report.When = Now;
            Get(id).LastDefeat = report;
            Save();
        }
    }

    /// <summary>The game's shown what they took: it's not shown again.</summary>
    public void DefeatSeen(string id)
    {
        lock (gate)
        {
            if (Get(id).LastDefeat is not { } last || last.Seen) return;
            last.Seen = true;
            Save();
        }
    }

    public double UndefendedPercent { get { lock (gate) return Config.UndefendedSharePercent; } }

    public bool IsInvaded(string id)
    {
        lock (gate) return Now >= Get(id).NextInvasion;
    }

    /// <summary>Whether the invasion came after this raid started: while they were out, with nobody home.</summary>
    public bool CameWhileAway(string id, long raidStarted, bool evenIfAlreadyIn = false)
    {
        lock (gate)
        {
            if (!Config.RaidedWhileAway) return false;
            long due = Get(id).NextInvasion;
            return (evenIfAlreadyIn || due > raidStarted) && Now >= due;
        }
    }

    /// <summary>Nobody defended it: what they took is shown, as a defeat is, and the next invasion is on its way.</summary>
    public void Undefended(string id, SiegeDefeatReport report)
    {
        lock (gate)
        {
            var s = Get(id);
            report.When = Now;
            s.LastDefeat = report;
            s.Losses++;
            s.NextInvasion = Now + NextGap();
            s.NextSeed = NewSeed();
            Record(s, new SiegeRecord { Result = report.Kind, Tier = s.LastTier });
            Save();
        }
    }

    public void Trigger(string id)
    {
        lock (gate)
        {
            Get(id).NextInvasion = 0;
            Save();
        }
    }

    public void Finish(MongoId session, SiegeResultData result)
    {
        lock (gate)
        {
            var s = Get(session.ToString());
            s.LastTier = result.Tier;
            s.LastDifficulty = Math.Clamp(result.Difficulty, 0, 3);
            if (result.Victory)
            {
                s.Wins++;
                s.NextInvasion = Now + NextGap();
            }
            else
            {
                s.Losses++;
                s.NextInvasion = Now + (long)(Config.HoursAfterDefeat * 3600);
            }
            s.NextSeed = NewSeed();
            Record(s, new SiegeRecord { Result = result.Victory ? "held" : "lost", Tier = result.Tier, Waves = result.Waves, Kills = result.Kills, Breaches = result.Breaches, Leader = result.Leader ?? "", Objectives = result.Objectives ?? [] });
            Save();
        }
        logger.Info($"Hideout Last Stand: {(result.Victory ? "defended" : "lost")} at tier {result.Tier}, wave {result.Waves}, {result.Kills} kills.");
    }

    public void AddStolen(string id, List<SiegeStolenGun> guns, int most)
    {
        lock (gate)
        {
            var s = Get(id);
            s.Stolen.AddRange(guns);
            while (s.Stolen.Count > most) s.Stolen.RemoveAt(0);
            Save();
        }
    }

    /// <summary>The oldest gun they've kept, now on its way back into a siege.</summary>
    public SiegeStolenGun? TakeStolen(string id)
    {
        lock (gate)
        {
            var s = Get(id);
            if (s.Stolen.Count == 0) return null;
            var gun = s.Stolen[0];
            s.Stolen.RemoveAt(0);
            Save();
            return gun;
        }
    }

    public List<SiegeDamage> Damage(string id)
    {
        lock (gate) return Get(id).Damage.ToList();
    }

    public void SetDamage(string id, List<SiegeDamage> damage)
    {
        lock (gate)
        {
            Get(id).Damage = damage.ToList();
            Save();
        }
    }

    /// <summary>What a siege broke: the front door and a wall once each, every defence they blew up.</summary>
    public void AddDamage(string id, List<SiegeDamage> broke)
    {
        lock (gate)
        {
            var s = Get(id);
            foreach (var d in broke)
            {
                if (d.Kind is "frontdoor" or "wall" && s.Damage.Any(x => x.Kind == d.Kind && Math.Abs(x.X - d.X) + Math.Abs(x.Z - d.Z) < 1)) continue;
                if (d.Kind is "frontdoor" or "wall" or "defence") s.Damage.Add(d);
            }
            Save();
            logger.Info($"Hideout Last Stand: the siege broke {broke.Count} things; {s.Damage.Count} to repair.");
        }
    }

    /// <summary>An endless siege is over, with this many waves held: kept if it's the best yet.</summary>
    public void EndlessOver(string id, int held)
    {
        lock (gate)
        {
            var s = Get(id);
            bool best = held > s.EndlessBest;
            if (best) s.EndlessBest = held;
            Save();
            logger.Info($"Hideout Last Stand: endless siege over, {held} waves held{(best ? ": the best yet" : $" (best {s.EndlessBest})")}.");
        }
    }

    /// <summary>The difficulty of this profile's last siege: 0 Easy to 3 Hardcore.</summary>
    public int LastDifficulty(string id)
    {
        lock (gate) return Get(id).LastDifficulty;
    }

    /// <summary>The threat level of this profile's last siege (2 if it's not known).</summary>
    public int LastTier(string id)
    {
        lock (gate)
        {
            int tier = Get(id).LastTier;
            return tier > 0 ? tier : 2;
        }
    }
}

[Injectable]
public sealed class SiegeRouter(JsonUtil json, SiegeStore store, SiegeRackGear gear, SiegeOwners owners, SiegeUndefended undefended, SiegeObjectives objectives) : StaticRouter(json,
[
    new RouteAction<SiegeEmptyData>(SiegeIds.RouteDecline, (_, _, session, _, _) => new ValueTask<string>(JsonSerializer.Serialize(undefended.Offer(session.ToString())))),
    new RouteAction<SiegeDeclineData>(SiegeIds.RouteDeclined, (_, data, session, _, _) =>
    {
        undefended.Taken(session.ToString(), data.Removed);
        return new ValueTask<string>("{}");
    }),
    new RouteAction<SiegeModeData>(SiegeIds.RouteMode, (_, data, session, _, _) =>
    {
        SiegePlayModes.Set(session.ToString(), data.Mode);
        return new ValueTask<string>("{}");
    }),
    new RouteAction<SiegeGearData>(SiegeIds.RouteGear, (_, data, session, _, _) =>
    {
        // A practice is put back as it was: nothing to settle.
        if (SiegePlayModes.IsPractice(session.ToString())) return new ValueTask<string>("{}");
        gear.Finish(new MongoId(SiegeOwners.Of(session.ToString())), data);
        return new ValueTask<string>("{}");
    }),
    new RouteAction<SiegeJoinData>(SiegeIds.RouteJoin, (_, data, session, _, _) =>
    {
        int box = SiegeOwners.Join(session.ToString(), data.Owner);
        gear.Opened(session.ToString());
        return new ValueTask<string>(JsonSerializer.Serialize(new { Box = box }));
    }),
    new RouteAction<SiegeEmptyData>(SiegeIds.RouteState, (_, _, session, _, _) => new ValueTask<string>(JsonSerializer.Serialize(store.Status(session.ToString())))),
    new RouteAction<SiegeEmptyData>(SiegeIds.RouteDefeatSeen, (_, _, session, _, _) =>
    {
        store.DefeatSeen(session.ToString());
        return new ValueTask<string>("{}");
    }),
    new RouteAction<SiegeEmptyData>(SiegeIds.RouteTrigger, (_, _, session, _, _) =>
    {
        store.Trigger(session.ToString());
        return new ValueTask<string>("{}");
    }),
    new RouteAction<SiegeResultData>(SiegeIds.RouteResult, (_, data, session, _, _) =>
    {
        // The result is the hideout's owner's, whichever game says it first (they may have died and gone): never a
        // headless's that hosted it, and a friend who came to help says it for the owner, not themselves.
        if (!SiegeOwners.IsHeadless(session.ToString()))
        {
            string owner = SiegeOwners.SiegeOf(session.ToString());
            if (SiegeOwners.Finished(owner, data.Victory))
            {
                // Your own siege doesn't count towards your invasions. Endless keeps your best, and what's in the stash
                // boxes if you leave standing; practice keeps nothing.
                if (SiegePlayModes.IsEndless(owner))
                {
                    store.EndlessOver(owner, data.Victory ? data.Waves : Math.Max(0, data.Waves - 1));
                    gear.Settle(owner, data.Victory);
                }
                else if (!SiegePlayModes.IsPractice(owner))
                {
                    store.Finish(new MongoId(owner), data);
                    gear.Settle(owner, data.Victory);
                    objectives.Settle(new MongoId(owner), data);
                }
            }
        }
        return new ValueTask<string>("{}");
    }),
    new RouteAction<SiegeLayoutData>(SiegeIds.RouteLayout, (_, data, session, _, _) =>
    {
        owners.Keep(session.ToString(), data);
        return new ValueTask<string>("{}");
    }),
    new RouteAction<SiegeEmptyData>(SiegeIds.RouteOwner, (_, _, session, _, _) =>
        new ValueTask<string>(owners.Owner(session.ToString()) is { } owner ? JsonSerializer.Serialize(owner) : "{}")),
]);
