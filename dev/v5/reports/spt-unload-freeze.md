# Asset unloads can freeze the game: ManagedReferenceRoots and the stopped world

**Versions:** SPTushonka 5.0.0, Il2CppInterop.Runtime 1.6.26+7a278fe, BepInEx 6.0.0-be.94, Unity 6000.5.7f1, EFT 1.3.5.48982, .NET 10.0.1626.57010 (coreclr 70751fcf), Fika 3.0.0.

**What happens:** the game stops responding during an asset unload (`Resources.UnloadUnusedAssets`, or a scene load's). It happens most often loading a raid with a lot of mods. Here it froze in 2 of 2 raid loads, with about 156,000 live wrappers at the time ("Asset unloading keeps 156056 objects").

There are two separate deadlocks. Both come from `il2cpp_stop_gc_world` suspending every il2cpp-attached thread wherever it is, the CoreCLR threads included.

## 1. A CoreCLR GC is under way on a thread the stop suspends

If the world stops while a CoreCLR GC runs on an attached thread, that GC can't finish until the world starts again. Anything that needs the GC finished then waits for good:

- `ManagedReferenceRoots.StopWorld` itself, returning from the original `il2cpp_stop_gc_world`: `JIT_PInvokeEndRarePath → Thread::RareDisablePreemptiveGC → GCHeap::WaitUntilGCComplete`.
- Any Il2CppInterop native hook reached while the world is stopped. Unity's liveness pass and its asset-GC helper threads call `MetadataCache::GetTypeInfoFromTypeDefinitionIndex`, which goes through the hook's `IL_STUB_ReversePInvoke(Int32)` and on to `JIT_ReversePInvokeEnterRare2 → … → WaitUntilGCComplete`.

```
main thread (.NET thread 2)
  coreclr  WKS::GCHeap::WaitUntilGCComplete+0x30
  coreclr  Thread::RareDisablePreemptiveGC+0x1db
  coreclr  JIT_PInvokeEndRarePath+0x3e
  Il2CppInterop.Runtime.Injection.ManagedReferenceRoots.StopWorld()

an attached CoreCLR thread, suspended by the stop
  coreclr  ScanConsecutiveHandlesWithUserData+0x34
  ...
  coreclr  WKS::gc_heap::mark_phase+0x457
  coreclr  WKS::gc_heap::garbage_collect+0x4de
  coreclr  WKS::gc_heap::trigger_gc_for_alloc+0x26
  coreclr  RhpNewVariableSizeObject+0x23
  HideoutSiege.Dev.Stress.Churn()
```

Taking StopWorld's own transition out of it, with a native stub that calls the original, only moves the hang one step on. The main thread then waits in `IL_STUB_ReversePInvoke(Int32)` (the MetadataCache hook) under UnityPlayer's `from_statics` call.

**Repro:** at the main menu, run 4 threads attached with `il2cpp_thread_attach(il2cpp_domain_get())`. Each loops `new byte[256 + n % 4096]`, plus `new Il2CppSystem.Object()` every 1024 iterations. Meanwhile, call `Resources.UnloadUnusedAssets()` on the main thread each time the last one is done. It froze within 10 unloads. With a no-GC region from before the stop (see the fix below), 150 of 150 went through.

## 2. A thread is suspended holding one of Unity's allocator locks

Unity's unload is UnityPlayer+0xe9450 in this build. On the main thread it runs these steps:

1. Calls `il2cpp_unity_liveness_allocate_struct` (+0xe9b6e, +0xe9d05): once for each asset-GC helper thread (23 here), and once for itself.
2. Takes the write side of the memory manager's page-level lock (+0xe9dd1, at `MemoryManager+0x2108`, lock word at +0xc080).
3. Calls `il2cpp_stop_gc_world` (+0xe9dd6). That reaches SPT's `StopWorld`, so `PrepareRoot` runs and then the original.
4. Releases the page lock (+0xe9df5).
5. The helper threads mark (+0x120c150), while the main thread marks too and runs `from_statics`. The main thread then waits for the helpers (+0xe9ec7). Only after that does it call `il2cpp_start_gc_world`.

A Unity job worker that is il2cpp-attached can free memory in the window between steps 2 and 3. It takes its allocator's lock first (the threaded DynamicHeapAllocator of a DualThreadAllocator), then waits for the read side of the page lock. The stop suspends it there, still holding the allocator's lock. In step 5 the helpers allocate from that same allocator (`operator new`), and they wait on its lock forever. The main thread waits on them.

```
main thread (it stopped the world, so it isn't suspended)
  KERNELBASE  WaitForSingleObjectEx
  UnityPlayer+0x152fc62
  UnityPlayer+0xe9ec7         waiting for the helpers to finish marking
  UnityPlayer+0x1204d36 ... UnityMain

3 asset-GC helper threads (not suspended)
  KERNELBASE  WaitOnAddress
  UnityPlayer+0x1513f74       allocator lock
  UnityPlayer+0x15134cf
  UnityPlayer+0x1514354
  UnityPlayer+0x1512bd1       operator new
  UnityPlayer+0x11ba730
  UnityPlayer+0x120c3a1
  UnityPlayer+0x120c1d8       marking
  UnityPlayer+0x120e1b6       helper thread's loop

job worker (suspended by the stop)
  KERNELBASE  WaitOnAddress
  UnityPlayer+0xfc484         page lock, read side
  UnityPlayer+0x1515c00
  UnityPlayer+0x1515962
  UnityPlayer+0x151c6f0       DualThreadAllocator free
  UnityPlayer+0x151ca05
  UnityPlayer+0x151d07b       MemoryManager free
  UnityPlayer+0x1319d6a
  UnityPlayer+0x14dd594       running a job
```

Unity on its own holds the page lock only across the stop, a matter of microseconds, so this rarely happens without mods. SPT's `PrepareRoot` runs inside that window. It does a full `GC.Collect()`, then `CollectLive`, then `il2cpp_array_new`, then one write barrier per object, which comes to about 60 ms with 156,000 wrappers. That is long enough for a loading raid's job workers to walk into it. With deadlock 1 already worked around, 2 of 2 raid loads still froze this way.

## Suggested fix

- **Gather earlier.** Also hook `il2cpp_unity_liveness_allocate_struct`, the way `il2cpp_stop_gc_world` is hooked now. Run `PrepareRoot` on its first call of an unload, which comes before Unity takes any of those locks. Then skip `PrepareRoot` in `StopWorld` when it has already run for this unload. The `from_statics` stub consumes the root array as it does now.
- **Keep CoreCLR GCs from running across the stopped world.** Call `GC.TryStartNoGCRegion(budget, true)` right after gathering, and end the region once the world has started again. Hooking `il2cpp_start_gc_world` would give the exact moment; we end it on the next frame instead. Starting a no-GC region runs a GC first, so no GC is under way when the stop comes, and none can start until the region ends.

The mod works around both for now (Tushonka: Hideout Last Stand, `client/UnloadFreeze.cs`). It does what's above, through `EngineImports.TryFindSlot`/`Swap` by reflection and a Harmony prefix on `PrepareRoot`. It would be better in Il2CppInterop itself: every mod's managed references are in the root, and every player has the same job workers.
