using System;
using EFT.CameraControl;
using HarmonyLib;
using UnityEngine;
using System.Reflection;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    /// <summary>
    /// The game's muzzle smoke, drawn on a gun that's lost what it draws with (a dead attacker's dropped gun mid-smoke, its
    /// material gone with him): it threw every frame it was in view, 2,534 times in one siege (2026-12-13), and each error
    /// written to the log cost frames. Such a smoke isn't drawn, and is cleared so it isn't tried again.
    /// </summary>
    internal sealed class SiegeSmokeGuard : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(MuzzleSmoke), nameof(MuzzleSmoke.OnRenderObject));

        private static bool told;

        [PatchPrefix]
        private static bool Prefix(MuzzleSmoke __instance)
        {
            if (__instance == null) return false;
            if (__instance.Material != null && CameraManager.Instance != null && CameraManager.Instance.Camera != null) return true;
            Drop(__instance, "no material or camera");
            return false;
        }

        [PatchFinalizer]
        private static Exception Finalizer(MuzzleSmoke __instance, Exception __exception)
        {
            if (__exception == null) return null;
            Drop(__instance, __exception.GetType().Name);
            return null;
        }

        private static void Drop(MuzzleSmoke smoke, string why)
        {
            if (!told)
            {
                told = true;
                Plugin.Log.LogInfo($"[siege] A gun's muzzle smoke couldn't be drawn ({why}): cleared, not drawn (said once).");
            }
            try { if (smoke != null) smoke.Clear(); }
            catch (Exception) { }
        }
    }
}
