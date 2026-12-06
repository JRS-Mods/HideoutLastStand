using System.Text;
using System.Text.Json;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Utils;

namespace HideoutSiege.Server;

/// <summary>A game inside asking for the shared hideout as it stands, and the changes since the version it last caught up with.</summary>
public record SharedSinceData : IRequestData
{
    public long Since { get; init; }
}

/// <summary>
/// The other players' changes shown as they happen. A game inside hears from the position poll that someone else has changed
/// the shared hideout (<see cref="OthersLatest"/>), asks for it as it stands, and brings its scene up to date with what's
/// different: a station built, upgraded, switched on or fuelled, a craft started or taken, a rack built. It no longer has to
/// load the whole hideout again for that.
/// </summary>
public sealed partial class SharedHideout
{
    // The hideout as last written for a game catching up, the version it was, and when (a craft's progress moves on without a
    // version, so it's only kept a moment).
    private string? liveText;
    private long liveTextVersion = -1, liveTextAt;
    private const long LiveTextFor = 1000;

    /// <summary>
    /// The shared hideout as it stands, for one player inside: in the profile's own form (as the game reads it when it loads),
    /// the racks their inventory has for it, the crafts that are over (taken or cancelled), and the changes after
    /// <paramref name="since"/>. Read between requests, never while one's changing it.
    /// </summary>
    public string HideoutNow(MongoId session, long since)
    {
        if (!inside.TryGetValue(session, out var me)) return JsonSerializer.Serialize(new { Ok = false, NotInside = true });
        var pmc = profiles.GetPmcProfile(session);
        string hideoutText;
        long version;
        List<ChangeNote> changes;
        List<string> over;
        var stashes = new Dictionary<string, object>();
        bool turn = SharedHideoutTurn.Take();
        try
        {
            lock (gate)
            {
                if (shared?.Hideout is not { } hideout) return JsonSerializer.Serialize(new { Ok = false, Why = "none" });
                version = shared.Version;
                changes = recent.Where(c => c.Version > since).ToList();
                // The game reads a station's slots by their place in the list, not their number.
                foreach (var area in hideout.Areas ?? [])
                    if (area.Slots is { Count: > 1 } slots && !InOrder(slots)) slots.Sort((a, b) => (a.LocationIndex ?? 0).CompareTo(b.LocationIndex ?? 0));
                // Written out once for everyone catching up on the same change at about the same time.
                if (liveText != null && liveTextVersion == version && Environment.TickCount64 - liveTextAt < LiveTextFor) hideoutText = liveText;
                else
                {
                    hideoutText = json.Serialize(hideout) ?? "null";
                    (liveText, liveTextVersion, liveTextAt) = (hideoutText, version, Environment.TickCount64);
                }
                // A craft that's been taken stays in the list, done, until the next answer to its taker cleans it up; one that's
                // been cancelled is left as nothing. The cultist circle's "done" is one that's ready to take, so not over.
                over = (hideout.Production ?? new())
                    .Where(p => p.Value is null || (p.Value.InProgress != true && p.Value.SptIsComplete == true && p.Value.AvailableForFinish != true))
                    .Select(p => p.Key.ToString()).ToList();
                // The racks their inventory has (the shared hideout's, and their own kept their own size), with what each one is.
                // Their inventory isn't the shared hideout's, so it can be in the middle of a move of theirs: what can't be read now
                // is read next time.
                try
                {
                    if (pmc?.Inventory?.HideoutAreaStashes is { Count: > 0 } boxes && pmc.Inventory.Items is { } items)
                    {
                        // One look through the inventory (thousands of things) for all of them, not one per rack.
                        var types = new Dictionary<MongoId, string>();
                        foreach (var (type, id) in boxes.ToList()) types[id] = type;
                        foreach (var item in items)
                            if (types.TryGetValue(item.Id, out var type)) stashes[type] = new { Id = item.Id.ToString(), Tpl = item.Template.ToString() };
                    }
                }
                catch (Exception e) { logger.Warning($"[siege] shared: couldn't read {me.Name}'s racks for their update: " + e.Message); stashes.Clear(); }
            }
        }
        finally { if (turn) SharedHideoutTurn.Give(); }
        // The hideout's text goes in as it is: written by the server's own serializer, as in a profile.
        var text = new StringBuilder(hideoutText.Length + 512);
        text.Append("{\"Ok\":true,\"Version\":").Append(version);
        text.Append(",\"Changes\":").Append(JsonSerializer.Serialize(changes));
        text.Append(",\"Over\":").Append(JsonSerializer.Serialize(over));
        text.Append(",\"Stashes\":").Append(JsonSerializer.Serialize(stashes));
        text.Append(",\"Hideout\":").Append(hideoutText).Append('}');
        return text.ToString();
    }

    private static bool InOrder(List<HideoutSlot> slots)
    {
        for (int i = 1; i < slots.Count; i++)
            if ((slots[i - 1].LocationIndex ?? 0) > (slots[i].LocationIndex ?? 0)) return false;
        return true;
    }
}
