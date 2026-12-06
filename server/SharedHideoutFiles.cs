using SPTarkov.Server.Core.Models.Common;
using System.Text.RegularExpressions;

namespace HideoutSiege.Server;

/// <summary>
/// The files other mods keep a hideout's layout in on each player's PC (Hideout Interiors' decorations and things, Hideout
/// Extensions' moved areas and floor plans, this mod's rooms), as they are for the shared hideout: the server keeps the latest
/// of each and every game fetches them as it goes in. Last writer wins.
/// </summary>
public sealed partial class SharedHideout
{
    // Only the shared ones, only by these names: nothing else is ever written to the server's folder.
    private static readonly Regex FileName = new(@"^jrs\.hideout[a-z]+\.[a-z]+\.shared\.json$", RegexOptions.Compiled);
    private const int LargestFile = 8 * 1024 * 1024;
    private string FilesFolder => System.IO.Path.Combine(folder, "files");

    /// <summary>
    /// Every shared layout file, by name, with what's in it, and the hideout's version before they were read: the changes after it
    /// are what the game hasn't got (a layout file saved while they're read is told it again, never missed).
    /// </summary>
    public Dictionary<string, string> Files(out long version)
    {
        version = shared?.Version ?? 0;
        var all = new Dictionary<string, string>();
        try
        {
            if (!Directory.Exists(FilesFolder)) return all;
            foreach (string path in Directory.GetFiles(FilesFolder, "*.json"))
            {
                string name = System.IO.Path.GetFileName(path);
                if (FileName.IsMatch(name)) all[name] = File.ReadAllText(path);
            }
        }
        catch (Exception e) { logger.Warning("[siege] shared: couldn't read the layout files: " + e.Message); }
        return all;
    }

    /// <summary>A player's game saved one of them while inside: kept, and the others told there's a change.</summary>
    public bool KeepFile(MongoId session, string? name, string? content)
    {
        if (!inside.TryGetValue(session, out var who) || name is null || content is null || !FileName.IsMatch(name) || content.Length > LargestFile) return false;
        try
        {
            Directory.CreateDirectory(FilesFolder);
            string path = System.IO.Path.Combine(FilesFolder, name);
            if (File.Exists(path) && File.ReadAllText(path) == content) return true;
            File.WriteAllText(path + ".saving", content);
            File.Move(path + ".saving", path, true);
        }
        catch (Exception e)
        {
            logger.Warning($"[siege] shared: couldn't keep {name}: " + e.Message);
            return false;
        }
        lock (gate)
        {
            if (shared is null) return true;
            Note(who.Name, who.ProfileId, "layout", -1);
        }
        logger.Info($"[siege] shared: {who.Name} saved {name} ({content.Length} characters); version {changeVersion}.");
        return true;
    }
}
