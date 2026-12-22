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
    public double MinHoursBetween { get; set; } = 4;
    public double MaxHoursBetween { get; set; } = 12;
    public bool InvadedOnFirstRun { get; set; } = false;
    // Each player's stash box in the siege: how much they can put away for afterwards.
    public int StashBoxColumns { get; set; } = 10;
    public int StashBoxRows { get; set; } = 40;
    // A hideout nobody defends (the defence declined, or the countdown run out during a raid): the share of what the stash,
    // racks and mannequins are worth that they take, before Security (each level keeps a quarter of it safe).
    public double UndefendedSharePercent { get; set; } = 20;
    // Whether an invasion that comes while you're out on a raid costs you that share.
    public bool RaidedWhileAway { get; set; } = false;
    // How the siege plays, for every siege on this server, whoever hosts it (a Fika headless included). Each game asks as
    // the raid starts, and the menu has them with each player's invasion status.
    // "Easy", "Normal", "Hard" or "Hardcore": how big the waves are, how well they shoot, and how much they take if they win.
    public string Difficulty { get; set; } = "Normal";
    // In seconds: from waking up to the door blowing (anywhere from half of it to all of it, if it varies), the break
    // between waves, and the time to loot after the last.
    public double SecondsToPrepare { get; set; } = 60;
    public bool PreparationTimeVaries { get; set; } = false;
    public double SecondsBetweenWaves { get; set; } = 180;
    public double SecondsToLootAfterWinning { get; set; } = 600;
    // How many attackers are in at once (the rest wait their turn), and in co-op how much bigger each wave is for every
    // player after the first.
    public int AttackersAtOnce { get; set; } = 5;
    public int BiggerWavesPerExtraPlayerPercent { get; set; } = 80;
    // Parts of the siege that can be turned off.
    public bool SiegeEvents { get; set; } = true;
    public bool Objectives { get; set; } = true;
    public bool SmarterAttackers { get; set; } = true;
    public bool Reinforcements { get; set; } = true;
    // PIT Fireteams teammates hold posts by the front door instead of following.
    public bool TeammatesHoldPosts { get; set; } = true;
    // Shutters: the charges it takes to bring one down, the charges each wave brings, how long one takes to roll, and
    // whether they all drop when a camera sees an attacker (with the camera alarm built).
    public int ChargesToBlowAShutter { get; set; } = 1;
    public int BreachingChargesAWave { get; set; } = 4;
    public double SecondsForAShutterToRoll { get; set; } = 2;
    public bool ShuttersDropOnAlarm { get; set; } = true;
    // With Fika: the Shared Hideout, one hideout everyone on the server shares (its button on the main menu). Off, nobody
    // can go in, whatever their game says.
    public bool SharedHideout { get; set; } = false;
    // The sieges players start themselves from the menu: Practice (nothing at risk) and Endless (wave after wave). Off, its
    // button's gone from everyone's menu and the server refuses it.
    public bool PracticeSieges { get; set; } = true;
    public bool EndlessSieges { get; set; } = true;
    // Losing a siege (your own hideout's, or the shared one's): whether a station or the front door's upgrade is knocked
    // down a level, and whether they take things from the stash, weapon racks and mannequins.
    public bool DowngradeStationsOnDefeat { get; set; } = false;
    public bool StealFromStashOnDefeat { get; set; } = true;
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
    // The one on an attacker's back in the siege under way, until it's said how that went: kept if he never came or got
    // away, gone if he was killed (it's on his body). One a siege never reported on goes back with the rest.
    public SiegeStolenGun? StolenOut { get; set; }
    // The next invasion's roll, made when it's scheduled, so it can be learned ahead; and the roll you know about.
    public int NextSeed { get; set; }
    public int KnownSeed { get; set; }
    // The thief got away: what he took comes out of the stash once the raid's settled.
    public bool PendingTheft { get; set; }
    // The last sieges, newest last, for the threat board.
    public List<SiegeRecord> History { get; set; } = [];
    // Shutters set (from the tablet) to come down if they come while you're out.
    public bool ShuttersDown { get; set; }
    // The siege's hideout areas as they stand (levels, anything being built), kept here rather than in the profile, so the
    // profile has nothing in it the game doesn't know once the mod's taken out.
    public string? Areas { get; set; }
    // Who put each sentry down in this hideout: decoration id -> the placer's profile id.
    public Dictionary<string, string> Sentries { get; set; } = [];
    // How many of Surveillance's levels Mechanic has written to this player about (the first comes with a radio).
    public int SurveillanceTold { get; set; }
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
    // The server's set so that losing takes nothing from the stash (StashSafe), or knocks nothing down a level (LevelsSafe).
    public bool StashSafe { get; set; }
    public bool LevelsSafe { get; set; }
    public double Health { get; set; }
    public double Energy { get; set; }
    public double Hydration { get; set; }
    public int Security { get; set; }
    public int Medstation { get; set; }
    // When it happened: the game shows each defeat once.
    public long When { get; set; }
    public bool Seen { get; set; }
    // The shared hideout's fall: who defended it (each has a report of their own, which says the same and what they lost,
    // so this one isn't shown to them), and who else has seen it. Each player sees it once.
    public List<string> Defenders { get; set; } = [];
    public List<string> SeenBy { get; set; } = [];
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
    // The one with your stolen gun: "" if he never came, "alive" if he's still standing, "down" if he was killed (an older
    // game doesn't say: taken as killed, as it was before).
    public string? Carrier { get; init; }
}

public record SiegeEmptyData : IRequestData;

public record SiegeHelloData : IRequestData
{
    // The language the asking game is in: what the server says to that player from then on is in it.
    public string? Language { get; init; }
}

public record SiegeJoinData : IRequestData
{
    // Whose hideout the siege is in, as the player's game knows it.
    public string? Owner { get; init; }
}

/// <summary>
/// Item ids in state.json (the stolen guns), written as the id itself. Without this, System.Text.Json wrote each one as
/// {"IsEmpty":false} and read it back as a brand new id, so after a restart a stolen gun's parts and templates were lost.
/// That form still reads, as an empty id, so the gun it's in can be dropped.
/// </summary>
public sealed class SiegeStateId : System.Text.Json.Serialization.JsonConverter<MongoId>
{
    public override MongoId Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String && reader.GetString() is { Length: 24 } text) return new MongoId(text);
        reader.Skip();
        return default;
    }

    public override void Write(Utf8JsonWriter writer, MongoId value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
}

/// <summary>The settings file, made (or brought up to date) as the server starts, and blacklist.json.</summary>
[Injectable(TypePriority = OnLoadOrder.PostLoad + 44)]
public sealed class SiegeConfigLoader(SiegeStore store, ISptLogger<SiegeConfigLoader> logger) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        store.LoadConfig();
        // And the items they never take, beside it.
        SiegeBlacklist.Load(text => logger.Info(text), text => logger.Warning(text));
        return Task.CompletedTask;
    }
}

/// <summary>
/// Keeps each profile's invasion schedule in the mod's own folder (never in the profile). Holding out pays in what you loot
/// and put away in the siege, not by message.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class SiegeStore(RandomUtil random, ISptLogger<SiegeStore> logger)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new SiegeStateId() } };
    private readonly string folder = System.IO.Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!;
    private readonly object gate = new();
    private SiegeConfig? config;
    private Dictionary<string, SiegeProfileState>? states;

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private string StatePath => System.IO.Path.Combine(folder, "state.json");

    private string ConfigPath => System.IO.Path.Combine(folder, "config.json");

    /// <summary>
    /// As the server starts: config.json read, and written with every setting there is. Until something asked for a
    /// setting (a game asking about its siege), there wasn't one to change on a server that had just been given the mod.
    /// </summary>
    public void LoadConfig()
    {
        bool had = File.Exists(ConfigPath);
        lock (gate) _ = Config;
        if (File.Exists(ConfigPath)) logger.Info($"Hideout Last Stand: settings {(had ? "read from" : "written to")} {ConfigPath}.");
    }

    private SiegeConfig Config
    {
        get
        {
            if (config is not null) return config;
            string path = ConfigPath;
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

    /// <summary>Whether the Shared Hideout's on (config.json): off, nobody can go in.</summary>
    public bool SharedHideoutOn { get { lock (gate) return Config.SharedHideout; } }

    /// <summary>Whether players can start a siege of their own of this kind (config.json): "practice" or "endless".</summary>
    public bool OwnSiegeOn(string? mode)
    {
        lock (gate) return mode switch { SiegePlayModes.Practice => Config.PracticeSieges, SiegePlayModes.Endless => Config.EndlessSieges, _ => true };
    }

    /// <summary>Whether losing a siege knocks a station (or the front door's upgrade) down a level.</summary>
    public bool DowngradeOnDefeat { get { lock (gate) return Config.DowngradeStationsOnDefeat; } }

    /// <summary>Whether losing a siege costs things from the stash, weapon racks and mannequins.</summary>
    public bool StealOnDefeat { get { lock (gate) return Config.StealFromStashOnDefeat; } }

    /// <summary>How the siege plays (config.json), within what the siege can work with. The game's SiegeRules reads it.</summary>
    public object Rules
    {
        get
        {
            lock (gate)
            {
                var c = Config;
                int difficulty = (c.Difficulty?.Trim().ToLowerInvariant()) switch { "easy" => 0, "hard" => 2, "hardcore" => 3, _ => 1 };
                return new
                {
                    Difficulty = difficulty,
                    Prepare = Math.Clamp(c.SecondsToPrepare, 10, 300),
                    VaryPrep = c.PreparationTimeVaries,
                    BetweenWaves = Math.Clamp(c.SecondsBetweenWaves, 0, 600),
                    Loot = Math.Clamp(c.SecondsToLootAfterWinning, 10, 900),
                    AttackersAtOnce = Math.Clamp(c.AttackersAtOnce, 1, 20),
                    MorePerPlayer = Math.Clamp(c.BiggerWavesPerExtraPlayerPercent, 0, 200),
                    c.SiegeEvents,
                    c.Objectives,
                    c.SmarterAttackers,
                    c.Reinforcements,
                    TeammatesHold = c.TeammatesHoldPosts,
                    ShutterCharges = Math.Clamp(c.ChargesToBlowAShutter, 1, 5),
                    ChargesPerWave = Math.Clamp(c.BreachingChargesAWave, 1, 20),
                    ShutterSeconds = Math.Clamp(c.SecondsForAShutterToRoll, .5, 8),
                    AlarmShutters = c.ShuttersDropOnAlarm,
                    SharedButton = c.SharedHideout,
                    Practice = c.PracticeSieges,
                    Endless = c.EndlessSieges,
                };
            }
        }
    }

    private SiegeProfileState Get(string id)
    {
        if (states is null)
        {
            try { states = File.Exists(StatePath) ? JsonSerializer.Deserialize<Dictionary<string, SiegeProfileState>>(File.ReadAllText(StatePath), Json) : null; }
            catch (Exception e)
            {
                // Kept aside, not written over: it holds everyone's sieges and the areas they've built.
                string kept = StatePath + ".unreadable-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                try { File.Copy(StatePath, kept, true); } catch (Exception) { kept = null!; }
                logger.Warning("Hideout Last Stand: couldn't read state.json" + (kept != null ? $" (kept as {System.IO.Path.GetFileName(kept)})" : "") + ": " + e.Message);
            }
            states ??= [];
            // Stolen guns saved before ids were written properly can't be put back together: they're let go.
            int lost = 0;
            static bool Broken(SiegeStolenGun g) => g.Items is null || g.Items.Count == 0 || g.Items.Any(i => i.Id.IsEmpty || i.Template.IsEmpty);
            foreach (var s in states.Values)
            {
                lost += s.Stolen?.RemoveAll(Broken) ?? 0;
                if (s.StolenOut is { } gun && Broken(gun)) { s.StolenOut = null; lost++; }
            }
            if (lost > 0) logger.Warning($"Hideout Last Stand: {lost} stolen gun(s) in state.json were saved by an earlier version without their item ids, and can't come back.");
        }
        if (!states.TryGetValue(id, out var state))
        {
            // The shared hideout is never invaded the moment it's first looked at.
            state = new SiegeProfileState { NextInvasion = Config.InvadedOnFirstRun && id != SharedHideout.Id ? 0 : Now + NextGap(null) };
            states[id] = state;
            Save();
        }
        return state;
    }

    private void Save()
    {
        // Written beside it and then swapped in: the server stopped partway through a save never leaves half a file.
        try
        {
            string next = StatePath + ".saving";
            File.WriteAllText(next, JsonSerializer.Serialize(states, Json));
            File.Move(next, StatePath, true);
        }
        catch (Exception e) { logger.Warning("Hideout Last Stand: couldn't save state.json: " + e.Message); }
    }

    // The hours between invasions, as the server's set them: the same for every hideout.
    private (double Min, double Max) Hours(SiegeProfileState? s)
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

    /// <summary>Someone put a sentry (a decoration, by its id) down in this hideout.</summary>
    public void SentryPlaced(string hideout, string decor, string placer)
    {
        lock (gate)
        {
            var s = Get(hideout);
            if (s.Sentries.TryGetValue(decor, out var was) && was == placer) return;
            s.Sentries[decor] = placer;
            Save();
        }
    }

    /// <summary>Sentries that are gone from this hideout: their records go too.</summary>
    public int SentriesGone(string hideout, IEnumerable<string> decor)
    {
        lock (gate)
        {
            var s = Get(hideout);
            int n = decor.Count(s.Sentries.Remove);
            if (n > 0) Save();
            return n;
        }
    }

    /// <summary>Who put each sentry in this hideout down (a copy).</summary>
    public Dictionary<string, string> SentryPlacers(string hideout)
    {
        lock (gate) return new Dictionary<string, string>(Get(hideout).Sentries);
    }

    /// <summary>A hideout's sentry placers, all at once (the shared hideout starting as a copy of another, or from scratch).</summary>
    public void SetSentries(string hideout, Dictionary<string, string> placers)
    {
        lock (gate)
        {
            Get(hideout).Sentries = new Dictionary<string, string>(placers);
            Save();
        }
    }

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

    private long NextGap(SiegeProfileState? s)
    {
        var (min, max) = Hours(s);
        return (long)(max > min ? random.GetDouble(min, max) * 3600 : min * 3600);
    }

    /// <summary>
    /// The invasions of <paramref name="id"/> (theirs, or the shared hideout's). In the shared hideout, a defeat of its that they
    /// defended shows their own report (<paramref name="player"/>'s): what was taken from them, which the shared one can't say.
    /// </summary>
    public object Status(string id, string? player = null)
    {
        lock (gate)
        {
            var s = Get(id);
            if (s.NextSeed == 0) { s.NextSeed = NewSeed(); Save(); }
            var defeat = s.LastDefeat is { Seen: false } ? s.LastDefeat : null;
            if (player != null && player != id)
            {
                // The shared hideout's: its defenders see their own report of that fall (once); anyone else sees its own, once.
                var own = Get(player).LastDefeat is { Seen: false } o ? o : null;
                var shared = s.LastDefeat;
                if (own != null && shared != null && SameFall(own, shared)) defeat = own;
                else if (shared is { Seen: false } && !shared.Defenders.Contains(player) && !shared.SeenBy.Contains(player)) defeat = shared;
                else defeat = null;
            }
            return new { Invaded = Now >= s.NextInvasion, s.NextInvasion, Now, s.Wins, s.Losses, s.EndlessBest, s.ShuttersDown, s.NextSeed, Known = s.KnownSeed == s.NextSeed, History = s.History.TakeLast(10).ToList(), Defeat = defeat };
        }
    }

    /// <summary>Only when <paramref name="id"/>'s next invasion is, or that it's being invaded now: nothing's changed by asking.</summary>
    public object Brief(string id)
    {
        lock (gate)
        {
            var s = Get(id);
            return new { Invaded = Now >= s.NextInvasion, s.NextInvasion };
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

    // A defender's own report of the shared hideout's fall is written as their raid ends, the shared one as the siege is lost:
    // moments apart, either way round.
    private static bool SameFall(SiegeDefeatReport own, SiegeDefeatReport shared) => Math.Abs(own.When - shared.When) <= 600;

    /// <summary>
    /// The game's shown <paramref name="player"/> what they took: it's not shown again. In the shared hideout
    /// (<paramref name="state"/> is its), its fall is marked seen by them alone, and their own report of it with it.
    /// </summary>
    public void DefeatSeen(string state, string player)
    {
        lock (gate)
        {
            var own = Get(player).LastDefeat;
            if (state != player)
            {
                var shared = Get(state).LastDefeat;
                if (shared != null && !shared.SeenBy.Contains(player)) shared.SeenBy.Add(player);
                // Only theirs of the same fall: one of their own hideout's still waits for the menu.
                if (own is { Seen: false } && shared != null && SameFall(own, shared)) own.Seen = true;
            }
            else if (own is { Seen: false }) own.Seen = true;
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
            s.NextInvasion = Now + NextGap(s);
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

    public void Finish(MongoId session, SiegeResultData result) => Finish(session.ToString(), result);

    public void Finish(string id, SiegeResultData result)
    {
        lock (gate)
        {
            var s = Get(id);
            s.LastTier = result.Tier;
            s.LastDifficulty = Math.Clamp(result.Difficulty, 0, 3);
            if (result.Victory) s.Wins++;
            else s.Losses++;
            // Held or lost, the next one's a random time between the server's least and most hours apart.
            s.NextInvasion = Now + NextGap(s);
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

    /// <summary>The oldest gun they've kept, now on its way back into a siege (kept aside until the siege says how it went).</summary>
    public SiegeStolenGun? TakeStolen(string id)
    {
        lock (gate)
        {
            var s = Get(id);
            // One still out from a siege that never said how it went (the game closed): theirs again, first in line.
            bool changed = PutBackOut(s);
            if (s.Stolen.Count == 0)
            {
                if (changed) Save();
                return null;
            }
            var gun = s.Stolen[0];
            s.Stolen.RemoveAt(0);
            s.StolenOut = gun;
            Save();
            return gun;
        }
    }

    /// <summary>
    /// How it went for the one who brought a stolen gun back: killed, it's on his body for you to take, and gone from here;
    /// never came, or got away, and they've still got it.
    /// </summary>
    public void StolenSettled(string id, bool carrierDown)
    {
        lock (gate)
        {
            var s = Get(id);
            if (s.StolenOut is null) return;
            string name = s.StolenOut.Name;
            if (carrierDown) s.StolenOut = null;
            else PutBackOut(s);
            Save();
            logger.Info(carrierDown ? $"Hideout Last Stand: the one with the {name} was killed: it's yours to take off him." : $"Hideout Last Stand: the {name} wasn't taken back: they keep it for another siege.");
        }
    }

    private static bool PutBackOut(SiegeProfileState s)
    {
        if (s.StolenOut is null) return false;
        s.Stolen.Insert(0, s.StolenOut);
        s.StolenOut = null;
        return true;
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

    public string? Areas(string id)
    {
        lock (gate) return Get(id).Areas;
    }

    public void SetAreas(string id, string? areas)
    {
        lock (gate)
        {
            var s = Get(id);
            if (s.Areas == areas) return;
            s.Areas = areas;
            Save();
        }
    }

    /// <summary>
    /// This player's to be told about Surveillance up to <paramref name="level"/>: marked so, and how far they'd been told
    /// before (in one go, so two asking at once can't both tell them).
    /// </summary>
    public int TellSurveillance(string id, int level)
    {
        lock (gate)
        {
            var s = Get(id);
            int told = s.SurveillanceTold;
            if (level <= told) return told;
            s.SurveillanceTold = level;
            Save();
            return told;
        }
    }

    public bool ShuttersDown(string id)
    {
        lock (gate) return Get(id).ShuttersDown;
    }

    public void SetShuttersDown(string id, bool down)
    {
        lock (gate)
        {
            Get(id).ShuttersDown = down;
            Save();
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
        // A practice or endless the server has switched off: the game's told, and doesn't start.
        if (!store.OwnSiegeOn(data.Mode)) return new ValueTask<string>("{\"Refused\":true,\"Off\":true}");
        SiegePlayModes.Set(session.ToString(), data.Mode, data.InShared == true);
        // A siege of the shared hideout from someone who isn't in it (the server put them out): the game's told, and doesn't start.
        bool refused = (data.Mode == SiegePlayModes.Shared && !SiegePlayModes.IsShared(session.ToString()))
            || (data.InShared == true && !SiegePlayModes.OwnInShared(session.ToString()));
        return new ValueTask<string>(refused ? "{\"Refused\":true}" : "{}");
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
    new RouteAction<SiegeHelloData>(SiegeIds.RouteState, (_, data, session, _, _) =>
    {
        string me = session.ToString();
        SiegeLang.Said(me, data.Language);
        // Inside the shared hideout, it's that one's invasions you see; with it, the other hideout's next invasion (your own
        // inside it, the shared one's outside), so the menu shows both without going into either.
        bool inside = SharedHideout.IsInside(me);
        var answer = JsonSerializer.SerializeToNode(store.Status(SharedHideout.StateId(me), me))!.AsObject();
        if (inside || SharedHideout.Exists) answer["Other"] = JsonSerializer.SerializeToNode(store.Brief(inside ? me : SharedHideout.Id));
        answer["OtherShared"] = !inside;
        answer["Rules"] = JsonSerializer.SerializeToNode(store.Rules);
        return new ValueTask<string>(answer.ToJsonString());
    }),
    new RouteAction<SiegeEmptyData>(SiegeIds.RouteDefeatSeen, (_, _, session, _, _) =>
    {
        // Inside the shared hideout, its fall (seen by them alone) and their own report of it; outside, their own.
        store.DefeatSeen(SharedHideout.StateId(session.ToString()), session.ToString());
        return new ValueTask<string>("{}");
    }),
    // Asked by each game as a siege starts (a Fika headless too, which has no hideout of its own to ask about).
    new RouteAction<SiegeEmptyData>(SiegeIds.RouteRules, (_, _, _, _, _) => new ValueTask<string>(JsonSerializer.Serialize(store.Rules))),
    new RouteAction<SiegeEmptyData>(SiegeIds.RouteTrigger, (_, _, session, _, _) =>
    {
        store.Trigger(SharedHideout.StateId(session.ToString()));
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
                // The stolen gun that came back this siege, whatever kind of siege it was.
                store.StolenSettled(owner, data.Carrier is null or "down");
                // Your own siege doesn't count towards your invasions. Endless keeps your best, and what's in the stash
                // boxes if you leave standing; practice keeps nothing.
                if (SiegePlayModes.IsShared(owner))
                {
                    // The shared hideout's: its own invasions and losses, and each player in it paid as usual.
                    store.Finish(SharedHideout.Id, data);
                    gear.Settle(owner, data.Victory);
                    objectives.Settle(new MongoId(owner), data, SiegeOwners.PlayersOf(owner), SharedHideout.Id);
                    if (!data.Victory) SharedHideout.Overrun(data.Tier, session.ToString(), SiegeOwners.PlayersOf(owner));
                }
                else if (SiegePlayModes.IsEndless(owner))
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
