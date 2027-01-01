using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.AI;

namespace HideoutSiege.Dev
{
    /// <summary>
    /// SIEGE_PERF: measures, in the siege's preparation time (made long for it), what the 3 December changes save.
    ///  - Guns taken off the racks one after another, as a player takes them: each Take's frames, the worst of them, how long
    ///    until the gun's yours. SIEGE_PERF_NOWARM turns the rehearsal (SiegeWarmup) off for the run, to compare.
    ///  - The shutters, from where the most of them are in sight, up and down, and from somewhere none are: the frames and the
    ///    renderer's counts with them drawn as one (now) and slat by slat (before), taking turns.
    /// Every result is a "[perf]" line; "[perf] All done." at the end.
    /// </summary>
    internal static class Perf
    {
        internal static readonly bool On = Environment.GetEnvironmentVariable("SIEGE_PERF") != null;
        private static bool started;

        private static void Say(string text) => DevDriver.Log.LogInfo("[perf] " + text);

        /// <summary>From the driver's Awake, after its other test timings.</summary>
        internal static void Setup()
        {
            if (!On) return;
            DevDriver.TestRules(() => { SiegeRules.Prepare = 300f; SiegeRules.VaryPrep = false; });
            SiegeWarmup.TestOff = Environment.GetEnvironmentVariable("SIEGE_PERF_NOWARM") != null;
            Say($"This run: the rehearsal {(SiegeWarmup.TestOff ? "OFF" : "on")}, 300 s to prepare.");
        }

        internal static void Tick(MonoBehaviour host, Player me)
        {
            if (!On || started || SiegeState.Phase != SiegePhase.Prep || me == null) return;
            started = true;
            host.StartCoroutine(Run(me));
        }

        private static IEnumerator Run(Player me)
        {
            yield return new WaitForSecondsRealtime(5f);
            int cap = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            Say($"The game's frame cap {cap}, vsync {vsync}, {Screen.width}x{Screen.height}, focused {Application.isFocused}: uncapped for the measuring.");
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            StartCounters();
            yield return Guard(Takes(me), "takes");
            if (Environment.GetEnvironmentVariable("SIEGE_PERF_NOSHUTTERS") == null) yield return Guard(Shutters(me), "shutters");
            Application.targetFrameRate = cap;
            QualitySettings.vSyncCount = vsync;
            StopCounters();
            Say("All done.");
        }

        // A part that throws is logged and the rest goes on.
        private static IEnumerator Guard(IEnumerator part, string name)
        {
            while (true)
            {
                object current;
                try
                {
                    if (!part.MoveNext()) yield break;
                    current = part.Current;
                }
                catch (Exception e) { Say($"The {name} part failed: {e}"); yield break; }
                yield return current;
            }
        }

        // ---- taking guns off the racks ---------------------------------------------------------------------------

        private static IEnumerator Takes(Player me)
        {
            var world = Singleton<GameWorld>.Instance;
            var owner = (Singleton<AbstractGame>.Instance as BaseLocalGame<EftGamePlayerOwner>)?.PlayerOwner ?? (GamePlayerOwner)UnityEngine.Object.FindObjectOfType<GamePlayerOwner>();
            if (owner == null) { Say("No player owner: no takes."); yield break; }
            // Guns hung on the racks (held still there): your own laid out, and the copies of your real racks'.
            var guns = world.LootList.OfType<LootItem>()
                .Where(l => l != null && l.Item is Weapon && (SiegeGear.IsRackGear(l) || (l.RigidBody != null && l.RigidBody.isKinematic)))
                .OrderBy(l => (l.transform.position - me.Position).sqrMagnitude).ToList();
            Say($"{guns.Count} guns on the racks; taking up to 5.");
            int done = 0;
            foreach (var loot in guns)
            {
                if (done >= 5) break;
                if (loot == null || loot.Item == null) continue;
                var item = loot.Item;
                string name = item.Name.Localized();
                var solid = loot.GetComponentInChildren<Collider>();
                Vector3 at = solid != null ? solid.bounds.center : loot.transform.position;
                Vector3 from = new Vector3(at.x, at.y, at.z);
                // As the driver's own take test stands at them: the first rack from its open side, the second from its other.
                if (Mathf.Abs(at.x + 2.7f) < .3f) from.x += 1f;
                else if (Mathf.Abs(at.x + 3.4f) < .3f) from.x -= 1f;
                else from += new Vector3(.7f, 0f, .7f);
                if (NavMesh.SamplePosition(from, out var floor, 2f, NavMesh.AllAreas)) from = floor.position;
                me.Teleport(from, true);
                Vector3 look = at - (from + Vector3.up * 1.45f);
                me.Rotation = new Vector2(Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg, -Mathf.Asin(look.normalized.y) * Mathf.Rad2Deg);
                // A second to settle, measured: the frames as they are here, to tell a stall from the room's usual.
                var calm = new List<float>();
                float settle = Time.realtimeSinceStartup + 1.5f;
                while (Time.realtimeSinceStartup < settle) { yield return null; calm.Add(Time.unscaledDeltaTime * 1000f); }
                // The game looks at it as soon as you face it: the worst of those frames is the first look's cost.
                float looking = calm.Count > 0 ? calm.Max() : 0f;
                var actions = InteractionContextHelper.GetAvailableActions(owner, loot);
                var take = actions?.Actions?.FirstOrDefault(a => a.Name == "Take");
                if (take == null) { Say($"{name}: no Take offered ({actions?.Error ?? "no actions"}): skipped."); continue; }
                float usual = Median(calm.Skip(calm.Count / 3).ToList());
                int gcBefore = GC.CollectionCount(0);
                var watch = Stopwatch.StartNew();
                take.Action();
                double call = watch.Elapsed.TotalMilliseconds;
                var frames = new List<float>();
                double mine = -1;
                float end = Time.realtimeSinceStartup + 3f;
                while (Time.realtimeSinceStartup < end)
                {
                    yield return null;
                    frames.Add(Time.unscaledDeltaTime * 1000f);
                    if (mine < 0 && item.Owner == me.InventoryController) mine = watch.Elapsed.TotalMilliseconds;
                }
                done++;
                float worst = frames.Count > 0 ? frames.Max() : 0f;
                float stall = frames.Where(f => f > usual * 2f + 5f).Sum(f => f - usual);
                Say(FormattableString.Invariant($"Take {done}: {name}: worst frame while looking at it {looking:F0} ms; the Take itself {call:F1} ms; worst frame after {worst:F0} ms (usual here {usual:F1} ms); {frames.Count(f => f > 50f)} frames over 50 ms; {stall:F0} ms of stall in all; {GC.CollectionCount(0) - gcBefore} garbage collections; yours after {(mine < 0 ? "never (3 s)" : mine.ToString("F0") + " ms")}. Frames: {string.Join(" ", frames.Take(12).Select(f => f.ToString("F0")))}"));
                float rest = Time.realtimeSinceStartup + 1.5f;
                while (Time.realtimeSinceStartup < rest) yield return null;
            }
        }

        // ---- the shutters ------------------------------------------------------------------------------------------

        private static IEnumerator Shutters(Player me)
        {
            var all = SiegeShutters.All.Where(s => s != null && s.gameObject.activeInHierarchy).ToList();
            if (all.Count == 0) { Say("No shutters in this siege: nothing to measure."); yield break; }
            int mask = LayersMaskController.HighPolyWithTerrainMask;
            // Where the most are in sight: a few steps either side of each, looking at it.
            (Vector3 Stand, Vector3 Look, int Seen) best = (Vector3.zero, Vector3.zero, -1);
            foreach (var s in all)
                foreach (float side in new[] { -1f, 1f })
                    foreach (float back in new[] { 3f, 5f, 8f })
                    {
                        Vector3 want = s.position + s.forward * side * back;
                        if (!NavMesh.SamplePosition(want, out var floor, 1f, NavMesh.AllAreas)) continue;
                        Vector3 eye = floor.position + Vector3.up * 1.6f;
                        Vector3 aim = s.position + Vector3.up * 1f;
                        int seen = all.Count(t => InSight(eye, aim - eye, t.position + Vector3.up * 1.1f, mask));
                        if (seen > best.Seen) best = (floor.position, aim, seen);
                    }
            if (best.Seen < 1) { Say("Nowhere with a shutter in sight found."); yield break; }
            // And somewhere none are: the same spot, turned round, if that has none in sight.
            Vector3 bestEye = best.Stand + Vector3.up * 1.6f;
            Vector3 away = bestEye - (best.Look - bestEye);
            int seenAway = all.Count(t => InSight(bestEye, away - bestEye, t.position + Vector3.up * 1.1f, mask));
            Say(FormattableString.Invariant($"{all.Count} shutters. Standing at {best.Stand:F1}: {best.Seen} of them in sight; turned round, {seenAway}."));

            string was = SiegeState.Get("shutters");
            foreach (bool down in new[] { false, true })
            {
                SiegeState.Set("shutters", new string(down ? '1' : '0', SiegeShutters.All.Count));
                yield return Look(me, best.Stand, best.Look);
                yield return new WaitForSecondsRealtime(3.5f);
                yield return Compare(down ? "down, in sight" : "up, in sight");
            }
            // Turned round, with them down (the most to draw when they're seen).
            yield return Look(me, best.Stand, away);
            yield return Compare("down, out of sight");
            SiegeState.Set("shutters", was);
            SiegeShutters.TestSeparate = false;
            SiegeShutters.TestRedraw();
        }

        private static bool InSight(Vector3 eye, Vector3 facing, Vector3 target, int mask)
        {
            Vector3 to = target - eye;
            if (to.magnitude > 30f || Vector3.Angle(facing, to) > 45f) return false;
            // Up to just short of it: what's in between, not the shutter itself.
            return !Physics.Linecast(eye, target - to.normalized * .5f, mask, QueryTriggerInteraction.Ignore);
        }

        private static IEnumerator Look(Player me, Vector3 stand, Vector3 at)
        {
            me.Teleport(stand, true);
            Vector3 look = at - (stand + Vector3.up * 1.6f);
            me.Rotation = new Vector2(Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg, -Mathf.Asin(look.normalized.y) * Mathf.Rad2Deg);
            yield return new WaitForSecondsRealtime(1.5f);
        }

        // Taking turns, three times each: drawn as one, then slat by slat. Each turn's first second isn't counted.
        private static IEnumerator Compare(string what)
        {
            var results = new Dictionary<bool, (List<float> Frames, Dictionary<string, List<double>> Counts)>
            {
                [false] = (new List<float>(), new Dictionary<string, List<double>>()),
                [true] = (new List<float>(), new Dictionary<string, List<double>>()),
            };
            for (int turn = 0; turn < 3; turn++)
                foreach (bool separate in new[] { false, true })
                {
                    SiegeShutters.TestSeparate = separate;
                    SiegeShutters.TestRedraw();
                    yield return new WaitForSecondsRealtime(1f);
                    float end = Time.realtimeSinceStartup + 5f;
                    while (Time.realtimeSinceStartup < end)
                    {
                        yield return null;
                        results[separate].Frames.Add(Time.unscaledDeltaTime * 1000f);
                        Sample(results[separate].Counts);
                    }
                }
            SiegeShutters.TestSeparate = false;
            SiegeShutters.TestRedraw();
            string Line(bool separate)
            {
                var (frames, counts) = results[separate];
                frames.Sort();
                float mean = frames.Average(), median = frames[frames.Count / 2], p95 = frames[(int)(frames.Count * .95f)];
                string extra = string.Join(", ", counts.Where(c => c.Value.Count > 0).Select(c => FormattableString.Invariant($"{c.Key} {c.Value.Average():F1}")));
                return FormattableString.Invariant($"{(separate ? "slat by slat (before)" : "as one (now)")}: {frames.Count} frames, mean {mean:F2} ms ({1000f / mean:F0} fps), median {median:F2}, 95th {p95:F2}; {extra}");
            }
            Say($"Shutters {what}: " + Line(false));
            Say($"Shutters {what}: " + Line(true));
            float saved = results[true].Frames.Average() - results[false].Frames.Average();
            Say(FormattableString.Invariant($"Shutters {what}: {saved:F2} ms a frame less as one."));
        }

        // ---- the renderer's own counts, where the game lets them be read --------------------------------------------

        private static readonly List<(string Name, ProfilerRecorder Recorder, bool Time)> recorders = new List<(string, ProfilerRecorder, bool)>();
        private static readonly FrameTiming[] timing = new FrameTiming[1];
        private static bool frameTimings;

        private static void StartCounters()
        {
            foreach (var (category, name, isTime) in new[]
                     {
                         (ProfilerCategory.Render, "Draw Calls Count", false), (ProfilerCategory.Render, "Batches Count", false),
                         (ProfilerCategory.Render, "SetPass Calls Count", false), (ProfilerCategory.Render, "Shadow Casters Count", false),
                         (ProfilerCategory.Render, "Triangles Count", false),
                         (ProfilerCategory.Internal, "Main Thread", true), (ProfilerCategory.Render, "Render Thread", true),
                         (ProfilerCategory.Render, "Camera.Render", true), (ProfilerCategory.Internal, "PlayerLoop", true),
                     })
            {
                try
                {
                    var r = ProfilerRecorder.StartNew(category, name, 1);
                    recorders.Add((name, r, isTime));
                }
                catch (Exception e) { Say($"No {name}: {e.Message}"); }
            }
            try { frameTimings = FrameTimingManager.IsFeatureEnabled(); } catch (Exception) { frameTimings = false; }
            Say("Counters: " + string.Join(", ", recorders.Select(r => $"{r.Name} {(r.Recorder.Valid ? "yes" : "no")}")) + $"; frame timings {(frameTimings ? "yes" : "no")}.");
        }

        private static void Sample(Dictionary<string, List<double>> into)
        {
            foreach (var (name, recorder, isTime) in recorders)
            {
                if (!recorder.Valid) continue;
                long v = recorder.LastValue;
                if (v <= 0) continue;
                string key = isTime ? name + " ms" : name;
                if (!into.TryGetValue(key, out var list)) into[key] = list = new List<double>();
                list.Add(isTime ? v / 1e6 : v);
            }
            if (!frameTimings) return;
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, timing) < 1) return;
            void Add(string key, double v) { if (v <= 0) return; if (!into.TryGetValue(key, out var list)) into[key] = list = new List<double>(); list.Add(v); }
            Add("cpu main ms", timing[0].cpuMainThreadFrameTime);
            Add("cpu render ms", timing[0].cpuRenderThreadFrameTime);
            Add("gpu ms", timing[0].gpuFrameTime);
        }

        private static void StopCounters()
        {
            foreach (var r in recorders) r.Recorder.Dispose();
            recorders.Clear();
        }

        private static float Median(List<float> values)
        {
            if (values.Count == 0) return 0f;
            values.Sort();
            return values[values.Count / 2];
        }
    }
}
