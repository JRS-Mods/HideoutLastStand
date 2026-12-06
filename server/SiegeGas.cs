using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using PresetHelper = SPTarkov.Server.Core.Helpers.Items.PresetHelper;
using ItemHelper = SPTarkov.Server.Core.Helpers.Items.ItemHelper;

namespace HideoutSiege.Server;

/// <summary>
/// With Manimal's CS Gas installed, the attackers bring it: gas grenades for the siege to have them throw into the rooms
/// you hold, and gas masks so they can come in through it after. A mask goes on only where the bot's helmet leaves room
/// for one: a bot without one keeps out of the gas, so a mask is worth wearing yourself and a gassed room holds them off.
/// </summary>
internal static class SiegeGas
{
    // Manimal's CS Gas: the grenade, and the masks it counts as full protection (GP-5, GP-7, Avon M53A1).
    internal const string Grenade = "6a5d6a5f4ed8c025a0a2cff0";
    private const string Gp5 = "5b432c305acfc40019478128", Gp7 = "60363c0c92ec1c31037959f5", Avon = "689b880fff8b4adc420f5b56";
    // The game's throwables, and among them the smokes (M18, RDG-2B, Zarya is a flash): turned to gas before anything else.
    private const string Throwable = "543be6564bdc2df4348b4568";
    private static readonly HashSet<string> Smokes = new() { "617aa4dd8166f034d57de9c5", "5a2a57cfc4a2826c6e06d44a" };

    /// <summary>Whether CS Gas is installed on this server (its grenade's in the items).</summary>
    internal static bool Installed(ItemHelper items) => items.GetItem(new MongoId(Grenade)).Key;

    /// <summary>Gas and a mask for one attacker, by what kind of attacker it is.</summary>
    internal static void Equip(ItemHelper items, PresetHelper presets, Random dice, BotBase bot, string role)
    {
        var inv = bot.Inventory?.Items;
        string? equipment = bot.Inventory?.Equipment?.ToString();
        if (inv is null || equipment is null) return;
        // Only PMCs and Black Division bring gas, and masks to come in through it: the rest (scavs, Raiders, Rogues,
        // Smugglers) have no masks, so they keep out of it. Each of them carries one, half of them two.
        if (!Gassers(bot, role)) { Said = role + ": no gas (not a PMC or Black Division)"; return; }
        int grenades = dice.NextDouble() < .5 ? 2 : 1;
        for (int i = 0; i < grenades; i++) GiveGrenade(items, inv, equipment);
        // A helmet that won't take a mask is swapped for one that will.
        GiveMask(items, presets, inv, equipment, Known(items, Avon) && dice.NextDouble() < .5 ? Avon : Gp7, swapHelmet: true);
        int carried = inv.Count(i => i.Template.ToString() == Grenade);
        var face = inv.FirstOrDefault(i => i.ParentId == equipment && i.SlotId == "FaceCover")?.Template.ToString();
        Said = $"{role}: {carried} gas, {(face is Gp5 or Gp7 or Avon ? "masked" : "no mask")}";
    }

    /// <summary>What the last bot was given, for the log.</summary>
    internal static string Said = "";

    /// <summary>Whether this attacker is one who brings gas: a PMC (USEC or BEAR, not a Raider) or Black Division.</summary>
    internal static bool Gassers(BotBase bot, string role)
    {
        if (role.StartsWith("blackDiv", StringComparison.OrdinalIgnoreCase)) return true;
        if (role.Equals("pmcUSEC", StringComparison.OrdinalIgnoreCase) || role.Equals("pmcBEAR", StringComparison.OrdinalIgnoreCase)) return true;
        string side = bot.Info?.Side ?? "";
        return side.Equals("Usec", StringComparison.OrdinalIgnoreCase) || side.Equals("Bear", StringComparison.OrdinalIgnoreCase);
    }

    private static bool Known(ItemHelper items, string tpl) => items.GetItem(new MongoId(tpl)).Key;

    // Gas in an empty pocket, or else one of his grenades becomes gas (a smoke first, then a flash, then any), or something
    // loose in a pocket (SiegeSmokeKit.Convert). It's a clone of the M18: one cell.
    private static void GiveGrenade(ItemHelper items, List<Item> inv, string equipment) =>
        SiegeSmokeKit.Convert(items, inv, equipment, Grenade, new[] { Grenade }, Smokes);

    // Helmets a gas mask goes under, for one carrying gas whose own helmet won't take one. Almost none do in Tarkov:
    // the Diamond Age NeoSteel High Cut (Black, then the GP-5-only colours), armour plates and all from its preset.
    private static readonly string[] OpenHelmets = { "65709d2d21b9f815e208ff95", "68a9beecbba00932ed0bc256", "68a9be93f260f4e1c2038686" };

    // Whether this part of a helmet keeps a mask off (blocks the face, or won't go with the mask).
    private static bool Blocks(ItemHelper items, Item part, string mask, TemplateItem template)
    {
        var props = items.GetItem(part.Template).Value?.Properties;
        if (props is null) return false;
        return props.BlocksFaceCover == true || props.ConflictingItems?.Any(c => c.ToString() == mask) == true
            || template.Properties?.ConflictingItems?.Any(c => c.ToString() == part.Template.ToString()) == true;
    }

    private static void GiveMask(ItemHelper items, PresetHelper presets, List<Item> inv, string equipment, string mask, bool swapHelmet)
    {
        var (known, template) = items.GetItem(new MongoId(mask));
        if (!known || template?.Properties is null) return;
        var head = inv.FirstOrDefault(i => i.ParentId == equipment && i.SlotId == "Headwear");
        if (head is not null)
        {
            // A visor or face shield on it: off it comes (the helmet stays).
            foreach (var part in Tree(inv, head).Where(p => p != head && Blocks(items, p, mask, template)).ToList()) Remove(inv, part);
            if (Tree(inv, head).Any(p => Blocks(items, p, mask, template)))
            {
                // The helmet itself: swapped for one a mask goes under, armour and all, or he goes without a mask.
                if (!swapHelmet || !SwapHelmet(items, presets, inv, equipment, head, mask, template)) return;
            }
        }
        Remove(inv, inv.FirstOrDefault(i => i.ParentId == equipment && i.SlotId == "FaceCover"));
        var eyes = inv.FirstOrDefault(i => i.ParentId == equipment && i.SlotId == "Eyewear");
        if (eyes is not null && (template.Properties.BlocksEyewear == true || Blocks(items, eyes, mask, template))) Remove(inv, eyes);
        var ears = inv.FirstOrDefault(i => i.ParentId == equipment && i.SlotId == "Earpiece");
        if (ears is not null && (template.Properties.BlocksEarpiece == true || Blocks(items, ears, mask, template))) Remove(inv, ears);
        inv.Add(new Item { Id = new MongoId(), Template = new MongoId(mask), ParentId = equipment, SlotId = "FaceCover" });
    }

    private static bool SwapHelmet(ItemHelper items, PresetHelper presets, List<Item> inv, string equipment, Item head, string mask, TemplateItem template)
    {
        foreach (var tpl in OpenHelmets)
        {
            var preset = presets.GetDefaultPreset(new MongoId(tpl));
            if (preset?.Items is not { Count: > 0 } parts) continue;
            if (parts.Any(p => Blocks(items, p, mask, template))) continue;
            var root = parts.FirstOrDefault(p => p.Template.ToString() == tpl && !parts.Any(o => o.Id.ToString() == p.ParentId)) ?? parts[0];
            var ids = parts.ToDictionary(p => p.Id.ToString(), _ => new MongoId());
            Remove(inv, head);
            foreach (var p in parts)
            {
                var copy = new Item { Id = ids[p.Id.ToString()], Template = p.Template, SlotId = p.SlotId, Upd = p.Upd };
                if (p == root) { copy.ParentId = equipment; copy.SlotId = "Headwear"; }
                else copy.ParentId = p.ParentId is not null && ids.TryGetValue(p.ParentId, out var parent) ? parent.ToString() : null;
                if (copy.ParentId is not null) inv.Add(copy);
            }
            return true;
        }
        return false;
    }

    private static List<Item> Tree(List<Item> inv, Item root)
    {
        var all = new List<Item> { root };
        var ids = new HashSet<string> { root.Id.ToString() };
        for (bool more = true; more; )
        {
            more = false;
            foreach (var i in inv)
                if (i.ParentId is not null && ids.Contains(i.ParentId) && ids.Add(i.Id.ToString())) { all.Add(i); more = true; }
        }
        return all;
    }

    private static void Remove(List<Item> inv, Item? root)
    {
        if (root is null) return;
        var gone = Tree(inv, root).Select(i => i.Id.ToString()).ToHashSet();
        inv.RemoveAll(i => gone.Contains(i.Id.ToString()));
    }
}
