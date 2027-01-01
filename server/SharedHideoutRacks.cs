using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums.Hideout;

namespace HideoutSiege.Server;

/// <summary>
/// The shared hideout's weapon racks and gear stands, as everyone sees them. Each player's things on them are their own (in their
/// profile, or set aside while they're out: SharedHideoutKept), but everyone else is shown them, and a place someone's using is
/// theirs: a mannequin someone's dressed, or the rack cells a gun of theirs covers. Their games show the others' things as copies
/// that can't be touched, and won't put anything of yours where someone else's is. In a siege of the shared hideout, every
/// member's things come in, as the host's own do (SiegeRackGear), and whatever's taken goes from whoever's it was.
/// </summary>
public sealed partial class SharedHideout
{
    internal static readonly HideoutAreas[] RackAreas = { HideoutAreas.WeaponStand, HideoutAreas.WeaponStandSecondary, HideoutAreas.EquipmentPresetsStand };

    /// <summary>One player's things on the shared hideout's racks and stands, by area: each thing on it with what's in or on it.</summary>
    internal sealed class RackKit
    {
        public string Owner = "", Name = "";
        public readonly Dictionary<HideoutAreas, List<Item>> Areas = new();
        // The id of the container each area's things are in (their parent).
        public readonly Dictionary<HideoutAreas, string> Boxes = new();
    }

    private List<RackKit>? kitsCache;
    private long kitsAt, kitsSignature;
    // Looked at twice a second at most while things may be changing; once they've settled, only every few seconds (in case of a
    // change that didn't come through a request: a profile edited by hand, say).
    private const long KitsFor = 500, KitsQuietFor = 10000, MayChangeFor = 3000;
    // Until when the racks may be changing (Environment.TickCount64): a request that can move things, someone going in or out,
    // a raid's end. Without the requests to watch, always.
    private long racksLiveUntil;

    /// <summary>Something that can change what's on the racks or stands has just happened: they're looked at again for a few seconds.</summary>
    internal void RacksMayHaveChanged()
    {
        long until = Environment.TickCount64 + MayChangeFor;
        if (Interlocked.Read(ref racksLiveUntil) < until) Interlocked.Exchange(ref racksLiveUntil, until);
    }

    // Any item request (moving something onto a rack, taking it off, and much else).
    private static void ItemEvent() => instance?.RacksMayHaveChanged();

    /// <summary>
    /// Everyone who's been in the shared hideout, and what they have on its racks and stands now. Each player's game asks for its
    /// signature ten times a second, so it's only looked at again after something that could change it.
    /// </summary>
    internal List<RackKit> RackKits()
    {
        lock (gate)
        {
            long now = Environment.TickCount64, age = now - kitsAt;
            if (kitsCache != null && (age < KitsFor || (age < KitsQuietFor && kitsAt > Interlocked.Read(ref racksLiveUntil)))) return kitsCache;
            var members = new List<string>(shared?.Members ?? new List<string>());
            foreach (var one in inside.Values) if (!members.Contains(one.ProfileId)) members.Add(one.ProfileId);
            var kits = new List<RackKit>();
            foreach (string member in members)
            {
                try { if (KitOf(member) is { } kit) kits.Add(kit); }
                catch (Exception e) { logger.Warning($"[siege] shared: couldn't look at {member}'s racks: " + e.Message); }
            }
            kitsCache = kits;
            kitsAt = Environment.TickCount64;
            kitsSignature = Signature(kits);
            return kits;
        }
    }

    /// <summary>Changes whenever anyone's things on the racks or stands do: each game fetches the view again when it does.</summary>
    internal long RacksSignature()
    {
        RackKits();
        lock (gate) return kitsSignature;
    }

    private RackKit? KitOf(string member)
    {
        var pmc = profiles.GetPmcProfile(new MongoId(member));
        var kit = new RackKit { Owner = member, Name = pmc?.Info?.Nickname ?? member };
        // In their profile: the shared hideout's racks while they're inside, their own hideout's otherwise (the same racks: a
        // rack is one item, the area's id, in every profile).
        var items = pmc?.Inventory?.Items?.ToList();
        var stashes = pmc?.Inventory?.HideoutAreaStashes;
        // One pass through their inventory (thousands of things) for all the racks.
        var children = items != null && stashes != null ? Children(items) : null;
        if (children != null)
            foreach (var area in RackAreas)
                if (stashes!.TryGetValue(((int)area).ToString(), out var box))
                {
                    var under = Below(children, box.ToString());
                    if (under.Count == 0) continue;
                    kit.Areas[area] = under;
                    kit.Boxes[area] = box.ToString();
                }
        // Set aside as they left (racks their own hideout hasn't).
        foreach (var (box, under) in KeptNow(member).Boxes)
        {
            var area = hideoutTable.Areas.FirstOrDefault(a => a.Id.ToString() == box)?.Type;
            if (area is not { } type || !RackAreas.Contains(type) || kit.Areas.ContainsKey(type) || under.Count == 0) continue;
            kit.Areas[type] = under;
            kit.Boxes[type] = box;
        }
        return kit.Areas.Count > 0 ? kit : null;
    }

    // What each member has set aside, read again only when the file's changed (this is looked at twice a second while anyone's inside).
    private readonly Dictionary<string, (DateTime At, KeptFile Kept)> keptSeen = new();

    private KeptFile KeptNow(string member)
    {
        string path = KeptPath(member);
        var at = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        if (keptSeen.TryGetValue(member, out var seen) && seen.At == at) return seen.Kept;
        var kept = at == DateTime.MinValue ? new KeptFile() : ReadKept(member);
        keptSeen[member] = (at, kept);
        return kept;
    }

    private long Signature(List<RackKit> kits)
    {
        unchecked
        {
            long hash = 1469598103934665603L;
            void Mix(string? s)
            {
                foreach (char c in s ?? "") { hash ^= c; hash *= 1099511628211L; }
                hash ^= 31; hash *= 1099511628211L;
            }
            void Number(long n) { hash ^= n; hash *= 1099511628211L; }
            foreach (var kit in kits)
            {
                Mix(kit.Owner);
                foreach (var (area, items) in kit.Areas)
                {
                    Mix(((int)area).ToString());
                    foreach (var item in items)
                    {
                        Mix(item.Id.ToString()); Mix(item.ParentId); Mix(item.SlotId);
                        // Where it is in its grid and which way round, without writing it out as JSON.
                        switch (item.Location?.Value)
                        {
                            case null: Number(-1); break;
                            case ItemLocation at: Number(at.X ?? -1); Number(at.Y ?? -1); Number((long)at.R); break;
                            case int index: Number(index); break;
                            default: Mix(item.Location?.Value?.ToString()); break;
                        }
                    }
                }
            }
            return hash;
        }
    }

    /// <summary>
    /// What one player's game shows of the others' things on the racks and stands: by area, the container's template there now and each
    /// other player's things (the top ones' parent is "box"), in the order they came in. Their game leaves out anything where its own
    /// are, and anything where someone earlier in the list has theirs.
    /// </summary>
    public string RackView(MongoId session)
    {
        string me = session.ToString();
        var kits = RackKits();
        var areas = new Dictionary<string, object>();
        foreach (var area in RackAreas)
        {
            var owners = new List<object>();
            foreach (var kit in kits)
            {
                if (kit.Owner == me || !kit.Areas.TryGetValue(area, out var items) || !kit.Boxes.TryGetValue(area, out var box)) continue;
                var copies = items.Select(i =>
                {
                    var copy = cloner.Clone(i)!;
                    if (copy.ParentId == box) copy.ParentId = BoxPlaceholder;
                    return copy;
                }).ToList();
                owners.Add(new { kit.Owner, kit.Name, Items = copies });
            }
            if (owners.Count == 0) continue;
            var level = shared?.Hideout?.Areas?.FirstOrDefault(a => a.Type == area)?.Level ?? 0;
            var db = hideoutTable.Areas.FirstOrDefault(a => a.Type == area);
            string? template = db?.Stages != null && db.Stages.TryGetValue(level.ToString(), out var stage) && !stage.Container.IsEmpty ? stage.Container.ToString() : null;
            areas[((int)area).ToString()] = new { Template = template, Owners = owners };
        }
        return json.Serialize(new { Ok = true, Signature = RacksSignature(), Areas = areas })!;
    }

    /// <summary>The parent the view gives the top things on a rack or stand: each game puts them in a container of its own.</summary>
    public const string BoxPlaceholder = "5a5e6e1e00000000000ba5e0";

    /// <summary>
    /// In a siege of the shared hideout: the other members' things on its racks and stands (the host's own come from their profile),
    /// each with its owner.
    /// </summary>
    public static List<(string Owner, HideoutAreas Area, string Box, List<Item> Items)> OthersRackKit(string host)
    {
        var list = new List<(string, HideoutAreas, string, List<Item>)>();
        if (instance is not { } me) return list;
        foreach (var kit in me.RackKits())
        {
            if (kit.Owner == host) continue;
            foreach (var (area, items) in kit.Areas)
                if (kit.Boxes.TryGetValue(area, out var box)) list.Add((kit.Owner, area, box, items));
        }
        return list;
    }

    /// <summary>
    /// Taken in a siege of the shared hideout: these things of a member's go, from their profile and from what's set aside for them.
    /// How many went.
    /// </summary>
    public static int TakeFromRacks(string owner, HashSet<string> ids)
    {
        if (instance is not { } me || ids.Count == 0) return 0;
        int gone = 0;
        lock (me.gate)
        {
            var pmc = me.Profiles.GetPmcProfile(new MongoId(owner));
            if (pmc?.Inventory?.Items is { } items)
            {
                gone += items.RemoveAll(i => ids.Contains(i.Id.ToString()));
                // Saved now unless they're inside (then it's saved as they leave: their profile's never written while they're in).
                if (gone > 0 && !me.inside.ContainsKey(new MongoId(owner))) _ = me.Saves.SaveProfileAsync(new MongoId(owner));
            }
            var kept = me.ReadKept(owner);
            int fromKept = 0;
            foreach (var box in kept.Boxes.Keys.ToList())
            {
                fromKept += kept.Boxes[box].RemoveAll(i => ids.Contains(i.Id.ToString()));
                if (kept.Boxes[box].Count == 0) kept.Boxes.Remove(box);
            }
            if (fromKept > 0) me.WriteKept(owner, kept);
            gone += fromKept;
            me.kitsCache = null;
        }
        return gone;
    }

    // Someone's been in: their things on the racks and stands are shown to the others from now on.
    private void Member(string profileId)
    {
        if (shared is null) return;
        shared.Members ??= new List<string>();
        if (shared.Members.Contains(profileId)) return;
        shared.Members.Add(profileId);
        dirty = true;
    }
}
