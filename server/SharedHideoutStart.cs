using System.Text.RegularExpressions;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Utils;

namespace HideoutSiege.Server;

/// <summary>Going into the shared hideout: what it's to start from, if it's the first time (a player's id, "scratch", or nothing).</summary>
public record SharedEnterData : IRequestData
{
    public string? From { get; init; }
}

/// <summary>A player's own layout files (decorations, rooms, floor plans), under the shared names, for anyone to start the shared hideout from.</summary>
public record SharedOwnFilesData : IRequestData
{
    public Dictionary<string, string>? Files { get; init; }
}

/// <summary>
/// How the shared hideout starts. The first player to go in chooses: a copy of a hideout on the server (their own or someone
/// else's), or a Standard edition's starting hideout. A copy has the stations at their levels, the walls and floor, the front
/// door's upgrades and the siege's own areas; never what's in a station (fuel, filters, graphics cards: real items that stay in
/// the hideout they're in), a craft, or a build that's not finished. Each player's game sends the server its own layouts from
/// the main menu (Hideout Interiors' decorations, Hideout Extensions' rooms and plans, this mod's rooms), so another player's can
/// be copied while they're not here; with them, the sentries' placers. The player whose hideout it is keeps theirs as it was.
/// </summary>
public sealed partial class SharedHideout
{
    private const string Scratch = "scratch";
    private string OwnFolder => System.IO.Path.Combine(folder, "profiles");
    private const int LargestSet = 24 * 1024 * 1024;

    public sealed record StartProfile(string Id, string Name, int Stations, int Levels, bool Layouts, bool Me);
    public sealed record StartChoices(bool Fresh, string By, string From, List<StartProfile> Profiles);

    // Fika's headless has a profile like anyone's, named for it; it's never a player's hideout.
    private static bool IsHeadlessProfile(SPTarkov.Server.Core.Models.Eft.Profile.SptProfile profile) =>
        (profile.ProfileInfo?.Username ?? "").StartsWith("headless_", StringComparison.OrdinalIgnoreCase)
        || (profile.CharacterData?.PmcData?.Info?.Nickname ?? "").StartsWith("headless_", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the shared hideout's still to be started, and the hideouts on the server it could start from.</summary>
    public StartChoices Choices(MongoId session)
    {
        lock (gate)
        {
            if (shared?.Hideout != null) return new StartChoices(false, shared.StartedBy ?? "", shared.CopiedFrom ?? "", []);
        }
        var list = new List<StartProfile>();
        foreach (var (id, profile) in saves.GetProfiles())
        {
            var pmc = profile.CharacterData?.PmcData;
            string name = pmc?.Info?.Nickname ?? "";
            if (pmc?.Hideout?.Areas is not { Count: > 0 } areas || string.IsNullOrEmpty(name) || IsHeadlessProfile(profile) || SiegeOwners.IsHeadless(id.ToString())) continue;
            int stations = areas.Count(a => (a.Level ?? 0) > 0), levels = areas.Sum(a => a.Level ?? 0);
            list.Add(new StartProfile(id.ToString(), name, stations, levels, HasOwnFiles(id.ToString()), id == session));
        }
        // Yours first, then the most built up.
        list = list.OrderByDescending(p => p.Me).ThenByDescending(p => p.Levels).ThenBy(p => p.Name).ToList();
        return new StartChoices(true, "", "", list);
    }

    // ---- each player's own layouts ----

    private static readonly Regex OwnName = new(@"^jrs\.hideout[a-z]+\.[a-z]+\.shared\.json$", RegexOptions.Compiled);

    private string OwnFolderOf(string profileId) => System.IO.Path.Combine(OwnFolder, profileId);

    private bool HasOwnFiles(string profileId)
    {
        try { return Directory.Exists(OwnFolderOf(profileId)) && Directory.GetFiles(OwnFolderOf(profileId), "*.json").Length > 0; }
        catch (Exception) { return false; }
    }

    /// <summary>A player's game sends its own layouts: kept as they are now (one they no longer have goes).</summary>
    public bool KeepOwnFiles(MongoId session, Dictionary<string, string>? files)
    {
        if (files is null || SiegeOwners.IsHeadless(session.ToString()) || profiles.GetPmcProfile(session) is null) return false;
        if (files.Any(f => !OwnName.IsMatch(f.Key) || f.Value is null || f.Value.Length > LargestFile) || files.Sum(f => (long)f.Value.Length) > LargestSet)
        {
            logger.Warning($"[siege] shared: {session}'s layouts weren't kept: a name or size that isn't one of ours.");
            return false;
        }
        try
        {
            string dir = OwnFolderOf(session.ToString());
            Directory.CreateDirectory(dir);
            int written = 0;
            foreach (var (name, content) in files)
            {
                string path = System.IO.Path.Combine(dir, name);
                if (File.Exists(path) && File.ReadAllText(path) == content) continue;
                File.WriteAllText(path + ".saving", content);
                File.Move(path + ".saving", path, true);
                written++;
            }
            int gone = 0;
            foreach (string path in Directory.GetFiles(dir, "*.json"))
                if (!files.ContainsKey(System.IO.Path.GetFileName(path))) { File.Delete(path); gone++; }
            if (written + gone > 0) logger.Info($"[siege] shared: {session}'s own layouts kept: {files.Count} files, {written} changed, {gone} gone.");
            return true;
        }
        catch (Exception e)
        {
            logger.Warning($"[siege] shared: couldn't keep {session}'s layouts: " + e.Message);
            return false;
        }
    }

    // ---- making it ----

    /// <summary>
    /// The shared hideout, made the first time it's needed: a copy of the hideout of the profile asked for, or a Standard edition's
    /// starting hideout ("scratch", or nothing asked). Called under the gate. Made says whether it was made now.
    /// </summary>
    private SharedFile Shared(PmcData forPmc, string? from, string byName, out bool made)
    {
        made = false;
        if (shared?.Hideout != null) return shared;
        made = true;
        // Whatever the last shared hideout had laid out is not this one's.
        ClearSharedFiles();
        if (!string.IsNullOrEmpty(from) && from != Scratch)
        {
            var source = profiles.GetFullProfile(new MongoId(from));
            var pmc = source?.CharacterData?.PmcData;
            if (pmc?.Hideout?.Areas is { Count: > 0 } && source is not null && !IsHeadlessProfile(source))
                return Copy(pmc, from, byName);
            logger.Warning($"[siege] shared: {byName} asked to start from {from}, which has no hideout here: starting from scratch.");
        }
        var file = FromScratch(forPmc);
        file.StartedBy = byName;
        store.SetSentries(Id, []);
        return file;
    }

    private SharedFile Copy(PmcData source, string from, string byName)
    {
        string name = source.Info?.Nickname ?? from;
        var hideout = cloner.Clone(source.Hideout)!;
        hideout.Production = new();
        hideout.MannequinPoses = new();
        hideout.Seed = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        hideout.SptUpdateLastRunTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        // The front door's upgrades and the like that are done; one still being made is left unmade, as a station's build is.
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var improvements = new Dictionary<MongoId, HideoutImprovement>();
        foreach (var (key, progress) in hideout.Improvements ?? new())
            if (progress.Completed == true || (progress.ImproveCompleteTimestamp is long done && done > 0 && done <= now))
                improvements[key] = new HideoutImprovement { Completed = true, ImproveCompleteTimestamp = progress.ImproveCompleteTimestamp };
        hideout.Improvements = improvements;
        int stations = 0, levels = 0;
        foreach (var area in hideout.Areas ?? [])
        {
            // At the level it's at: an upgrade under way isn't copied.
            area.Constructing = false;
            area.CompleteTime = 0;
            area.LastRecipe = null;
            // Its slots kept, empty: what's in them (fuel, filters, graphics cards) is real, and stays in the hideout it's in.
            foreach (var slot in area.Slots ?? []) slot.Items = null;
            if ((area.Level ?? 0) > 0) stations++;
            levels += area.Level ?? 0;
        }
        // Slots as SPT gives a profile's, if that one hadn't all of them.
        GiveSlots(hideout);
        // The siege's own areas, as that hideout has them, if they weren't in it.
        SiegeAreas.Give(new PmcData { Hideout = hideout, Id = new MongoId(), Bonuses = [] }, from);
        // The bonuses its stations give, bar the stash's rows (everyone's stash is their own).
        var bonuses = (source.Bonuses ?? []).Where(b => b.Type != BonusType.StashRows).Select(b => cloner.Clone(b)!).ToList();
        shared = new SharedFile { Version = 1, Hideout = hideout, Bonuses = bonuses, StartedBy = byName, CopiedFrom = name };
        dirty = true;
        int files = CopyOwnFiles(from);
        var placers = store.SentryPlacers(from);
        store.SetSentries(Id, placers);
        logger.Info($"[siege] shared: {byName} started the shared hideout as a copy of {name}'s ({from}): {stations} stations, {levels} levels, {improvements.Count} upgrades, {bonuses.Count} bonuses, {files} layout files, {placers.Count} sentries.");
        return shared;
    }

    // That player's layouts, as their game last sent them, become the shared ones.
    private int CopyOwnFiles(string from)
    {
        int n = 0;
        try
        {
            string dir = OwnFolderOf(from);
            if (!Directory.Exists(dir)) return 0;
            Directory.CreateDirectory(FilesFolder);
            foreach (string path in Directory.GetFiles(dir, "*.json"))
            {
                string name = System.IO.Path.GetFileName(path);
                if (!FileName.IsMatch(name)) continue;
                File.Copy(path, System.IO.Path.Combine(FilesFolder, name), true);
                n++;
            }
        }
        catch (Exception e) { logger.Warning($"[siege] shared: couldn't copy {from}'s layouts: " + e.Message); }
        return n;
    }

    // The layouts of a shared hideout that's not there any more: put aside, not deleted (hideout.json may only have been unreadable).
    private void ClearSharedFiles()
    {
        try
        {
            if (!Directory.Exists(FilesFolder) || Directory.GetFiles(FilesFolder).Length == 0) return;
            string kept = FilesFolder + ".old-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            Directory.Move(FilesFolder, kept);
            logger.Info($"[siege] shared: the last shared hideout's layouts put aside in {System.IO.Path.GetFileName(kept)}.");
        }
        catch (Exception e) { logger.Warning("[siege] shared: couldn't put the last shared hideout's layouts aside: " + e.Message); }
    }
}
