using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using Newtonsoft.Json;
using SPT.Common.Http;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>
    /// Turning the defence down. They walk in unopposed and take their share of your stash, racks and mannequins: the
    /// server says what, and the game takes it out of your stash itself, so the menu's never out of step with it.
    /// </summary>
    internal static class SiegeDecline
    {
        private sealed class Offer
        {
            public List<string> Ids = new List<string>();
            public bool Invaded;
        }

        private static readonly System.Reflection.FieldInfo MenuOperation = AccessTools.Field(typeof(TarkovApplication), "_menuOperation");

        internal static bool Busy { get; private set; }

        internal static void Start(Action done)
        {
            if (Busy) return;
            Busy = true;
            Plugin.Instance.StartCoroutine(Run(done));
        }

        // Out of the stash, as a discard the game sends to the server. An exception here used to end the whole coroutine with
        // Busy left set, so the alert's buttons never worked again that session: it's caught and said instead.
        private static bool Take(Item item, InventoryController controller, Action<bool> finished)
        {
            try
            {
                // Simulated, then run as a transaction: DiscardWithoutRestrictions takes it out there and then, and the
                // transaction then can't be sent (the item has no parent left), so the server kept everything.
                var discard = ItemManipulator.Discard(item, controller, true, true);
                if (discard.Failed) { Plugin.Log.LogInfo($"[siege] Couldn't take {item.ShortName}: {discard.Error}"); return false; }
                controller.TryRunNetworkTransaction(discard, result => finished(result.Succeed));
                return true;
            }
            catch (Exception e) { Plugin.Log.LogWarning($"[siege] Couldn't take {item?.ShortName}: {e}"); return false; }
        }

        private static IEnumerator Run(Action done)
        {
            try
            {
                yield return Steps();
            }
            finally
            {
                Busy = false;
            }
            done?.Invoke();
        }

        private static IEnumerator Steps()
        {
            var asking = Task.Run(() => RequestHandler.PostJson(SiegeIds.RouteDecline, "{}"));
            while (!asking.IsCompleted) yield return null;
            Offer offer = null;
            try { offer = JsonConvert.DeserializeObject<Offer>(asking.Result); }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't turn the defence down: " + e.Message); }
            var removed = new List<string>();
            if (offer != null && offer.Invaded)
            {
                var app = Singleton<ClientApplication<IEftSession>>.Instance as TarkovApplication;
                var controller = (MenuOperation?.GetValue(app) as MainMenuShowOperation)?.InventoryController;
                if (controller == null) Plugin.Log.LogWarning("[siege] No inventory at the menu to take things from.");
                else
                    foreach (string id in offer.Ids)
                    {
                        if (!controller.TryFindItem(id, out Item item))
                        {
                            // Not found by the menu's controller: looked for in the profile's own stash (and said where it was looked).
                            var stash = app?.Session?.Profile?.Inventory?.Stash;
                            item = stash?.GetAllItems().FirstOrDefault(i => i.Id.ToString() == id);
                            Plugin.Log.LogInfo($"[siege] {id}: not found by the menu's inventory (its stash {(controller.Inventory?.Stash == null ? "missing" : controller.Inventory.Stash.GetAllItems().Count() + " things")}, the profile's {(stash == null ? "missing" : stash.GetAllItems().Count() + " things")}, the same: {ReferenceEquals(controller.Inventory, app?.Session?.Profile?.Inventory)}); in the profile's: {item != null}.");
                            if (item == null) continue;
                        }
                        bool finished = false, ok = false;
                        if (!Take(item, controller, result => { finished = true; ok = result; })) continue;
                        float giveUp = Time.realtimeSinceStartup + 5f;
                        while (!finished && Time.realtimeSinceStartup < giveUp) yield return null;
                        if (ok) removed.Add(id);
                    }
                Plugin.Log.LogInfo($"[siege] Defence declined: they took {removed.Count} of the {offer.Ids.Count} things picked.");
                var telling = Task.Run(() => RequestHandler.PostJson(SiegeIds.RouteDeclined, JsonConvert.SerializeObject(new { Removed = removed })));
                while (!telling.IsCompleted) yield return null;
            }
        }
    }
}
