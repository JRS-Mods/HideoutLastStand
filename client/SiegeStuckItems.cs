using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>
    /// On the host, in co-op: an item of another player's that the host still thinks is being moved, long after it was.
    /// The host's copy of each player follows what they do a moment behind, and a hands change that overtakes a move (or
    /// the other way round) can leave the move's start with no end. Fika then refuses that item for the rest of the raid
    /// ("is currently being modified"): the gun can be drawn, but it won't fire or aim. Nothing a player does with an item
    /// takes this long (loading a magazine can, and is left alone), so anything still open after that is let go.
    /// </summary>
    internal static class SiegeStuckItems
    {
        private const float StuckAfter = 20f;

        private static readonly Dictionary<ItemEventArgs, float> seen = new Dictionary<ItemEventArgs, float>();
        private static float nextLook;

        internal static void Update()
        {
            if (Time.unscaledTime < nextLook) return;
            nextLook = Time.unscaledTime + 2f;
            if (!SiegeLauncher.InSiege || !Net.IsHost)
            {
                seen.Clear();
                return;
            }
            try
            {
                var open = new HashSet<ItemEventArgs>();
                foreach (var player in Singleton<GameWorld>.Instance.AllAlivePlayersList)
                {
                    if (player == null || player.IsYourPlayer || player.IsAI) continue;
                    var controller = player.InventoryController;
                    if (controller == null) continue;
                    foreach (var activity in controller.SelectEvents(null))
                    {
                        if (activity is LoadMagazineEventArgs || activity is UnloadMagazineEventArgs) continue;
                        open.Add(activity);
                        if (!seen.TryGetValue(activity, out float since)) { seen[activity] = Time.unscaledTime; continue; }
                        if (Time.unscaledTime - since < StuckAfter) continue;
                        controller.RemoveActiveEvent(activity);
                        open.Remove(activity);
                        Plugin.Log.LogWarning($"[siege] {player.Profile?.Nickname}'s {activity.Item?.ShortName.Localized()} was still being changed on the host after {StuckAfter:F0} s ({activity.GetType().Name}): let go, so it can be used again.");
                    }
                }
                foreach (var gone in seen.Keys.Where(a => !open.Contains(a)).ToList()) seen.Remove(gone);
            }
            catch (System.Exception e)
            {
                nextLook = Time.unscaledTime + 30f;
                Plugin.Log.LogWarning("[siege] Couldn't look for stuck items: " + e.Message);
            }
        }
    }
}
