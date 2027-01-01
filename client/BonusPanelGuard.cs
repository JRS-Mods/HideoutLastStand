using System;
using Comfort.Common;
using EFT;
using EFT.Hideout;
using HarmonyLib;
using System.Reflection;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    /// <summary>
    /// A station's bonuses panel that has gone but is still listening for bonus changes. The game's panel only starts listening
    /// once it has finished showing (after an await). If the station's screen is redrawn before then, the panel is thrown away
    /// first, starts listening afterwards, and never stops. A build that finishes at once redraws the screen twice in a frame or
    /// two (built, then done), so with short build times it happens every time. The next bonus change calls the gone panel, it
    /// throws, and whatever changed the bonus stops part-way: the next upgrade, the generator switch, or the game's own reload of
    /// the profile, which left the game on the loading icon on leaving the shared hideout. A gone panel now stops listening.
    /// </summary>
    internal sealed class BonusPanelGuard : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BonusesPanel), nameof(BonusesPanel.OnBonusChanged));

        private static int dropped;

        [PatchPrefix]
        private static bool Prefix(BonusesPanel __instance)
        {
            if (__instance != null && __instance._positiveBonusesPanel != null && __instance._negativeBonusesPanel != null) return true;
            try { if (Singleton<BonusController>.Instantiated) Singleton<BonusController>.Instance.OnBonusChanged -= __instance.OnBonusChanged; }
            catch (Exception) { }
            if (++dropped <= 5)
                Plugin.Log.LogInfo("[siege] A station's bonuses panel that had gone was still listening for bonus changes: it's stopped now (the game's own slip when a station's screen is redrawn quickly).");
            return false;
        }
    }
}
