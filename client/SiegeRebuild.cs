using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>Where one of your defences was blown: what the game's interaction check finds there.</summary>
    internal sealed class SiegeRebuildSpot : InteractableObject
    {
        public SiegeRebuildSpot(System.IntPtr pointer) : base(pointer) { }

        internal Transform Piece;
        // What it was ("kind.sandbags", "kind.steel", "kind.shield" or "kind.shutter"), and the materials it takes.
        internal string KindKey = "kind.sandbags";
        internal int Needs = 1;
    }

    /// <summary>
    /// Between waves, put back a defence they blew, with building materials you carry (a pack of nails, bolts, screws, metal
    /// spare parts or insulating tape): one for sandbags or a blast shield, two for a steel barricade or a security shutter.
    /// Some attackers carry them.
    /// </summary>
    internal static class SiegeRebuild
    {
        internal static readonly HashSet<string> Materials = new HashSet<string>
        {
            "590c31c586f774245e3141b2", "57347c5b245977448d35f6e1", "59e35ef086f7741777737012", "61bf7b6302b3924be92fa8c3", "5734795124597738002c6176",
        };

        private static readonly List<SiegeRebuildSpot> spots = new List<SiegeRebuildSpot>();
        private static string shown = "";
        private static int count;

        internal static void Reset()
        {
            foreach (var s in spots) if (s != null) Object.Destroy(s.gameObject);
            spots.Clear();
            shown = "";
            count = 0;
        }

        /// <summary>In every game, as one's blown: a place to rebuild it from.</summary>
        internal static void Blown(Transform piece, string kindKey)
        {
            if (piece == null) return;
            var go = new GameObject("Hideout Siege rebuild spot") { layer = LayerMask.NameToLayer("Interactive") };
            go.transform.position = piece.position + Vector3.up * .7f;
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(1.2f, 1.2f, 1.2f);
            var spot = go.AddComponent<SiegeRebuildSpot>();
            spot.Piece = piece;
            spot.KindKey = kindKey;
            spot.Needs = kindKey == "kind.steel" || kindKey == "kind.shutter" ? 2 : 1;
            spots.Add(spot);
        }

        private static List<Item> Carried(Player player) =>
            player?.Inventory?.Equipment?.GetAllItems().Where(i => Materials.Contains(i.TemplateId.ToString())).ToList() ?? new List<Item>();

        internal static EFT.UI.AvailableInteractionState ActionsFor(SiegeRebuildSpot spot, GamePlayerOwner owner)
        {
            var state = new EFT.UI.AvailableInteractionState();
            string what = Loc.T(spot.KindKey);
            int needs = spot.Needs;
            if (SiegeState.Phase != SiegePhase.Intermission)
            {
                state.Actions.Add(new EFT.UI.InteractionAction { Name = Loc.T("rebuild.betweenWaves", what), Disabled = true, Action = new System.Action(() => { }) });
                return state;
            }
            var have = Carried(owner.Player);
            state.Actions.Add(new EFT.UI.InteractionAction
            {
                Name = Loc.T(needs > 1 ? "rebuild.offerMany" : "rebuild.offerOne", what, needs, have.Count),
                Disabled = have.Count < needs,
                Action = new System.Action(() => Rebuild(spot, owner.Player, needs)),
            });
            state.Actions.Add(new EFT.UI.InteractionAction { Name = Loc.T("rebuild.materials"), Disabled = true, Action = new System.Action(() => { }) });
            return state;
        }

        private static void Rebuild(SiegeRebuildSpot spot, Player player, int needs)
        {
            var have = Carried(player).Take(needs).ToList();
            if (have.Count < needs || spot == null || spot.Piece == null) return;
            var controller = player.InventoryController;
            Vector3 at = spot.Piece.position;
            int waiting = have.Count, used = 0;
            void Back(bool took)
            {
                if (took) used++;
                if (--waiting > 0) return;
                if (used < needs)
                {
                    Plugin.Log.LogWarning($"[siege] Rebuilding the {spot.KindKey} at {at:F1}: only {used} of {needs} building materials could be used.");
                    SiegeState.Notify(Loc.T("rebuild.failed"), 3f);
                    return;
                }
                Net.Act($"rebuild:{at.x.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)}|{at.y.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)}|{at.z.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)}");
                player.UpdateInteractionCast();
            }
            foreach (var item in have)
            {
                // Used up: gone, not dropped where it could be picked up again. Asked as a plan (simulate) for the transaction
                // to carry out: taken here as well, the transaction took it a second time, failed, and put it back in your bag.
                var gone = ItemManipulator.Remove(item, controller, true);
                if (gone.Failed) { Plugin.Log.LogWarning($"[siege] Couldn't use {item.ShortName.Localized()} to rebuild: {gone.Error}"); Back(false); continue; }
                controller.TryRunNetworkTransaction(gone, result => Back(result.Succeed));
            }
        }

        /// <summary>On the host: rebuild it, for everyone.</summary>
        internal static void Asked(string where)
        {
            if (SiegeState.Phase != SiegePhase.Intermission) return;
            count++;
            SiegeState.Set("rebuilt", count + "|" + where);
            Net.Broadcast();
            SiegeDirector.Instance?.Rebuilt(Parse(where));
        }

        private static Vector3 Parse(string where) => SiegeState.TryPoint(where.Split('|'), 0, out var at) ? at : Vector3.zero;

        /// <summary>Every frame in every game: one the host's said is rebuilt is back.</summary>
        internal static void Update()
        {
            if (!SiegeLauncher.InSiege) { if (spots.Count > 0) Reset(); return; }
            string now = SiegeState.Get("rebuilt");
            if (now == shown) return;
            shown = now;
            int bar = now.IndexOf('|');
            if (bar < 0) return;
            Vector3 at = Parse(now.Substring(bar + 1));
            var spot = spots.Where(s => s != null && s.Piece != null).OrderBy(s => (s.Piece.position - at).sqrMagnitude).FirstOrDefault();
            if (spot == null || (spot.Piece.position - at).sqrMagnitude > .5f * .5f) return;
            spot.Piece.gameObject.SetActive(true);
            Physics.SyncTransforms();
            SiegePush.NotShutOut();
            spots.Remove(spot);
            Object.Destroy(spot.gameObject);
            SiegeState.Notify(Loc.T("rebuild.done"), 2f);
            Plugin.Log.LogInfo($"[siege] A defence at {at:F1} is rebuilt.");
        }
    }
}
