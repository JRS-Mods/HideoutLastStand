using System;
using System.Collections.Generic;
using System.Linq;
using Cinemachine;
using Comfort.Common;
using EFT.CameraControl;
using EFT.Settings;
using Object = UnityEngine.Object;

namespace HideoutSiege
{
    // The hideout's virtual cameras are still live in a siege, and a camera brain puts their lens on yours every frame: FOV 50
    // whatever you've set. The real hideout keeps their FOV in step with yours; nothing does in a raid. So the brain is off for
    // the siege and back on after it, for the real hideout.
    internal static class SiegeFov
    {
        private static readonly List<CinemachineBrain> stopped = new();

        internal static void RaidStarted()
        {
            try
            {
                var cam = CameraManager.Instance?.Camera;
                if (cam == null) return;
                foreach (var brain in Object.FindObjectsOfType<CinemachineBrain>())
                {
                    if (!brain.enabled || brain.OutputCamera != cam) continue;
                    brain.enabled = false;
                    stopped.Add(brain);
                }
                if (stopped.Count == 0) return;
                int fov = Singleton<SettingsManager>.Instance.Game.Settings.FieldOfView.Value;
                // At once: the cinematic's first shot is on screen the next frame.
                CameraManager.Instance.SetFov(fov);
                Plugin.Log.LogInfo($"[siege] The hideout's camera brain is off for the siege ({string.Join(", ", stopped.Select(b => $"'{b.name}' in {b.gameObject.scene.name}"))}): FOV {fov}, as set.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't keep the hideout's cameras off your FOV: " + e.Message); }
        }

        internal static void RaidEnded()
        {
            foreach (var brain in stopped)
                try { if (brain != null) brain.enabled = true; }
                catch (Exception) { }
            stopped.Clear();
        }
    }
}
