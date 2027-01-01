using EFT;
using HarmonyLib;
using UnityEngine;
using System.Reflection;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    /// <summary>
    /// An attacker waiting outside has his thinking stopped, yet something still asked his legs to walk (SAIN's own per-bot
    /// workings, most likely): one on the stairs was found in the Run state, walking off, 40 times in a wave (2026-12-13),
    /// and the one who'd set the charge kept walking back down to the front door. Whoever asks, a held one's asked to stand.
    /// </summary>
    internal sealed class SiegeHoldLegs : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player), nameof(Player.Move));

        [PatchPrefix]
        private static void Prefix(Player __instance, ref Vector2 direction)
        {
            if (SiegeDirector.Waiting.Count == 0 || direction.sqrMagnitude < 1e-6f || !__instance.IsAI) return;
            var bot = __instance.AIData?.BotOwner;
            if (SiegeDirector.HeldStill(bot)) direction = Vector2.zero;
        }
    }
}
