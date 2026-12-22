using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Cloners;

namespace HideoutSiege.Server;

/// <summary>What's kept of the shared hideout on disk.</summary>
public sealed class SharedFile
{
    public long Version { get; set; }
    public Hideout? Hideout { get; set; }
    public List<Bonus>? Bonuses { get; set; }
    // Who started it, and whose hideout it began as a copy of (empty: from scratch).
    public string? StartedBy { get; set; }
    public string? CopiedFrom { get; set; }
    // Everyone who's been in (profile ids): their things on its racks and stands are shown to the others (SharedHideoutRacks).
    public List<string>? Members { get; set; }
}

/// <summary>
/// The Shared Hideout: one hideout every player on the server can go into, kept in the mod's own folder (shared/hideout.json),
/// never in anyone's profile. A player who goes in has their own hideout put aside and the shared one put in its place, as
/// their profile's Hideout, so the game's own hideout requests (build, upgrade, craft, fuel) just work on it, and the same
/// object is every player's inside, so what one does is there for the rest. Their racks, stash and skills stay theirs. When
/// they leave (or the game closes, or a raid starts) their own hideout is put back and their profile saved.
///
/// Saving's the careful part: while someone's inside, their profile is never written to disk (a prefix on the server's save
/// skips it), so the file always has their own hideout. If the server dies partway they lose only that visit's personal
/// changes, never their hideout.
/// </summary>
[Injectable(InjectionType.Singleton, TypePriority = OnLoadOrder.PostLoad + 54)]
public sealed partial class SharedHideout(SaveServer saves, ProfileHelper profiles, ICloner cloner, HideoutTable hideoutTable, GlobalTable globalTable, JsonUtil json, MailSendService mail,
    SiegeStore store, SPTarkov.Server.Core.Routers.EventOutputHolder outputs, SPTarkov.Server.Core.Helpers.Items.ItemHelper itemHelper, HttpResponseUtil http, ISptLogger<SharedHideout> logger) : IOnLoad
{
    public const string Id = "shared";
    private const string Mechanic = "5a7c2eca46aef81a7ca2145d", Stash = "5811ce772459770e9e5f9532";

    /// <summary>One player who's inside: what was theirs, put aside, and where they are in the shared hideout now.</summary>
    internal sealed class Inside
    {
        public MongoId Session;
        public string Name = "", ProfileId = "", Aid = "";
        public Hideout? Hideout;
        public List<Bonus>? Bonuses;
        public Dictionary<string, MongoId> Stashes = new();
        public Dictionary<MongoId, MongoId> Templates = new();
        public MongoId? StashItem, StashTemplate, CustomisationStash;
        // The containers the shared hideout made in their inventory (a rack built by someone else).
        public HashSet<MongoId> Made = new();
        // What was in their inventory as they went in (so a container that's theirs is never taken out).
        public HashSet<MongoId> HadItems = new();
        // Their own stash-size and similar bonuses, kept while the shared ones are on.
        public HashSet<MongoId> KeepIds = new();
        public long LastBeat;
    }

    private static SharedHideout? instance;
    private static bool patched;
    private readonly object gate = new();
    private readonly ConcurrentDictionary<MongoId, Inside> inside = new();
    private SharedFile? shared;
    private bool dirty;
    private long lastTick;
    private Timer? timer;
    private string folder = "";
    private string FilePath => System.IO.Path.Combine(folder, "hideout.json");
    private string PersonalFolder => System.IO.Path.Combine(folder, "personal");

    // The latest change by anyone inside: who, what, where.
    private long changeVersion;
    private string changeBy = "", changeById = "", changeWhat = "";
    private int changeArea = -1;

    internal static SharedHideout? Instance => instance;
    private ISptLogger<SharedHideout> Log => logger;
    internal void Warn(string line) => logger.Warning(line);

    /// <summary>A hideout request answered with an error, the way the server's own refusals are (the game shows it and undoes the change).</summary>
    internal ItemEventRouterResponse Refusal(MongoId session, ItemEventRouterResponse? output, string text) =>
        http.AppendErrorToOutput(output ?? outputs.GetOutput(session), text);
    private SiegeStore Store => store;
    private ProfileHelper Profiles => profiles;
    private SaveServer Saves => saves;

    /// <summary>Whether it's safe to use: the save guard is in. Without it a profile could be written with the shared hideout in it.</summary>
    public static bool Ready => patched;

    public static bool IsInside(string session) => instance is { } me && me.inside.ContainsKey(new MongoId(session));

    /// <summary>Whether there's a shared hideout yet (someone's started one): it has invasions of its own.</summary>
    public static bool Exists => Ready && instance is { } me && me.shared != null;

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        instance = this;
        try
        {
            folder = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!, "shared");
            Directory.CreateDirectory(PersonalFolder);
            // A visit the server never saw the end of: the profile on disk is their own hideout (it's never saved while they're in).
            foreach (string stale in Directory.GetFiles(PersonalFolder, "*.json"))
            {
                logger.Warning($"[siege] shared: {System.IO.Path.GetFileNameWithoutExtension(stale)} was inside when the server stopped: their profile on disk is their own hideout, nothing to put back.");
                try { File.Delete(stale); } catch (Exception) { }
            }
            LoadShared();
            patched = Patch();
            logger.Info(patched
                ? "[siege] shared: the Shared Hideout is ready."
                : "[siege] shared: the Shared Hideout is OFF: the guard that keeps your hideout out of your profile couldn't be put in.");
            timer = new Timer(_ => Every(), null, 10000, 10000);
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Closing();
        }
        catch (Exception e) { patched = false; logger.Warning("[siege] shared: couldn't start: " + e); }
        return Task.CompletedTask;
    }

    // ---- patches ----

    private bool Patch()
    {
        var harmony = new Harmony("jrs.hideoutsiege.server.shared");
        // The one that matters: a profile with someone inside is never saved. Nothing's allowed without it.
        var save = AccessTools.Method(typeof(SaveServer), nameof(SaveServer.SaveProfileAsync));
        if (save is null || save.GetParameters().Length != 2 || save.GetParameters()[0].Name != "sessionID") { logger.Warning("[siege] shared: SaveProfileAsync isn't what was expected."); return false; }
        harmony.Patch(save, prefix: new HarmonyMethod(typeof(SharedHideout), nameof(SkipSave)));
        // Mods that save and then read the file back to be sure (PIT Fireteams paying for a hire) get the profile as it stands.
        var read = AccessTools.Method(typeof(FileUtil), nameof(FileUtil.ReadFile), [typeof(string)]);
        if (read is not null) harmony.Patch(read, prefix: new HarmonyMethod(typeof(SharedHideout), nameof(ReadOwnFile)));
        else logger.Warning("[siege] shared: no FileUtil.ReadFile to patch: a mod that checks its saves will fail inside.");
        // Then the rest, each one needed too: a hideout that ticks once, one that notices changes, and one that's left in time.
        var tick = AccessTools.Method(typeof(HideoutHelper), nameof(HideoutHelper.UpdatePlayerHideout));
        if (tick is null) { logger.Warning("[siege] shared: no UpdatePlayerHideout to patch."); return false; }
        harmony.Patch(tick, prefix: new HarmonyMethod(typeof(SharedHideout), nameof(MayTick)));
        int handlers = 0;
        foreach (var method in typeof(SPTarkov.Server.Core.Callbacks.HideoutCallbacks).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            var args = method.GetParameters();
            if (args.Length < 3 || args[0].ParameterType != typeof(PmcData) || method.ReturnType.Name != "ValueTask`1") continue;
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(SharedHideout), nameof(NotLocked)), postfix: new HarmonyMethod(typeof(SharedHideout), nameof(HideoutRequest)));
            // One at a time, for those inside: the shared hideout's one object, changed by one request at once and saved between them.
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(SharedHideoutTurn), nameof(SharedHideoutTurn.Prefix)) { priority = Priority.First },
                finalizer: new HarmonyMethod(typeof(SharedHideoutTurn), nameof(SharedHideoutTurn.Finalizer)));
            handlers++;
        }
        if (handlers == 0) { logger.Warning("[siege] shared: found no hideout requests to watch."); return false; }
        var start = AccessTools.Method(typeof(SPTarkov.Server.Core.Services.InRaid.LocationLifecycleService), "StartLocalRaidAsync");
        if (start is not null) harmony.Patch(start, prefix: new HarmonyMethod(typeof(SharedHideout), nameof(RaidStarting)));
        else logger.Warning("[siege] shared: no raid start to patch: leaving is left to the game.");
        var logout = AccessTools.Method(typeof(SPTarkov.Server.Core.Callbacks.GameCallbacks), "GameLogout");
        if (logout is not null) harmony.Patch(logout, prefix: new HarmonyMethod(typeof(SharedHideout), nameof(LoggingOut)));
        var begin = AccessTools.Method(typeof(SPTarkov.Server.Core.Controllers.GameController), "GameStart");
        if (begin is not null) harmony.Patch(begin, prefix: new HarmonyMethod(typeof(SharedHideout), nameof(GameStarting)));
        // Anything put on a rack or a stand, or taken off one, comes through here (with every other item request): the racks are
        // looked at again then, not ten times a second for each player inside.
        var itemEvent = AccessTools.Method(typeof(SPTarkov.Server.Core.DI.Routing.ItemEventRouter), "HandleItemEvent");
        if (itemEvent is not null) harmony.Patch(itemEvent, prefix: new HarmonyMethod(typeof(SharedHideout), nameof(ItemEvent)));
        else
        {
            racksLiveUntil = long.MaxValue;
            logger.Warning("[siege] shared: no item requests to watch: the racks are looked at twice a second.");
        }
        if (!PatchSiege(harmony)) logger.Warning("[siege] shared: no raid end to patch: a siege of the shared hideout won't put anyone back after it.");
        logger.Info($"[siege] shared: watching {handlers} hideout requests.");
        return true;
    }

    private static bool SkipSave(MongoId sessionID, ref Task<long> __result)
    {
        if (instance is null || !instance.inside.ContainsKey(sessionID)) return true;
        __result = Task.FromResult(0L);
        return false;
    }

    // The save above is skipped, so a mod that saves and then reads user/profiles/<id>.json back to check it (PIT Fireteams:
    // "Saved player money does not match the transaction") would find the file as it was when they went in. While they're
    // inside, it reads what the save would have written: the profile as it stands. Nothing's written; the file keeps their own
    // hideout, and the visit's changes go to disk when they leave, as everything else does.
    private static bool ReadOwnFile(string path, ref string __result)
    {
        if (instance is not { } me || me.inside.IsEmpty || string.IsNullOrEmpty(path) || !path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return true;
        if (me.OwnFileText(path) is not { } text) return true;
        __result = text;
        return false;
    }

    private string? OwnFileText(string path)
    {
        try
        {
            string? folder = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(path)?.TrimEnd('/', '\\'));
            if (!string.Equals(folder, "profiles", StringComparison.OrdinalIgnoreCase)) return null;
            string name = System.IO.Path.GetFileNameWithoutExtension(path);
            foreach (var session in inside.Keys)
                if (session.ToString() == name) return saves.GetProfile(session) is { } profile ? json.Serialize(profile) : null;
        }
        catch (Exception e) { logger.Warning("[siege] shared: couldn't hand over a profile being read: " + e.Message); }
        return null;
    }

    // Everyone inside shares one hideout: only one of them has it run each tick, or crafts and fuel would go faster the more there were.
    private static bool MayTick(MongoId sessionId)
    {
        if (instance is not { } me || !me.inside.ContainsKey(sessionId)) return true;
        lock (me.gate)
        {
            long now = Environment.TickCount64;
            // A player's own request (collecting a craft, say) always has it brought up to date first; it's the server's timed
            // run over every profile that's held to once per 3 s.
            if (SharedHideoutTurn.InRequest) { me.lastTick = now; me.dirty = true; return true; }
            if (now - me.lastTick < 3000) return false;
            me.lastTick = now;
            me.dirty = true;
            return true;
        }
    }

    // After a hideout request by someone inside. One that was refused (another player's station) or that the server turned down
    // (its warnings grew) changed nothing: the others aren't told of it, and don't fetch the hideout for it.
    private static void HideoutRequest(MethodBase __originalMethod, object[] __args, int __state)
    {
        try
        {
            if (instance is null || __state == Refused || __args.Length < 3 || __args[0] is not PmcData pmc) return;
            if (__state >= 0 && Warnings(__args) > __state) return;
            var session = SessionOf(__args);
            if (session.IsEmpty || !instance.inside.TryGetValue(session, out var who)) return;
            instance.Changed(who, pmc, __originalMethod.Name, AreaOf(__args[1]));
        }
        catch (Exception e) { instance?.Log.Warning("[siege] shared: couldn't note a hideout change: " + e.Message); }
    }

    // A hideout request's player: the session id among its arguments.
    private static MongoId SessionOf(object[] args)
    {
        foreach (var arg in args) if (arg is MongoId id) return id;
        return default;
    }

    // The station a hideout request is for (-1: none), by its AreaType, looked up once per kind of request.
    private static readonly ConcurrentDictionary<Type, PropertyInfo?> areaTypes = new();

    private static int AreaOf(object? request)
    {
        if (request is null) return -1;
        var property = areaTypes.GetOrAdd(request.GetType(), t => t.GetProperty("AreaType"));
        return property?.GetValue(request) is { } type ? Convert.ToInt32(type) : -1;
    }

    // How many warnings the request's answer has so far (one batch of actions shares it): one more after it, and it failed.
    private static int Warnings(object[] args)
    {
        foreach (var arg in args) if (arg is ItemEventRouterResponse output) return output.Warnings?.Count ?? 0;
        return -2;
    }

    private static void RaidStarting(MongoId sessionId, SPTarkov.Server.Core.Models.Eft.Match.StartLocalRaidRequestData request)
    {
        if (instance is null || !instance.inside.ContainsKey(sessionId)) return;
        // A siege of the shared hideout (its invasion, or a practice or endless of it) is the one raid they go into while
        // still inside (the swap's put back after it).
        bool siege = string.Equals(request?.Location, SiegeIds.LocationId, StringComparison.OrdinalIgnoreCase);
        if (siege && SiegePlayModes.InSharedHideout(sessionId.ToString())) return;
        instance.Leave(sessionId, "a raid is starting");
    }

    private static void LoggingOut(MongoId sessionID) => instance?.Leave(sessionID, "the game's closing", false);

    // A game that's just started has no business inside: it's the same player's game restarted without a proper logout.
    private static void GameStarting(MongoId sessionId)
    {
        // Not a game that's still talking to us: its heartbeat's within the last few seconds.
        if (instance is { } me && me.inside.TryGetValue(sessionId, out var one) && DateTimeOffset.UtcNow.ToUnixTimeSeconds() - one.LastBeat < 15) return;
        instance?.Leave(sessionId, "the game started again");
    }

    // ---- the shared hideout itself ----

    private void LoadShared()
    {
        try
        {
            if (File.Exists(FilePath)) shared = json.Deserialize<SharedFile>(File.ReadAllText(FilePath));
        }
        catch (Exception e)
        {
            string kept = FilePath + ".unreadable-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            try { File.Copy(FilePath, kept, true); } catch (Exception) { }
            logger.Warning($"[siege] shared: couldn't read hideout.json (kept as {System.IO.Path.GetFileName(kept)}): " + e.Message);
            shared = null;
        }
        if (shared?.Hideout?.Areas != null) logger.Info($"[siege] shared: the shared hideout is loaded: {shared.Hideout.Areas.Count} areas, version {shared.Version}.");
        // One started from scratch before the slots were given it has none.
        int slots = GiveSlots(shared?.Hideout);
        if (slots > 0)
        {
            dirty = true;
            logger.Info($"[siege] shared: the shared hideout had no room for fuel, filters and the like: {slots} slots given it, as SPT gives a profile's.");
        }
    }

    /// <summary>
    /// The slots SPT gives every profile's areas when it checks the profile at login (ProfileFixerService.AddHideoutEliteSlots),
    /// which the shared hideout never goes through: without them nothing can be put in the generator, water collector, air
    /// filter, bitcoin farm, rest space or cultist circle ("slot cannot be found"), while the game thinks it has been. The same
    /// counts SPT gives, elite Hideout Management's extra included, as SPT gives it everyone. Returns how many were missing.
    /// </summary>
    private int GiveSlots(Hideout? hideout)
    {
        if (hideout?.Areas == null) return 0;
        var elite = globalTable.Configuration?.SkillsSettings?.HideoutManagement?.EliteSlots;
        return Slots(hideout, HideoutAreas.Generator, 6 + (int)(elite?.Generator?.Slots ?? 0))
            + Slots(hideout, HideoutAreas.RestSpace, 1)
            + Slots(hideout, HideoutAreas.WaterCollector, 1 + (int)(elite?.WaterCollector?.Slots ?? 0))
            + Slots(hideout, HideoutAreas.AirFilteringUnit, 3 + (int)(elite?.AirFilteringUnit?.Slots ?? 0))
            + Slots(hideout, HideoutAreas.BitcoinFarm, 50 + (int)(elite?.BitcoinFarm?.Slots ?? 0))
            + Slots(hideout, HideoutAreas.CircleOfCultists, 1);
    }

    private static int Slots(Hideout hideout, HideoutAreas type, int count)
    {
        var area = hideout.Areas!.FirstOrDefault(a => a.Type == type);
        if (area == null) return 0;
        area.Slots ??= [];
        int added = 0;
        for (int i = 0; i < count; i++)
        {
            if (area.Slots.Any(s => s.LocationIndex == i)) continue;
            area.Slots.Add(new HideoutSlot { LocationIndex = i });
            added++;
        }
        return added;
    }

    /// <summary>A shared hideout from scratch: the starting hideout of a new Standard edition profile.</summary>
    private SharedFile FromScratch(PmcData forPmc)
    {
        // Always a Standard edition's start, whoever's first in: a Developer or Edge of Darkness edition starts with stations
        // built, and the shared hideout is one the players build up together.
        string edition = "Standard";
        var template = profiles.GetProfileTemplateForSide(edition, "usec");
        var made = template?.Character is { } character ? cloner.Clone(character) : null;
        var hideout = made?.Hideout is { } h ? h : cloner.Clone(forPmc.Hideout)!;
        // A starting hideout: nothing in production or being built, the areas at the levels a new profile has.
        hideout.Production = new();
        hideout.Improvements = new();
        hideout.MannequinPoses ??= new();
        hideout.Seed = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        hideout.SptUpdateLastRunTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var area in hideout.Areas ?? [])
        {
            area.Constructing = false;
            area.CompleteTime = 0;
            area.Slots = [];
            area.LastRecipe = null;
        }
        GiveSlots(hideout);
        var start = new PmcData { Hideout = hideout, Id = new MongoId(), Bonuses = [] };
        SiegeAreas.Give(start, Id);
        shared = new SharedFile { Version = 1, Hideout = hideout, Bonuses = made?.Bonuses is { } b ? b.ToList() : [] };
        dirty = true;
        logger.Info($"[siege] shared: made the shared hideout from the {edition} starting hideout: {hideout.Areas?.Count ?? 0} areas.");
        return shared;
    }

    private void SaveShared()
    {
        SharedFile? now;
        lock (gate)
        {
            if (shared?.Hideout == null) return;
            dirty = false;
            now = shared;
            now.Version = Math.Max(now.Version, changeVersion);
        }
        try
        {
            Directory.CreateDirectory(folder);
            // Written between requests, never while one's changing it.
            string text;
            bool turn = SharedHideoutTurn.Take();
            try { text = json.Serialize(now, true) ?? throw new InvalidOperationException("couldn't write the shared hideout"); }
            finally { if (turn) SharedHideoutTurn.Give(); }
            string next = FilePath + ".saving";
            File.WriteAllText(next, text);
            File.Move(next, FilePath, true);
        }
        catch (Exception e) { dirty = true; logger.Warning("[siege] shared: couldn't save hideout.json: " + e.Message); }
    }

    // Every ten seconds: the shared hideout saved if it's changed, and anyone who's gone quiet taken out.
    private void Every()
    {
        try
        {
            if (dirty) SaveShared();
            ExpireLocks();
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var one in inside.Values.ToList())
                if (now - one.LastBeat > 90) Leave(one.Session, "their game's gone quiet");
        }
        catch (Exception e) { logger.Warning("[siege] shared: " + e.Message); }
    }

    // The server's closing: everyone put back and their profiles saved by hand (the server's own save skipped them while they were in).
    private void Closing()
    {
        try
        {
            var ids = inside.Keys.ToList();
            foreach (var id in ids) Leave(id, "the server's closing", false);
            SaveShared();
            foreach (var id in ids) saves.SaveProfileAsync(id).GetAwaiter().GetResult();
        }
        catch (Exception) { }
    }

    // ---- going in and out ----

    // Made: "copy" or "scratch" if this call started the shared hideout, else empty. By and From: who started it, and from whose.
    public sealed record EnterResult(bool Ok, string Why, long Version, List<string> Inside, string Aid, string Made = "", string By = "", string From = "");

    public EnterResult Enter(MongoId session, string? from = null)
    {
        if (!patched || !Store.SharedHideoutOn) return new EnterResult(false, "off", 0, [], "");
        RacksMayHaveChanged();
        if (SiegeOwners.IsHeadless(session.ToString())) return new EnterResult(false, "headless", 0, [], "");
        var full = profiles.GetFullProfile(session);
        var pmc = full?.CharacterData?.PmcData;
        if (pmc?.Hideout is null || pmc.Inventory is null) return new EnterResult(false, "noprofile", 0, [], "");
        lock (gate)
        {
            var file = Shared(pmc, from, pmc.Info?.Nickname ?? session.ToString(), out bool made);
            string madeHow = made ? (string.IsNullOrEmpty(file.CopiedFrom) ? Scratch : "copy") : "";
            if (!inside.TryGetValue(session, out var me))
            {
                me = new Inside
                {
                    Session = session, ProfileId = session.ToString(), Name = pmc.Info?.Nickname ?? session.ToString(), Aid = (full?.ProfileInfo?.Aid ?? 0).ToString(),
                    Hideout = pmc.Hideout, Bonuses = pmc.Bonuses,
                    Stashes = new Dictionary<string, MongoId>(pmc.Inventory.HideoutAreaStashes ?? new()),
                    StashItem = pmc.Inventory.Stash, CustomisationStash = pmc.Inventory.HideoutCustomizationStashId,
                };
                foreach (var item in pmc.Inventory.Items ?? []) me.HadItems.Add(item.Id);
                foreach (var id in me.Stashes.Values)
                    if (pmc.Inventory.Items?.FirstOrDefault(i => i.Id == id) is { } box) me.Templates[id] = box.Template;
                if (me.StashItem is { } stashId && pmc.Inventory.Items?.FirstOrDefault(i => i.Id == stashId) is { } stash) me.StashTemplate = stash.Template;
                foreach (var b in pmc.Bonuses ?? []) if (b.Type == BonusType.StashRows) me.KeepIds.Add(b.Id);
                // Put in the register before anything's changed: from here on their profile's never saved.
                inside[session] = me;
                WriteMarker(me);
            }
            me.LastBeat = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            pmc.Hideout = file.Hideout;
            Member(me.ProfileId);
            Dress(me, pmc);
            logger.Info($"[siege] shared: {me.Name} ({session}) went into the shared hideout; {inside.Count} inside.");
            return new EnterResult(true, "", file.Version, Names(), me.Aid, madeHow, file.StartedBy ?? "", file.CopiedFrom ?? "");
        }
    }

    // The shared bonuses on, with the player's own stash rows kept, and the containers the shared hideout has that they don't.
    private void Dress(Inside me, PmcData pmc)
    {
        var bonuses = new List<Bonus>(shared!.Bonuses ?? []);
        foreach (var b in me.Bonuses ?? []) if (me.KeepIds.Contains(b.Id) && bonuses.All(x => x.Id != b.Id)) bonuses.Add(b);
        pmc.Bonuses = bonuses;
        pmc.Inventory!.HideoutAreaStashes ??= new();
        foreach (var area in shared.Hideout!.Areas ?? [])
        {
            if ((area.Level ?? 0) < 1 || area.Type == HideoutAreas.Stash) continue;
            var db = hideoutTable.Areas.FirstOrDefault(a => a.Type == area.Type);
            if (db?.Stages is null || !db.Stages.TryGetValue((area.Level ?? 0).ToString(), out var stage) || stage.Container is not { } container || container.IsEmpty) continue;
            string key = ((int)area.Type).ToString();
            if (pmc.Inventory.HideoutAreaStashes.TryGetValue(key, out var had))
            {
                // One the shared hideout made them, the rack since upgraded by someone else: the bigger rack's theirs too, as it
                // is for whoever upgraded it (their own racks stay their own size: KeepOwnRacks).
                if (me.Made.Contains(had) && pmc.Inventory.Items!.FirstOrDefault(i => i.Id == had) is { } made)
                {
                    if (made.Template != container) made.Template = container;
                    Mannequins(pmc, area.Type, had, made.Template);
                }
                continue;
            }
            pmc.Inventory.HideoutAreaStashes[key] = db.Id;
            var item = pmc.Inventory.Items!.FirstOrDefault(i => i.Id == db.Id);
            if (item is null)
            {
                pmc.Inventory.Items!.Add(new Item { Id = db.Id, Template = container });
                me.Made.Add(db.Id);
                // What they'd left in it last time, and a stand's mannequins.
                PutBack(me, pmc, db.Id);
                Mannequins(pmc, area.Type, db.Id, container);
            }
            else if (!me.Templates.ContainsKey(db.Id)) me.Templates[db.Id] = item.Template;
        }
    }

    /// <summary>A player leaves: their own hideout put back, their profile saved. True if they were inside.</summary>
    public bool Leave(MongoId session, string why, bool save = true)
    {
        Inside? me;
        RacksMayHaveChanged();
        lock (gate)
        {
            if (!inside.TryGetValue(session, out me)) return false;
            var pmc = profiles.GetPmcProfile(session);
            if (pmc is null) logger.Warning($"[siege] shared: {me.Name} has no profile to put back to.");
            else
            {
                // Their own hideout first, whatever else goes wrong: it's what must never be saved as the shared one.
                try
                {
                    // What they did in there stays: the shared bonuses as they stand.
                    TakeBonuses(me, pmc);
                }
                catch (Exception e) { logger.Warning($"[siege] shared: couldn't note {me.Name}'s bonuses: " + e.Message); }
                pmc.Hideout = me.Hideout;
                pmc.Bonuses = me.Bonuses;
                try
                {
                    if (pmc.Inventory != null)
                    {
                        var items = pmc.Inventory.Items ?? [];
                        if (me.StashItem is { } stashId && me.StashTemplate is { } tpl && items.FirstOrDefault(i => i.Id == stashId) is { } stash) stash.Template = tpl;
                        pmc.Inventory.HideoutCustomizationStashId = me.CustomisationStash;
                        foreach (var (id, template) in me.Templates)
                            if (items.FirstOrDefault(i => i.Id == id) is { } box) box.Template = template;
                        // Containers this visit made (a rack built in the shared hideout): out, and what's in them set aside for next time.
                        foreach (var (key, box) in pmc.Inventory.HideoutAreaStashes ?? new())
                            if (!me.Stashes.ContainsValue(box) && !me.HadItems.Contains(box)) me.Made.Add(box);
                        SetAside(me, pmc);
                        pmc.Inventory.HideoutAreaStashes = new Dictionary<string, MongoId>(me.Stashes);
                    }
                }
                catch (Exception e) { logger.Warning($"[siege] shared: trouble putting {me.Name}'s racks back: " + e); }
            }
            // Only now is their profile one that can be saved again.
            inside.TryRemove(session, out _);
            spots.TryRemove(session, out _);
            DropLocks(session);
            try { File.Delete(System.IO.Path.Combine(PersonalFolder, session + ".json")); } catch (Exception) { }
            logger.Info($"[siege] shared: {me.Name} ({session}) left the shared hideout ({why}); {inside.Count} still inside.");
        }
        if (inside.IsEmpty) SaveShared();
        if (save) _ = saves.SaveProfileAsync(session);
        return true;
    }

    // Containers the shared hideout made in their inventory (a rack someone else built): taken out, and what they put in them sent by
    // message. Only when what's in them can't be set aside (SetAside).
    private void Rescue(Inside me, PmcData pmc)
    {
        if (me.Made.Count == 0) return;
        var items = pmc.Inventory!.Items!;
        foreach (var box in me.Made)
        {
            if (me.Stashes.ContainsValue(box) || me.HadItems.Contains(box) || items.All(i => i.Id != box)) continue;
            var inBox = Below(items, box.ToString());
            if (inBox.Count == 0) { items.RemoveAll(i => i.Id == box); continue; }
            // Sent as copies first; only once the message has gone are they (and the rack) taken out. If it can't go, the rack and
            // what's in it stay in the profile untouched, to try again next time: nothing's ever left without a place.
            var sent = inBox.Select(i => cloner.Clone(i)!).ToList();
            foreach (var item in sent)
                if (item.ParentId == box.ToString()) { item.ParentId = null; item.SlotId = null; item.Location = null; }
            sent = Unwrapped(sent);
            // Nothing but empty mannequins: nothing to send.
            if (sent.Count == 0) { foreach (var item in inBox) items.Remove(item); items.RemoveAll(i => i.Id == box); continue; }
            try
            {
                mail.SendDirectNpcMessageToPlayer(me.Session, Mechanic, MessageType.MessageWithItems, SiegeLang.T(me.Session.ToString(), "shared.mail.rescued"), sent, 604800);
            }
            catch (Exception e)
            {
                logger.Warning($"[siege] shared: couldn't send {me.Name} the {inBox.Count} things in a shared rack; they stay where they are for now: " + e.Message);
                continue;
            }
            foreach (var item in inBox) items.Remove(item);
            items.RemoveAll(i => i.Id == box);
            logger.Info($"[siege] shared: {inBox.Count} things {me.Name} put in a shared rack sent to them by message.");
        }
    }

    // Everything inside this one, by parent.
    private static List<Item> Below(List<Item> items, string parent) => Below(Children(items), parent);

    // Each item's children, by their parent's id, in the inventory's order: one pass through it, rather than one for each thing
    // found under something.
    private static Dictionary<string, List<Item>> Children(List<Item> items)
    {
        var children = new Dictionary<string, List<Item>>();
        foreach (var item in items)
        {
            if (item?.ParentId is not { } parent) continue;
            if (!children.TryGetValue(parent, out var list)) children[parent] = list = new List<Item>();
            list.Add(item);
        }
        return children;
    }

    // Everything under this parent, nearest first, each thing once (even in an inventory whose parents go round in a circle).
    private static List<Item> Below(Dictionary<string, List<Item>> children, string parent)
    {
        var found = new List<Item>();
        var seen = new HashSet<string> { parent };
        var queue = new Queue<string>();
        queue.Enqueue(parent);
        while (queue.Count > 0)
            if (children.TryGetValue(queue.Dequeue(), out var under))
                foreach (var item in under)
                {
                    string id = item.Id.ToString();
                    if (!seen.Add(id)) continue;
                    found.Add(item);
                    queue.Enqueue(id);
                }
        return found;
    }

    private void WriteMarker(Inside me)
    {
        try
        {
            Directory.CreateDirectory(PersonalFolder);
            // Only that they're in: their own hideout is the profile on disk, which isn't written while they are.
            File.WriteAllText(System.IO.Path.Combine(PersonalFolder, me.Session + ".json"),
                JsonSerializer.Serialize(new { Profile = me.ProfileId, me.Name, Since = DateTime.UtcNow, Areas = me.Hideout?.Areas?.ToDictionary(a => ((int)a.Type).ToString(), a => a.Level ?? 0) }));
        }
        catch (Exception e) { logger.Warning("[siege] shared: couldn't note that " + me.Name + " is inside: " + e.Message); }
    }

    private List<string> Names() => inside.Values.OrderBy(i => i.Name).Select(i => i.Name).ToList();

    // ---- changes ----

    // After a hideout request by someone inside: the shared bonuses and containers brought up to date for everyone, and the change noted.
    private void Changed(Inside who, PmcData pmc, string what, int area)
    {
        lock (gate)
        {
            KeepOwnRacks(who, pmc);
            TakeBonuses(who, pmc);
            foreach (var other in inside.Values)
                if (other != who && profiles.GetPmcProfile(other.Session) is { } theirs) Dress(other, theirs);
            Dress(who, pmc);
            Note(who.Name, who.ProfileId, what, area);
        }
        logger.Info($"[siege] shared: {who.Name}: {what}{(area >= 0 ? " (area " + area + ")" : "")}; version {changeVersion}.");
    }

    /// <summary>One change to the shared hideout: its version, whose it was ("" for none of theirs: a siege), what and where.</summary>
    internal sealed record ChangeNote(long Version, string ById, string What, int Area);

    // The latest changes, for a game bringing its scene up to date to see whose they were and what kind (a layout file's can't be
    // shown without loading the hideout again).
    private readonly List<ChangeNote> recent = new();
    private const int Remembered = 256;

    // A change noted: the version moves on, and who did what is kept. Called with the gate held.
    private void Note(string by, string byId, string what, int area)
    {
        shared!.Version++;
        changeVersion = shared.Version;
        changeBy = by;
        changeById = byId;
        changeWhat = what;
        changeArea = area;
        dirty = true;
        recent.Add(new ChangeNote(changeVersion, byId, what, area));
        if (recent.Count > Remembered) recent.RemoveRange(0, recent.Count - Remembered);
    }

    // The latest change by anyone but this player (0: none remembered).
    private long OthersLatest(string profileId)
    {
        lock (gate)
        {
            for (int i = recent.Count - 1; i >= 0; i--)
                if (recent[i].ById != profileId) return recent[i].Version;
        }
        return 0;
    }

    // A rack or stand is one item in every profile (the area's id), so building it up in the shared hideout would make the player's
    // own one bigger, and putting the old size back as they leave would strand what they'd put in the new slots. Their own stays its
    // own size, inside as well.
    private void KeepOwnRacks(Inside who, PmcData pmc)
    {
        var items = pmc.Inventory?.Items;
        if (items is null) return;
        foreach (var own in who.Stashes.Values)
            if (who.Templates.TryGetValue(own, out var template) && items.FirstOrDefault(i => i.Id == own) is { } box && box.Template != template)
            {
                logger.Info($"[siege] shared: {who.Name}'s own {box.Template} kept as it was ({template}).");
                box.Template = template;
            }
    }

    // What they've done to the bonuses is the shared hideout's, bar their own stash rows.
    private void TakeBonuses(Inside who, PmcData pmc)
    {
        if (shared is null || pmc.Bonuses is null) return;
        shared.Bonuses = pmc.Bonuses.Where(b => !who.KeepIds.Contains(b.Id)).ToList();
    }
}

/// <summary>
/// Hideout requests from players inside the shared hideout take turns: they all change the same object, and two at once (the
/// server answers requests side by side) could leave its lists half-changed. The save waits its turn too.
/// </summary>
internal static class SharedHideoutTurn
{
    private static readonly SemaphoreSlim turn = new(1, 1);
    [ThreadStatic] private static bool inRequest;

    /// <summary>Whether this thread is answering a hideout request from someone inside.</summary>
    internal static bool InRequest => inRequest;

    internal static bool Take()
    {
        if (turn.Wait(TimeSpan.FromSeconds(10))) return true;
        SharedHideout.Instance?.Warn("[siege] shared: a hideout request waited 10 s for its turn: going ahead anyway.");
        return false;
    }

    internal static void Give() => turn.Release();

    internal static void Prefix(object[] __args, out bool __state)
    {
        __state = false;
        foreach (var arg in __args)
            if (arg is MongoId id)
            {
                if (SharedHideout.IsInside(id.ToString())) { __state = Take(); inRequest = true; }
                return;
            }
    }

    internal static Exception? Finalizer(Exception? __exception, bool __state)
    {
        inRequest = false;
        if (__state) Give();
        return __exception;
    }
}
