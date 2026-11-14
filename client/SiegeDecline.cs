using System;
using System.Collections;
using System.Collections.Generic;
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

        private static IEnumerator Run(Action done)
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
                        if (!controller.TryFindItem(id, out Item item)) { Plugin.Log.LogInfo($"[siege] {id} isn't in the stash any more."); continue; }
                        var discard = ItemManipulator.DiscardWithoutRestrictions(item, controller);
                        if (discard.Failed) { Plugin.Log.LogInfo($"[siege] Couldn't take {item.ShortName}: {discard.Error}"); continue; }
                        bool finished = false, ok = false;
                        controller.TryRunNetworkTransaction(discard, result => { finished = true; ok = result.Succeed; });
                        float giveUp = Time.realtimeSinceStartup + 5f;
                        while (!finished && Time.realtimeSinceStartup < giveUp) yield return null;
                        if (ok) removed.Add(id);
                    }
                Plugin.Log.LogInfo($"[siege] Defence declined: they took {removed.Count} of the {offer.Ids.Count} things picked.");
                var telling = Task.Run(() => RequestHandler.PostJson(SiegeIds.RouteDeclined, JsonConvert.SerializeObject(new { Removed = removed })));
                while (!telling.IsCompleted) yield return null;
            }
            Busy = false;
            done?.Invoke();
        }
    }
}
