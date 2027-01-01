using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime;
using System.Runtime.InteropServices;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    // Unloading assets stops every il2cpp thread (the .NET ones too) wherever they are, and two things froze the game in it
    // loading a raid:
    // - A .NET GC under way never ends (the thread running it is stopped), and the engine's threads wait on it the moment
    //   they run .NET code: Il2CppInterop's class lookups do. So no GC may start from before the stop to the next frame.
    // - The engine takes its memory lock just before the stop, and SPT gathers what managed code holds inside the stop (a
    //   full .NET GC and more, hundreds of ms). A loading thread waiting on that lock, holding its allocator's, is stopped
    //   with it, and the engine's helpers then wait on that allocator forever. So we gather earlier, when the engine starts
    //   working out what to keep, before it locks anything.
    internal static class UnloadFreeze
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr Liveness(IntPtr filter, int most, IntPtr found, IntPtr state, IntPtr grow);

        private static Action gather;
        private static Liveness original, hook;
        private static readonly object gate = new();
        private static bool early, gathering, gathered, failed, holding, told;

        internal static void Load()
        {
            var prepare = AccessTools.Method("Il2CppInterop.Runtime.Injection.ManagedReferenceRoots:PrepareRoot");
            if (prepare == null) { Plugin.Log.LogWarning("[siege] Can't keep asset unloading from freezing the game: SPT's Il2CppInterop has changed."); return; }
            gather = (Action)prepare.CreateDelegate(typeof(Action));
            Patches.Enable(() => new GatherPatch(prepare), "Keeping asset unloading from freezing the game");
            early = HookLiveness();
        }

        private static bool HookLiveness()
        {
            const string export = "il2cpp_unity_liveness_allocate_struct";
            try
            {
                var imports = AccessTools.TypeByName("Il2CppInterop.Runtime.Injection.EngineImports");
                var find = AccessTools.Method(imports, "TryFindSlot");
                var swap = AccessTools.Method(imports, "Swap");
                var args = new object[] { export, IntPtr.Zero, IntPtr.Zero };
                if (find == null || swap == null || !(bool)find.Invoke(null, args))
                {
                    Plugin.Log.LogWarning("[siege] Can't gather what asset unloading keeps early: the game can still freeze in one.");
                    return false;
                }
                original = Marshal.GetDelegateForFunctionPointer<Liveness>((IntPtr)args[2]);
                hook = Begin;
                swap.Invoke(null, new object[] { export, args[1], args[2], Marshal.GetFunctionPointerForDelegate(hook) });
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[siege] Can't gather what asset unloading keeps early: " + e.Message);
                return false;
            }
        }

        // Called from the engine, once for each of its helper threads and once for its own: we gather on the first.
        // Nothing may get out.
        private static IntPtr Begin(IntPtr filter, int most, IntPtr found, IntPtr state, IntPtr grow)
        {
            if (!gathered && !failed)
                lock (gate)
                    if (!gathered && !failed)
                        try
                        {
                            long start = Stopwatch.GetTimestamp();
                            gathering = true;
                            try { gather(); gathered = true; }
                            finally { gathering = false; }
                            Hold();
                            SiegeTrace.Unloading(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                        }
                        catch (Exception e)
                        {
                            failed = true;
                            Plugin.Log.LogError("[siege] Gathering what asset unloading keeps (SPT will at the stop): " + e);
                        }
            return original(filter, most, found, state, grow);
        }

        private sealed class GatherPatch : TargetedPatch
        {
            internal GatherPatch(MethodBase target) : base(target) { }

            private static bool skipped;

            // At the stop: already done, unless the stop didn't come from an unload that started where we gather.
            [PatchPrefix]
            private static bool Prefix()
            {
                skipped = !gathering && gathered;
                if (skipped) gathered = false;
                return !skipped;
            }

            [PatchPostfix]
            private static void Postfix()
            {
                if (gathering || skipped) return;
                Hold();
                SiegeTrace.Unloading(null);
            }
        }

        private static void Hold()
        {
            if (GCSettings.LatencyMode == GCLatencyMode.NoGCRegion) return;
            foreach (int mb in new[] { 256, 64, 16 })
            {
                try
                {
                    if (!GC.TryStartNoGCRegion((long)mb << 20, true)) continue;
                    holding = true;
                    if (!told) { told = true; Plugin.Log.LogInfo($"[siege] Asset unloads hold off .NET GCs while the engine has its threads stopped ({mb} MB{(early ? ", gathered early" : "")})."); }
                    return;
                }
                catch (ArgumentOutOfRangeException) { }
                catch (InvalidOperationException) { return; }
            }
            if (!told) { told = true; Plugin.Log.LogWarning("[siege] Couldn't hold off .NET GCs for an asset unload: the game can freeze in one."); }
        }

        /// <summary>Each frame: any unload's world is going again by then.</summary>
        internal static void Release()
        {
            gathered = failed = false;
            if (!holding) return;
            holding = false;
            try { if (GCSettings.LatencyMode == GCLatencyMode.NoGCRegion) GC.EndNoGCRegion(); }
            catch (InvalidOperationException) { }
        }
    }
}
