using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using ItemHelper = SPTarkov.Server.Core.Helpers.Items.ItemHelper;

namespace HideoutSiege.Server;

/// <summary>
/// What a siege's attackers carry beyond their own kit. Scavs bring meds: the game's own scav comes with none almost half
/// the time, and uses what it has when hurt, so a scav's body was rarely worth checking for them. Everyone brings
/// flashbangs for the rooms they come into, and those above scavs a smoke to cover the way in. Each goes where it fits:
/// an empty pocket, else a free cell in the rig, else the backpack.
/// </summary>
internal static class SiegeBotKit
{
    // Zarya, then the M7290: both one cell.
    private const string Zarya = "5a0c27731526d80618476ac4", M7290 = "619256e5f8af2c1a4e1f5d92";
    private static readonly HashSet<string> Flashes = new() { Zarya, M7290 };
    private static readonly HashSet<string> Smokes = new() { "617aa4dd8166f034d57de9c5", "5a2a57cfc4a2826c6e06d44a" };
    private const string M18 = "617aa4dd8166f034d57de9c5";

    // A scav's meds, by how likely: bandages and painkillers mostly, now and then a medkit, a tourniquet or a splint.
    private static readonly (string Tpl, int Weight)[] ScavMeds =
    {
        ("544fb25a4bdc2dfb738b4567", 30), // bandage
        ("5751a25924597722c463c472", 20), // army bandage
        ("544fb37f4bdc2dee738b4567", 18), // Analgin
        ("5755356824597772cb798962", 18), // AI-2
        ("5e831507ea0a7c419c2f9bd9", 12), // Esmarch
        ("544fb3364bdc2d34748b456a", 8),  // splint
        ("5af0548586f7743a532b7e99", 6),  // Ibuprofen
        ("590c695186f7741e566b64a2", 5),  // Augmentin
        ("590c678286f77426c9660122", 3),  // IFAK
        ("60098af40accd37ef2175f27", 3),  // CAT
    };

    /// <summary>What the last bot was given, for the log.</summary>
    internal static string Said = "";

    /// <summary>Everything extra for one attacker, by role.</summary>
    internal static void Equip(ItemHelper items, Random dice, BotBase bot, string role)
    {
        var inv = bot.Inventory?.Items;
        string? equipment = bot.Inventory?.Equipment?.ToString();
        if (inv is null || equipment is null) return;
        bool scav = role.Equals("assault", StringComparison.OrdinalIgnoreCase);
        var said = new List<string>();
        if (scav)
        {
            int meds = 1 + (dice.NextDouble() < .4 ? 1 : 0);
            int given = 0;
            for (int i = 0; i < meds; i++)
            {
                string med = Pick(dice);
                if (Put(items, inv, equipment, med, MedUpd(items, med))) given++;
            }
            said.Add($"{given} meds");
        }
        // A flashbang for the rooms they clear: most scavs, everyone above them.
        if (!inv.Any(i => Flashes.Contains(i.Template.ToString())) && (!scav || dice.NextDouble() < .6))
            said.Add(Put(items, inv, equipment, dice.NextDouble() < .7 ? Zarya : M7290) ? "flash" : "no room for a flash");
        // A smoke to cover the way in, for half of those above scavs (the vents cut brings more).
        if (!scav && !inv.Any(i => Smokes.Contains(i.Template.ToString())) && dice.NextDouble() < .5)
            said.Add(Put(items, inv, equipment, M18) ? "smoke" : "no room for smoke");
        Said = role + ": " + (said.Count > 0 ? string.Join(", ", said) : "nothing more");
    }

    private static string Pick(Random dice)
    {
        int total = ScavMeds.Sum(m => m.Weight), roll = dice.Next(total);
        foreach (var (tpl, weight) in ScavMeds)
        {
            if (roll < weight) return tpl;
            roll -= weight;
        }
        return ScavMeds[0].Tpl;
    }

    // A medkit comes full; anything else needs nothing.
    private static Upd? MedUpd(ItemHelper items, string tpl)
    {
        double? most = (double?)items.GetItem(new MongoId(tpl)).Value?.Properties?.MaxHpResource;
        return most is > 0 ? new Upd { MedKit = new UpdMedKit { HpResource = most } } : null;
    }

    /// <summary>
    /// A one-cell item, put where it fits: an empty pocket, else a free cell in the rig, else in the backpack. False if
    /// there's no room anywhere (or nowhere that takes it).
    /// </summary>
    internal static bool Put(ItemHelper items, List<Item> inv, string equipment, string tpl, Upd? upd = null)
    {
        var id = new MongoId(tpl);
        foreach (var slot in new[] { "Pockets", "TacticalVest", "Backpack" })
        {
            var container = inv.FirstOrDefault(i => i.ParentId == equipment && i.SlotId == slot);
            if (container is null) continue;
            var grids = items.GetItem(container.Template).Value?.Properties?.Grids;
            if (grids is null) continue;
            string containerId = container.Id.ToString();
            foreach (var grid in grids)
            {
                var props = grid.Properties;
                int w = props?.CellsH ?? 0, h = props?.CellsV ?? 0;
                if (w <= 0 || h <= 0 || string.IsNullOrEmpty(grid.Name) || !Takes(items, props!, id)) continue;
                var taken = new bool[w, h];
                foreach (var child in inv)
                {
                    if (child.ParentId != containerId || child.SlotId != grid.Name) continue;
                    if (child.Location is not ItemLocation at) { taken[0, 0] = true; continue; }
                    var size = items.GetItem(child.Template).Value?.Properties;
                    int cw = Math.Max(1, (int)(size?.Width ?? 1)), ch = Math.Max(1, (int)(size?.Height ?? 1));
                    if (at.R == ItemRotation.Vertical) (cw, ch) = (ch, cw);
                    for (int x = at.X ?? 0; x < (at.X ?? 0) + cw && x < w; x++)
                        for (int y = at.Y ?? 0; y < (at.Y ?? 0) + ch && y < h; y++)
                            if (x >= 0 && y >= 0) taken[x, y] = true;
                }
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        if (taken[x, y]) continue;
                        inv.Add(new Item { Id = new MongoId(), Template = id, ParentId = containerId, SlotId = grid.Name, Upd = upd,
                            Location = new ItemLocation { X = x, Y = y, R = ItemRotation.Horizontal, IsSearched = true } });
                        return true;
                    }
            }
        }
        return false;
    }

    // Whether this grid's filters let it in (none at all lets anything in).
    private static bool Takes(ItemHelper items, GridProperties props, MongoId tpl)
    {
        foreach (var filter in props.Filters ?? [])
        {
            if (filter.ExcludedFilter is { Count: > 0 } no && (no.Contains(tpl) || items.IsOfBaseclasses(tpl, no))) return false;
            if (filter.Filter is { Count: > 0 } yes && !yes.Contains(tpl) && !items.IsOfBaseclasses(tpl, yes)) return false;
        }
        return true;
    }
}
