using System;
using System.Collections.Generic;
using EFT;
using HarmonyLib;
using System.Reflection;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    /// <summary>
    /// A hit on one of the attackers that fails part-way (a player's report: the game's own ApplyShot threw, and that
    /// attacker took no more damage, stood frozen and was still counted alive, the wave never ending) still puts him down.
    /// The error goes on as it would have, said in full once, so whatever's behind it can be found.
    /// </summary>
    internal sealed class SiegeShotGuard : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player), nameof(Player.ApplyShot));

        private static readonly Dictionary<BotOwner, int> failed = new Dictionary<BotOwner, int>();
        private static bool told;

        [PatchFinalizer]
        private static Exception Finalizer(Player __instance, Exception __exception)
        {
            if (__exception == null) return null;
            try
            {
                var bot = __instance?.AIData?.BotOwner;
                if (bot == null || bot.IsDead || Net.IsClient || !SiegeMoves.Attacker(bot)) return __exception;
                if (!told)
                {
                    told = true;
                    Plugin.Log.LogWarning($"[siege] A hit on a {bot.Profile?.Info?.Settings?.Role} failed in the game ({__exception}): he's put down all the same.");
                }
                failed.TryGetValue(bot, out int times);
                failed[bot] = ++times;
                // The game's own way first, so he drops and can be looted. If that can't be done either (twice over), he's
                // taken off the map: better gone than standing there for good.
                if (times <= 2)
                {
                    try { __instance.ActiveHealthController?.Kill(EDamageType.Bullet); }
                    catch (Exception e) { Plugin.Log.LogWarning($"[siege] Couldn't put down a {bot.Profile?.Info?.Settings?.Role} whose hit failed: {e.Message}"); }
                    if (bot.IsDead || __instance.HealthController == null || !__instance.HealthController.IsAlive)
                    {
                        Plugin.Log.LogInfo($"[siege] A {bot.Profile?.Info?.Settings?.Role} whose hit failed in the game is put down.");
                        failed.Remove(bot);
                    }
                }
                else
                {
                    failed.Remove(bot);
                    Plugin.Log.LogWarning($"[siege] A {bot.Profile?.Info?.Settings?.Role} can't be hit or put down: taken off the map.");
                    bot.LeaveData?.RemoveFromMap();
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] A failed hit: " + e.Message); }
            return __exception;
        }

        internal static void Reset()
        {
            failed.Clear();
            told = false;
        }
    }
}
