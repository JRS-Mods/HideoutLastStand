using System;
using System.Threading;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace HideoutSiege.Dev
{
    // SIEGE_STRESS=n: n asset unloads in a row at the menu, while threads attached to il2cpp churn both heaps. Raid loads
    // froze in an unload (2026-12-24): this makes one freeze, or shows n go through.
    internal static class Stress
    {
        private const int Threads = 4;
        private static volatile bool running;
        private static AsyncOperation unloading;
        private static int done, target;
        private static float startedAt, longest;
        private static long churned;

        internal static void Begin(int unloads)
        {
            target = unloads;
            running = true;
            for (int i = 0; i < Threads; i++) new Thread(Churn) { IsBackground = true, Name = "Stress " + i }.Start();
            Driver.Log.LogInfo($"[test] Stress: {unloads} asset unloads, {Threads} threads churning.");
        }

        // True once all of them are through.
        internal static bool Step()
        {
            if (unloading != null && !unloading.isDone) return false;
            if (unloading != null)
            {
                done++;
                longest = Math.Max(longest, Time.realtimeSinceStartup - startedAt);
                if (done % 10 == 0 || done == target)
                    Driver.Log.LogInfo($"[test] Stress: {done}/{target} unloads, the longest {longest:F1} s, {Interlocked.Read(ref churned) / 1000000}M allocations.");
            }
            if (done >= target) { running = false; return true; }
            startedAt = Time.realtimeSinceStartup;
            unloading = Resources.UnloadUnusedAssets();
            return false;
        }

        private static void Churn()
        {
            IntPtr attached = IL2CPP.il2cpp_thread_attach(IL2CPP.il2cpp_domain_get());
            var keep = new object[64];
            long n = 0;
            while (running)
            {
                keep[n & 63] = new byte[256 + (int)(n % 4096)];
                if ((n & 1023) == 0) keep[(n >> 10) & 63] = new Il2CppSystem.Object();
                if ((++n & 4095) == 0) Interlocked.Add(ref churned, 4096);
            }
            IL2CPP.il2cpp_thread_detach(attached);
        }
    }
}
