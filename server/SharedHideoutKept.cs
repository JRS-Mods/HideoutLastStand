using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums.Hideout;

namespace HideoutSiege.Server;

/// <summary>
/// Racks and stands in the shared hideout that a player's own hideout doesn't have. The container is one item in their profile
/// (the area's id), there only while they're inside. As they leave, what they'd put in it is set aside on the server
/// (shared/kept/&lt;profile&gt;.json) and put back the next time they go in, so it stays where they left it. That includes leaving
/// for a co-op siege of the shared hideout. Only if it can't be written down is it sent by message as before.
/// Mannequins: the game's stand holds one "Default Inventory" item per mannequin, made by the server only in the profile of
/// whoever built the stand. Everyone else inside is given their own, or they'd see no mannequins.
/// </summary>
public sealed partial class SharedHideout
{
    private const string InventoryTemplate = "55d7217a4bdc2d86028b456d";

    private string KeptFolder => System.IO.Path.Combine(folder, "kept");
    private string KeptPath(string profileId) => System.IO.Path.Combine(KeptFolder, profileId + ".json");

    /// <summary>What one player's set aside: by container (the area's id), everything that was in it.</summary>
    public sealed class KeptFile
    {
        public Dictionary<string, List<Item>> Boxes { get; set; } = new();
    }

    private KeptFile ReadKept(string profileId)
    {
        try
        {
            string path = KeptPath(profileId);
            if (File.Exists(path)) return json.Deserialize<KeptFile>(File.ReadAllText(path)) ?? new KeptFile();
        }
        catch (Exception e) { logger.Warning($"[siege] shared: couldn't read what {profileId} set aside: " + e.Message); }
        return new KeptFile();
    }

    private bool WriteKept(string profileId, KeptFile kept)
    {
        try
        {
            Directory.CreateDirectory(KeptFolder);
            string path = KeptPath(profileId);
            if (kept.Boxes.Count == 0)
            {
                if (File.Exists(path)) File.Delete(path);
                return true;
            }
            // Whole or not at all: written beside it, then moved over it.
            string temp = path + ".new";
            File.WriteAllText(temp, json.Serialize(kept, true));
            File.Move(temp, path, true);
            return true;
        }
        catch (Exception e)
        {
            logger.Warning($"[siege] shared: couldn't write down what {profileId} set aside: " + e.Message);
            return false;
        }
    }

    // Leaving: what's in the containers this visit made is set aside for next time (or, if that can't be written, sent by message).
    private void SetAside(Inside me, PmcData pmc)
    {
        if (me.Made.Count == 0) return;
        var items = pmc.Inventory!.Items!;
        var kept = ReadKept(me.ProfileId);
        var leaving = new List<(MongoId Box, List<Item> In)>();
        foreach (var box in me.Made)
        {
            if (me.Stashes.ContainsValue(box) || me.HadItems.Contains(box) || items.All(i => i.Id != box)) continue;
            var inBox = Below(items, box.ToString());
            if (inBox.Count == 0) { items.RemoveAll(i => i.Id == box); continue; }
            kept.Boxes[box.ToString()] = inBox.Select(i => cloner.Clone(i)!).ToList();
            leaving.Add((box, inBox));
        }
        if (leaving.Count == 0) return;
        if (!WriteKept(me.ProfileId, kept))
        {
            Rescue(me, pmc);
            return;
        }
        foreach (var (box, inBox) in leaving)
        {
            foreach (var item in inBox) items.Remove(item);
            items.RemoveAll(i => i.Id == box);
        }
        logger.Info($"[siege] shared: {me.Name}'s things in {leaving.Count} shared rack(s) or stand(s) ({leaving.Sum(l => l.In.Count)} items) set aside for when they're back.");
    }

    // A container just made for them: what they'd set aside in it goes back in (anything already in the profile is left out).
    private void PutBack(Inside me, PmcData pmc, MongoId box)
    {
        var kept = ReadKept(me.ProfileId);
        if (!kept.Boxes.TryGetValue(box.ToString(), out var list)) return;
        var items = pmc.Inventory!.Items!;
        var have = items.Select(i => i.Id).ToHashSet();
        int back = 0;
        foreach (var item in list)
            if (have.Add(item.Id)) { items.Add(item); back++; }
        kept.Boxes.Remove(box.ToString());
        WriteKept(me.ProfileId, kept);
        logger.Info($"[siege] shared: {back} of {me.Name}'s things put back in a shared rack or stand.");
    }

    // The stand's mannequins, one per slot, as the server makes them for whoever builds it: theirs if they haven't one.
    private void Mannequins(PmcData pmc, HideoutAreas type, MongoId box, MongoId container)
    {
        if (type != HideoutAreas.EquipmentPresetsStand) return;
        var slots = itemHelper.GetItem(container).Value?.Properties?.Slots;
        if (slots is null) return;
        var items = pmc.Inventory!.Items!;
        var pockets = items.FirstOrDefault(i => i.SlotId == "Pockets" && i.ParentId == pmc.Inventory.Equipment?.ToString())?.Template;
        foreach (var slot in slots)
        {
            if (items.Any(i => i.ParentId == box.ToString() && i.SlotId == slot.Name)) continue;
            var body = new Item { Id = new MongoId(), Template = new MongoId(InventoryTemplate), ParentId = box.ToString(), SlotId = slot.Name };
            items.Add(body);
            if (pockets is { } p) items.Add(new Item { Id = new MongoId(), Template = p, ParentId = body.Id.ToString(), SlotId = "Pockets" });
        }
    }

    // A mannequin's body, sent by message, would arrive as an unusable "Default Inventory": what's on it goes instead (what was in its
    // pockets loose, and the pockets themselves not at all).
    private static List<Item> Unwrapped(List<Item> sent)
    {
        var bodies = sent.Where(i => i.Template == new MongoId(InventoryTemplate)).Select(i => i.Id.ToString()).ToHashSet();
        if (bodies.Count == 0) return sent;
        var pockets = sent.Where(i => i.ParentId is { } p && bodies.Contains(p) && i.SlotId == "Pockets").Select(i => i.Id.ToString()).ToHashSet();
        var result = new List<Item>();
        foreach (var item in sent)
        {
            if (bodies.Contains(item.Id.ToString()) || pockets.Contains(item.Id.ToString())) continue;
            if (item.ParentId is { } parent && (bodies.Contains(parent) || pockets.Contains(parent)))
            {
                item.ParentId = null; item.SlotId = null; item.Location = null;
            }
            result.Add(item);
        }
        return result;
    }
}
