using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.Hideout;
using HarmonyLib;
using System.Reflection;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    /// <summary>
    /// What sieges broke, repaired from the Surveillance area's screen: the game's own improvement panel on its current
    /// level offers "Repair everything", with what it takes as the game shows any area's requirements (what you have of
    /// each, and the item's menu to look for it on the flea market), and its own window to hand them over. A repair under
    /// way (started here, at the Security station or at the rubble) shows there with its time left. The area's description
    /// says what's broken. Each repair is still offered at the Security station and where it was broken.
    /// </summary>
    internal static class SiegeRepairs
    {
        // The improvements put on Surveillance's current level, and the level they're on.
        private static readonly List<Improvement> shown = new List<Improvement>();
        private static Stage stage;
        // What was offered, the last time: asked again with nothing changed, the screen's own ones are kept.
        private static string offered = "";
        private static List<SiegeDoorUpgrades.Upgrade> lastUpgrades = new List<SiegeDoorUpgrades.Upgrade>();
        private static List<SiegeDamagePart> lastDamage = new List<SiegeDamagePart>();

        /// <summary>What's broken, said under the Surveillance area's description; empty when nothing is.</summary>
        internal static string Broken = "";

        private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        private static AreaData Surveillance() => Singleton<HideoutRepresentation>.Instantiated
            ? Singleton<HideoutRepresentation>.Instance.AreaDatas.FirstOrDefault(a => a?.Template != null && a.Template.Type == SiegeAreas.Surveillance)
            : null;

        /// <summary>After the server's said what's built and what's broken, in the hideout: what Surveillance offers.</summary>
        internal static void Refresh(List<SiegeDoorUpgrades.Upgrade> upgrades, List<SiegeDamagePart> damage)
        {
            try
            {
                lastUpgrades = upgrades ?? new List<SiegeDoorUpgrades.Upgrade>();
                lastDamage = damage ?? new List<SiegeDamagePart>();
                Broken = Describe(lastDamage);
                if (!Singleton<HideoutRepresentation>.Instantiated) return;
                var hideout = Singleton<HideoutRepresentation>.Instance;
                var controller = hideout.ImprovementController;
                string now = Surveillance()?.CurrentStage?.GetHashCode() + "|" + string.Join(";", lastUpgrades.Where(u => u.Repairs != null)
                    .Select(u => u.Id + u.State + u.CompleteAt + u.Locked + string.Join(",", u.Cost.Select(c => c.Template + c.Count)))) + "|" + lastDamage.Count;
                if (now == offered && stage != null && stage == Surveillance()?.CurrentStage) return;
                offered = now;
                if (stage != null) stage.Improvements.Data.RemoveAll(i => shown.Contains(i));
                controller?._improvements.RemoveAll(i => shown.Contains(i));
                shown.Clear();
                var area = Surveillance();
                stage = area?.CurrentStage;
                if (stage == null) return;

                var repairs = lastUpgrades.Where(u => u.Repairs != null).ToList();
                var records = controller?._improvementDataBy;
                // The hideout's record of a repair the server's done with (and settled): gone, or the next one of it would
                // show as completed before it's started.
                if (records != null)
                    foreach (var u in repairs.Where(u => u.State == "none"))
                        if (records.TryGetValue(u.Id, out ImprovementData old) && (old.Completed || (old.CompleteTimestamp > 0 && old.CompleteTimestamp <= Now)))
                            records.Remove(u.Id);

                // One under way: that (how long it's got). Otherwise everything, if anything's broken.
                var building = repairs.Where(u => u.State == "building" || (records != null && records.TryGetValue(u.Id, out ImprovementData d) && !d.Completed && d.CompleteTimestamp > Now)).ToList();
                var offer = building.Count > 0 ? building
                    : lastDamage.Count > 0 ? repairs.Where(u => u.Repairs == "all" && u.Locked == null).ToList() : new List<SiegeDoorUpgrades.Upgrade>();
                foreach (var u in offer)
                {
                    var needs = SiegeDoorUpgrades.Requirements(u);
                    foreach (var r in needs) r.Init(area.Template.Type, area.CurrentLevel);
                    var improvement = new Improvement
                    {
                        Id = u.Id,
                        Requirements = needs.Cast<Requirement>().ToArray(),
                        ImprovementTime = (int)Math.Max(1, u.Seconds),
                        // No bonuses (empty, not null: the panel may look through them).
                        _bonusDescriptors = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<BonusDescriptor>(0),
                        Bonuses = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Bonus>(0),
                    };
                    if (records != null && records.TryGetValue(u.Id, out ImprovementData data)) improvement.UpdateData(data);
                    else if (u.State == "building") improvement.UpdateData(new ImprovementData { Completed = false, CompleteTimestamp = (int)u.CompleteAt });
                    shown.Add(improvement);
                    stage.Improvements.Data.Add(improvement);
                    controller?._improvements.Add(improvement);
                }
                area.SetImprovements();
                Plugin.Log.LogInfo($"[siege] Surveillance offers {(shown.Count == 0 ? "no repairs" : string.Join(", ", offer.Select(u => u.Name.ToLowerInvariant() + (u.State == "building" ? " (under way)" : ""))))}; {lastDamage.Count} things broken.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't offer the repairs at Surveillance: " + e); }
        }

        /// <summary>
        /// Every couple of seconds in the hideout. True when the server should be asked again: a repair's been started from
        /// Surveillance's screen (the game's own request, so the Security station's prompt didn't know).
        /// </summary>
        internal static bool Tick()
        {
            var area = Surveillance();
            // Surveillance built up a level: the repairs go on the new one.
            if (area != null && area.CurrentStage != stage && stage != null) Refresh(lastUpgrades, lastDamage);
            return shown.Any(i => i.Processing && lastUpgrades.Any(u => u.Id == i.Id && u.State == "none"));
        }

        private static string Describe(List<SiegeDamagePart> damage)
        {
            if (damage.Count == 0) return "";
            var parts = new List<string>();
            if (damage.Any(d => d.Kind == "frontdoor")) parts.Add(Loc.T("repairs.frontdoor"));
            int walls = damage.Count(d => d.Kind == "wall"), defences = damage.Count(d => d.Kind == "defence");
            if (walls > 0) parts.Add(walls == 1 ? Loc.T("repairs.wall") : Loc.T("repairs.walls", walls));
            if (defences > 0) parts.Add(defences == 1 ? Loc.T("repairs.defence") : Loc.T("repairs.defences", defences));
            if (parts.Count == 0) return "";
            string list = parts.Count == 1 ? parts[0] : Loc.T("areas.and", string.Join(", ", parts.Take(parts.Count - 1)), parts[parts.Count - 1]);
            return Loc.T("repairs.broken", list) + "\n" + Loc.T("repairs.where");
        }

        /// <summary>The improvement panel showing is Surveillance's: its words are the repair's, not the game's.</summary>
        internal static bool Showing;

        // The game's words for its improvement panel ("Mop the floor", which the Emergency Wall's use) are the repair's
        // while Surveillance's is the one showing.
        internal sealed class WordsPatch : ModulePatch
        {
            // Only where the lookup isn't copied in; the panel's own words are put right by ViewWordsPatch.
#pragma warning disable SPT0002
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LocalizationExtensions), nameof(LocalizationExtensions.Localized), new[] { typeof(string), typeof(string) });
#pragma warning restore SPT0002

            [PatchPostfix]
            private static void Postfix(string id, ref string __result)
            {
                if (!Showing || id == null || id.Length < 14 || id[0] != 'h') return;
                if (string.Equals(id, "hideout/improve", StringComparison.Ordinal)) __result = Loc.T("repairs.button");
                else if (string.Equals(id, "hideout/Improvement list", StringComparison.Ordinal)) __result = Loc.T("repairs.list");
            }
        }

        // And on the panel itself, in case its words were put in before it was known whose it is.
        internal sealed class ViewWordsPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ImprovementView), nameof(ImprovementView.Show));

            [PatchPostfix]
            private static void Postfix(ImprovementView __instance, AreaData area)
            {
                try
                {
                    if (area?.Template == null || area.Template.Type != SiegeAreas.Surveillance) return;
                    Showing = false;
                    string improve = "hideout/improve".Localized(), list = "hideout/Improvement list".Localized();
                    Showing = true;
                    var root = (UnityEngine.Component)__instance.GetComponentInParent<ImprovementPanel>() ?? __instance;
                    foreach (var text in root.GetComponentsInChildren<TMPro.TMP_Text>(true))
                    {
                        string now = text?.text;
                        if (now == null) continue;
                        if (string.Equals(now, improve, StringComparison.OrdinalIgnoreCase)) text.text = Loc.T("repairs.button");
                        else if (string.Equals(now, list, StringComparison.OrdinalIgnoreCase)) text.text = Loc.T("repairs.list");
                    }
                }
                catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't name the repair on Surveillance's screen: " + e.Message); }
            }
        }

        // Shown: what it takes counted against your stash as it is now (it changes after a raid or a trade).
        internal sealed class RecountPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ImprovementPanel), nameof(ImprovementPanel.ShowContents));

            [PatchPrefix]
            private static void Prefix(ImprovementPanel __instance)
            {
                try
                {
                    Showing = __instance.AreaData?.Template != null && __instance.AreaData.Template.Type == SiegeAreas.Surveillance;
                    if (shown.Count == 0 || !Showing) return;
                    if (!Singleton<HideoutRepresentation>.Instantiated) return;
                    var stash = Singleton<HideoutRepresentation>.Instance.AllStashItems;
                    foreach (var r in shown.SelectMany(i => i.Requirements).OfType<ItemRequirement>()) r.Test(stash);
                }
                catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't count what the repairs take: " + e.Message); }
            }
        }
    }
}
