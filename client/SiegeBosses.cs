using System;
using System.Reflection;
using EFT;
using HarmonyLib;
using Il2CppInterop.Runtime;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace HideoutSiege
{
    // The game makes a boss's boss logic only for one spawned with his guards, and the siege sends everyone in singly. Some
    // of their AI can't do without it.

    // Kaban's guards ask his whether he's been hit, and threw every frame once they saw you. They're given one that keeps his
    // hits and nothing else (never activated, so it calls nobody in and throws no smoke). A guard in before him has his own
    // until he's in.
    internal sealed class BoarGuardsPatch : ModulePatch
    {
        private static BossBoar kaban;
        private static bool told, failed;

        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(FollowerBoarFigthLayer), nameof(FollowerBoarFigthLayer.GetDecision));

        internal static void Spawned(BotOwner bot, WildSpawnType role)
        {
            if (role != WildSpawnType.bossBoar) return;
            try
            {
                var logic = new BossBoar(bot, bot.Boss);
                kaban = logic;
                bot.GetPlayer.BeingHitAction += (_, __, ___) => logic._lastTimeHit = Time.time;
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't give Kaban's guards their boss: " + e.Message); }
        }

        internal static void Reset() { kaban = null; told = failed = false; }

        [PatchPrefix]
        private static void Prefix(FollowerBoarFigthLayer __instance)
        {
            if (SiegeDirector.Instance == null || failed) return;
            try
            {
                var had = __instance._bossBoar;
                if (had != null && (kaban == null || had._owner?.Pointer != __instance._owner.Pointer)) return;
                __instance._bossBoar = kaban ?? new BossBoar(__instance._owner, __instance._owner.Boss);
                if (kaban != null && !told) { told = true; Plugin.Log.LogInfo("[siege] Kaban's guards have their boss."); }
            }
            catch (Exception e) { failed = true; Plugin.Log.LogWarning("[siege] Couldn't give Kaban's guards their boss: " + e.Message); }
        }
    }

    // Glukhar's own fight logic asks his whether to attack, and threw whenever he had someone to fight, which stopped his
    // AI. Without it he fights as any attacker does.
    internal sealed class GluharFightPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BossGluharFightLayer), nameof(BossGluharFightLayer.ShallUseNow));

        [PatchPrefix]
        private static bool Prefix(BossGluharFightLayer __instance, ref bool __result)
        {
            if (SiegeDirector.Instance == null || __instance._gluhar != null) return true;
            __result = false;
            return false;
        }
    }

    // Kollontay's logic is asked where his home is, to fight from cover by it: by his assault guards as they attack, and by
    // him and either kind of guard as they hunt you. Both threw every time. They're given an empty one: no home, and nothing for the guards to fall
    // back to, so they keep attacking. It's made without its constructor, which would have him call in everyone around.
    internal sealed class KolontayPatch : ModulePatch
    {
        private static BossKolontay none;

        private static void Give(BossFinder<BossKolontay> finder)
        {
            if (SiegeDirector.Instance == null || finder == null || finder.BossLogic != null) return;
            finder.BossLogic = none ??= new BossKolontay(IL2CPP.il2cpp_object_new(Il2CppClassPointerStore<BossKolontay>.NativeClassPtr));
        }

        protected override MethodBase GetTargetMethod() => AccessTools.DeclaredMethod(typeof(KolontayForceAttackLayer), nameof(KolontayForceAttackLayer.ShallUseNow));

        [PatchPrefix]
        private static void Prefix(KolontayForceAttackLayer __instance) => Give(__instance._bossLogic);

        internal sealed class TargetPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.DeclaredMethod(typeof(KolontayTargetLayer), nameof(KolontayTargetLayer.FindPoint));

            [PatchPrefix]
            private static void Prefix(KolontayTargetLayer __instance) => Give(__instance._bossLogic);
        }

        // As their enemy changes they'd tell him whether to guard him, through his own logic.
        internal sealed class ProtectPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(FollowerKolontayAssaultStrategy), nameof(FollowerKolontayAssaultStrategy.OnGoalEnemyChanged));

            [PatchPrefix]
            private static bool Prefix(FollowerKolontayAssaultStrategy __instance) => SiegeDirector.Instance == null || __instance._bossLogic?.BossLogic != null;
        }

        // And as his changes, his own fight logic calls them off through it.
        internal sealed class CallOffPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BossKolontayFightLayer), nameof(BossKolontayFightLayer.OnGoalEnemyChanged));

            [PatchPrefix]
            private static bool Prefix(BossKolontayFightLayer __instance) => SiegeDirector.Instance == null || __instance._bossLogic?.BossLogic != null;
        }
    }
}
