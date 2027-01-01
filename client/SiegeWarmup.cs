using System;
using System.Diagnostics;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.UI.DragAndDrop;

namespace HideoutSiege
{
    /// <summary>
    /// The first gun taken off a rack froze the game for a moment; the second and later ones didn't. Measured in the game
    /// (3 December 2026, the timing tool's breakdown), most of that first freeze was the game doing two things for the first
    /// time: working out what you can do with a gun you're looking at and where it would go in your inventory, and making
    /// the first little picture of an item for a quick slot.
    ///
    /// So both are done once, at the start of a siege while the screen's still black, with one of the guns on the racks:
    /// nothing is taken or moved, and the picture goes straight back into the game's pool of them. What's left of the first
    /// take's cost is the take itself (the gun leaving the world and the move into your inventory), which can't be done
    /// without really taking something.
    ///
    /// (Compiling the game's item code ahead instead, about 9,300 methods on the loading screen, was tried and measured: it
    /// cost a second of loading and took nothing more off the first take.)
    /// </summary>
    internal static class SiegeWarmup
    {
        private static bool rehearsed;

        /// <summary>For the test driver: not done (to measure a first take without it).</summary>
        internal static bool TestOff;

        /// <summary>
        /// Once a session, from the gear being laid out at a siege's start (after the rack gear's up, the screen still black).
        /// Takes about 35–50 ms, then.
        /// </summary>
        internal static void Rehearse(Player me, GameWorld world)
        {
            if (rehearsed || TestOff || me == null || world == null) return;
            rehearsed = true;
            var watch = Stopwatch.StartNew();
            try
            {
                // One of the guns on the racks, not anyone else's (looking at a friend's only offers asking for it).
                var loot = world.LootList.OfType<LootItem>()
                    .Where(l => l.Item is Weapon && (SiegeGear.IsRackGear(l) || SiegeGear.LaidOut.Contains(l.Item)))
                    .FirstOrDefault(l => SiegeAsk.OwnerOf(l) is var whose && (whose == null || whose == me.ProfileId));
                if (loot == null) return;
                var owner = Singleton<AbstractGame>.Instance?.TryCast<BaseLocalGame<EftGamePlayerOwner>>()?.PlayerOwner;
                double looked = 0d;
                if (owner != null)
                {
                    InteractionContextHelper.GetAvailableActions(owner, loot);
                    looked = watch.Elapsed.TotalMilliseconds;
                }
                QuickSlotItemView.Create(loot.Item, EBoundItem.Item4, me.InventoryController, null).Kill();
                Plugin.Log.LogInfo($"[siege] Rehearsed taking a gun off the rack, so the first one taken doesn't freeze the game: looking at it {looked:F0} ms, its quick slot picture {watch.Elapsed.TotalMilliseconds - looked:F0} ms.");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[siege] Couldn't rehearse taking a gun off the rack (the first one taken may freeze the game for a moment): " + e.Message);
            }
        }
    }
}
