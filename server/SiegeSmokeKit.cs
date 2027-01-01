using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using ItemHelper = SPTarkov.Server.Core.Helpers.Items.ItemHelper;

namespace HideoutSiege.Server;

/// <summary>
/// A siege that cuts the ventilation brings smoke: its attackers come with the game's own smoke grenade, the M18, for the
/// siege to have them throw at you while it's cut. Most scavs, and everyone above them, carry one. Not the RDG-2B: it's two
/// cells long, and in a one-cell pocket or rig slot the game leaves it out of the bot as it loads him.
/// </summary>
internal static class SiegeSmokeKit
{
    private const string Rdg2b = "5a2a57cfc4a2826c6e06d44a", M18 = "617aa4dd8166f034d57de9c5";
    internal const string Throwable = "543be6564bdc2df4348b4568", Ammo = "5485a8684bdc2da71d8b4567";

    /// <summary>What the last bot was given, for the log.</summary>
    internal static string Said = "";

    /// <summary>A smoke grenade for one attacker (after any gas: the gas turns smokes it finds into gas).</summary>
    internal static void Equip(ItemHelper items, Random dice, BotBase bot, string role)
    {
        var inv = bot.Inventory?.Items;
        string? equipment = bot.Inventory?.Equipment?.ToString();
        if (inv is null || equipment is null) return;
        bool scav = role.Equals("assault", StringComparison.OrdinalIgnoreCase);
        if (inv.Any(i => i.Template.ToString() is Rdg2b or M18)) { Said = role + ": had smoke"; return; }
        if (scav && dice.NextDouble() >= .6) { Said = role + ": no smoke"; return; }
        Said = role + (Give(items, inv, equipment) ? ": smoke" : ": no room for smoke");
    }

    /// <summary>
    /// A <paramref name="grenade"/> for him (one cell, as every grenade they carry is): in an empty pocket if he has one;
    /// otherwise something of his becomes it: a flashbang, or another grenade (never one of <paramref name="keep"/>), or
    /// failing those something loose in a pocket, spare rounds first.
    /// </summary>
    internal static bool Convert(ItemHelper items, List<Item> inv, string equipment, string grenade, ICollection<string> keep, ICollection<string>? first = null)
    {
        var pockets = inv.FirstOrDefault(i => i.ParentId == equipment && i.SlotId == "Pockets");
        string? pocketsId = pockets?.Id.ToString();
        if (pocketsId is not null)
        {
            string? free = new[] { "pocket1", "pocket2", "pocket3", "pocket4" }.FirstOrDefault(slot => !inv.Any(i => i.ParentId == pocketsId && i.SlotId == slot));
            if (free is not null)
            {
                inv.Add(new Item { Id = new MongoId(), Template = new MongoId(grenade), ParentId = pocketsId, SlotId = free,
                    Location = new ItemLocationOrIndex(new ItemLocation { X = 0, Y = 0, R = ItemRotation.Horizontal, IsSearched = true }) });
                return true;
            }
        }
        var throwables = inv.Where(i => !keep.Contains(i.Template.ToString()) && items.IsOfBaseclass(i.Template, new MongoId(Throwable))).ToList();
        var pick = (first is null ? null : throwables.FirstOrDefault(i => first.Contains(i.Template.ToString())))
            ?? throwables.FirstOrDefault(i => items.GetItem(i.Template).Value?.Properties?.ThrowType?.ToString() == "flash_grenade")
            ?? throwables.FirstOrDefault();
        if (pick is null && pocketsId is not null)
        {
            pick = inv.Where(i => i.ParentId == pocketsId && !keep.Contains(i.Template.ToString()) && !items.IsOfBaseclass(i.Template, BaseClasses.WEAPON)
                    && !inv.Any(c => c.ParentId == i.Id.ToString()))
                .OrderBy(i => items.IsOfBaseclass(i.Template, new MongoId(Ammo)) ? 0 : 1).FirstOrDefault();
            if (pick is not null) pick.Upd = null;
        }
        if (pick is null) return false;
        pick.Template = new MongoId(grenade);
        return true;
    }

    private static bool Give(ItemHelper items, List<Item> inv, string equipment) =>
        Convert(items, inv, equipment, M18, new[] { SiegeGas.Grenade, Rdg2b, M18 });
}
