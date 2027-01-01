using System.Reflection;
using System.Text.Json;
using SPTarkov.Server.Core.Models.Common;
using ItemHelper = SPTarkov.Server.Core.Helpers.Items.ItemHelper;

namespace HideoutSiege.Server;

/// <summary>
/// blacklist.json, in the mod's folder: what they never take. Not when you lose a siege, not from a hideout nobody defended,
/// and not by the thief. An entry is an item's template id, or a parent's (a base class) for every item of that kind. A gun
/// or armour with something listed fitted to it is left whole. Made as the server starts if it isn't there, and read again
/// whenever it's changed, so there's no restart needed. Made with the Lega Medal and every case in it.
/// </summary>
public static class SiegeBlacklist
{
    private sealed class Saved
    {
        public List<string>? Items { get; set; }
    }

    private const string Fresh = """
        {
          // Items the raiders never take: not when you lose a siege, not from a hideout nobody defended, and not by the thief.
          // Each entry is an item's template id, or a parent's (a base class) to cover every item of that kind, in quotes and
          // separated by commas, for example:
          //   "Items": [ "5c0e874186f7745dc7616606", "5448e54d4bdc2dcc718b4568" ]
          // A gun or armour with something listed fitted to it is left whole. Changes count from the next time anything's
          // taken: no restart needed.
          "Items": [
            // The Lega Medal: hard to come by again.
            "6656560053eaaa7a23349c86",
            // Every case, wallet and organiser (item, THICC, medicine, ammunition, money, documents, key tool, SICC,
            // Holodilnick, junk boxes and the rest), by their parent.
            "5795f317245977243854e041"
          ]
        }
        """;

    private static readonly JsonSerializerOptions Read = new() { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    private static readonly string FilePath = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "", "blacklist.json");
    private static readonly object gate = new();
    private static HashSet<string> ids = [];
    private static List<MongoId> kinds = [];
    private static DateTime readAt = DateTime.MinValue;
    private static Action<string>? info, warn;

    /// <summary>As the server starts: the file's made if it isn't there, and read.</summary>
    public static void Load(Action<string> said, Action<string> warned)
    {
        info = said;
        warn = warned;
        try
        {
            if (!File.Exists(FilePath))
            {
                File.WriteAllText(FilePath, Fresh);
                info($"Hideout Last Stand: made {FilePath}, for items they never take (the Lega Medal and every case, to begin with).");
            }
        }
        catch (Exception e) { warn("Hideout Last Stand: couldn't make blacklist.json: " + e.Message); }
        lock (gate) Refresh(true);
    }

    /// <summary>What's listed, read again if the file's changed since: the template ids, and a test for whether one's covered.</summary>
    public static Func<MongoId, bool> Current(ItemHelper itemHelper)
    {
        HashSet<string> listed;
        List<MongoId> parents;
        lock (gate)
        {
            Refresh(false);
            listed = ids;
            parents = kinds;
        }
        if (listed.Count == 0) return _ => false;
        return template => listed.Contains(template.ToString()) || parents.Any(kind => itemHelper.IsOfBaseclass(template, kind));
    }

    private static void Refresh(bool tell)
    {
        try
        {
            if (!File.Exists(FilePath)) { ids = []; kinds = []; readAt = DateTime.MinValue; return; }
            var changed = File.GetLastWriteTimeUtc(FilePath);
            if (changed == readAt) return;
            readAt = changed;
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(FilePath), Read);
            var good = new HashSet<string>();
            var bad = new List<string>();
            foreach (string entry in saved?.Items ?? [])
            {
                string id = entry?.Trim().ToLowerInvariant() ?? "";
                if (id.Length == 24 && id.All(Uri.IsHexDigit)) good.Add(id);
                else bad.Add(entry ?? "");
            }
            ids = good;
            kinds = good.Select(id => new MongoId(id)).ToList();
            if (bad.Count > 0) warn?.Invoke($"Hideout Last Stand: blacklist.json has {bad.Count} entr{(bad.Count == 1 ? "y" : "ies")} that aren't item ids, left out: {string.Join(", ", bad.Select(b => $"\"{b}\""))}.");
            if (tell || good.Count > 0) info?.Invoke($"Hideout Last Stand: {good.Count} item{(good.Count == 1 ? "" : "s")} (or kinds of item) they never take, from blacklist.json.");
        }
        catch (Exception e)
        {
            // A file that doesn't read keeps what was read last, rather than letting everything be taken.
            warn?.Invoke("Hideout Last Stand: couldn't read blacklist.json, keeping what it said before: " + e.Message);
        }
    }
}
