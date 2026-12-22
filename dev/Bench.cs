using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.Hideout;
using HarmonyLib;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.AI;

namespace HideoutSiege.Dev
{
    /// <summary>
    /// SIEGE_BENCH: the frame rate of a siege, measured the same way each run so a change can be compared.
    ///  - In the preparation time: from the same spots in the hideout each run (standing back from its areas, looking at
    ///    them), each one's frames and the renderer's counts; at the first spot, with the world's camera off for a few
    ///    seconds too, which splits drawing from everything else.
    ///  - Through the waves (you can't be hurt and don't shoot; attackers die after SIEGE_AUTOKILL seconds): each wave's
    ///    and break's frames, how many attackers were up, and how much of each frame went on this mod, the AI and SAIN.
    /// Every result is a "[bench]" line; "[bench] Done." at the end.
    /// </summary>
    internal static class Bench
    {
        internal static readonly bool On = Environment.GetEnvironmentVariable("SIEGE_BENCH") != null;
        private static bool started;
        private static MonoBehaviour host;

        private static void Say(string text) => DevDriver.Log.LogInfo("[bench] " + text);

        internal static void Setup()
        {
            if (!On) return;
            DevDriver.TestRules(() => { SiegeRules.Prepare = 150f; SiegeRules.VaryPrep = false; SiegeRules.SiegeEvents = false; });
            Patch();
        }

        internal static void Tick(MonoBehaviour driver, Player me)
        {
            if (!On || me == null) return;
            if (!started && SiegeState.Phase == SiegePhase.Prep)
            {
                started = true;
                host = driver;
                driver.StartCoroutine(Run(me));
            }
        }

        // ---- timing a few parts ----------------------------------------------------------------------------------------

        private static readonly Dictionary<MethodBase, int> slot = new Dictionary<MethodBase, int>();
        private static readonly List<string> names = new List<string>();
        private static double[] spent = new double[0];
        private static readonly double tick = 1000.0 / Stopwatch.Frequency;

        private static void Patch()
        {
            var h = new Harmony("jrs.hideoutsiege.dev.bench");
            void Add(string name, MethodBase m)
            {
                if (m == null) { Say("Not timed (not found): " + name); return; }
                try
                {
                    slot[m] = names.Count;
                    names.Add(name);
                    h.Patch(m, new HarmonyMethod(typeof(Bench), nameof(Started)), new HarmonyMethod(typeof(Bench), nameof(Stopped)));
                }
                catch (Exception e) { Say($"Not timed ({e.Message}): {name}"); }
            }
            MethodBase Short(string assembly, string type, string method)
            {
                var a = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => x.GetName().Name == assembly);
                if (a == null) return null;
                foreach (var t in AccessTools.GetTypesFromAssembly(a))
                    if (t != null && t.Name == type) { var m = AccessTools.DeclaredMethod(t, method); if (m != null) return m; }
                return null;
            }
            Add("siege Update", AccessTools.Method(typeof(Plugin), "Update"));
            Add("siege OnGUI", AccessTools.Method(typeof(Plugin), "OnGUI"));
            Add("siege AI layer", AccessTools.Method(typeof(SiegePush), nameof(SiegePush.Wants)));
            Add("AI (all bots)", AccessTools.Method(typeof(AICoreController), "Update"));
            Add("SAIN", Short("SAIN", "SAINBotController", "Update"));
            Add("game world", AccessTools.Method(typeof(GameWorld), "Update"));
            spent = new double[names.Count];
        }

        private static void Started(out long __state) => __state = Stopwatch.GetTimestamp();

        private static void Stopped(MethodBase __originalMethod, long __state)
        {
            if (slot.TryGetValue(__originalMethod, out int i)) spent[i] += (Stopwatch.GetTimestamp() - __state) * tick;
        }

        // ---- the run ---------------------------------------------------------------------------------------------------

        private static IEnumerator Run(Player me)
        {
            yield return new WaitForSecondsRealtime(4f);
            int cap = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            Say($"Screen {Screen.width}x{Screen.height} {Screen.fullScreenMode}, display {Display.main.systemWidth}x{Display.main.systemHeight}, focused {Application.isFocused}; " +
                $"frame cap {cap}, vsync {vsync}: uncapped for the run. Shadows {QualitySettings.shadows} at {QualitySettings.shadowDistance:F0} m, " +
                $"{QualitySettings.pixelLightCount} pixel lights, LOD bias {QualitySettings.lodBias:F1}. Attackers at once {SiegeRules.AttackersAtOnce}, smarter attackers {SiegeRules.SmarterAttackers}. " +
                $"GPU {SystemInfo.graphicsDeviceName}, CPU {SystemInfo.processorType} ({SystemInfo.processorCount} threads).");
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            StartCounters();

            Vector3 home = me.Position;
            Vector2 facing = me.Rotation;
            var spots = Spots(me);
            Say($"{spots.Count} spots to measure from.");
            int n = 0;
            foreach (var (name, stand, look) in spots)
            {
                n++;
                yield return Look(me, stand, look);
                // The siege's drawing less (SiegeLean) on, as it comes, then off, at the same spot.
                yield return Measure($"spot {n} ({name}), lean ON", 6f);
                SiegeLean.TestOff = true;
                yield return new WaitForSecondsRealtime(1.5f);
                yield return Measure($"spot {n} ({name}), lean OFF", 6f);
                SiegeLean.TestOff = false;
                yield return new WaitForSecondsRealtime(1.5f);
                if (n == spots.Count) yield return EachPart(n, name);
                if (n == 1)
                {
                    // The same, without the world drawn: what's left is the game, the AI and the mods.
                    var eye = Camera.main;
                    if (eye != null)
                    {
                        eye.enabled = false;
                        yield return new WaitForSecondsRealtime(1f);
                        yield return Measure($"spot 1 with the world camera off", 4f);
                        eye.enabled = true;
                        yield return new WaitForSecondsRealtime(1f);
                    }
                }
            }
            me.Teleport(home, true);
            me.Rotation = facing;
            Say("Spots done: on to the waves.");
            if (SiegeState.Phase == SiegePhase.Prep) SiegeState.CountdownUntil = Mathf.Min(SiegeState.CountdownUntil, Time.time + 3f);

            fighting = true;
            segment = SiegeState.Phase;
            segmentWave = SiegeState.Wave;
            Clear();
            float flip = Time.realtimeSinceStartup + Turn;
            while (SiegeLauncher.InSiege && SiegeState.Phase != SiegePhase.Won && SiegeState.Phase != SiegePhase.Lost && SiegeState.Phase != SiegePhase.None)
            {
                yield return null;
                Frame();
                // By turns, a second's settling not counted after each change.
                if (Time.realtimeSinceStartup >= flip)
                {
                    SiegeLean.TestOff = !SiegeLean.TestOff;
                    flip = Time.realtimeSinceStartup + Turn;
                    settleUntil = Time.realtimeSinceStartup + 1f;
                }
            }
            SiegeLean.TestOff = false;
            fighting = false;
            Report(segment.ToString() + (segmentWave > 0 ? " " + segmentWave : ""));
            Say(Totals());
            Application.targetFrameRate = cap;
            QualitySettings.vSyncCount = vsync;
            StopCounters();
            Say("Done.");
        }

        // Where to stand: back from each of the hideout's main areas, looking at it, the same each run (areas in a fixed order).
        private static List<(string Name, Vector3 Stand, Vector3 Look)> Spots(Player me)
        {
            var list = new List<(string, Vector3, Vector3)> { ("where you wake", me.Position, me.Position + Quaternion.Euler(0f, me.Rotation.x, 0f) * Vector3.forward * 5f + Vector3.up * 1.5f) };
            var wanted = new[] { EAreaType.Generator, EAreaType.Workbench, EAreaType.MedStation, EAreaType.Security, EAreaType.Vents, EAreaType.IntelligenceCenter, EAreaType.ShootingRange };
            var areas = UnityEngine.Object.FindObjectsOfType<HideoutArea>().Where(a => a != null && a.AreaTemplate != null).ToList();
            int mask = LayersMaskController.HighPolyWithTerrainMask;
            foreach (var type in wanted)
            {
                var area = areas.FirstOrDefault(a => a.AreaTemplate.Type == type);
                if (area == null) continue;
                Vector3 at = area.transform.position + Vector3.up * 1f;
                (Vector3 Stand, float Score)? best = null;
                for (int i = 0; i < 12; i++)
                {
                    Vector3 way = Quaternion.Euler(0f, i * 30f, 0f) * Vector3.forward;
                    foreach (float back in new[] { 4f, 3f, 5.5f })
                    {
                        if (!NavMesh.SamplePosition(at + way * back, out var floor, 1f, NavMesh.AllAreas)) continue;
                        Vector3 eye = floor.position + Vector3.up * 1.6f;
                        if (Physics.Linecast(eye, at, mask, QueryTriggerInteraction.Ignore)) continue;
                        float score = back + i * .01f;
                        if (best == null || score > best.Value.Score) best = (floor.position, score);
                    }
                }
                if (best != null) list.Add((type.ToString(), best.Value.Stand, at));
            }
            return list;
        }

        // At the busiest spot: the main part (the nearest lights' shadows) and each one new since the first measuring
        // alone, the others off; then each preset.
        private static IEnumerator EachPart(int n, string name)
        {
            bool shadows = Plugin.LeanShadows.Value, bodies = Plugin.LeanBodies.Value, animators = Plugin.LeanAnimators.Value, reflections = Plugin.LeanReflections.Value;
            int lights = Plugin.LeanLights.Value;
            float distance = Plugin.LeanDistance.Value, detail = Plugin.LeanDetail.Value;
            void Only(System.Action set) { Plugin.LeanPreset.Value = SiegeLeanPreset.Off; set(); }
            foreach (var (label, set) in new (string, System.Action)[]
                     {
                         ("nearest lights only", () => Only(() => Plugin.LeanLights.Value = 4)),
                         ("props' animation only", () => Only(() => Plugin.LeanAnimators.Value = true)),
                         ("reflections only", () => Only(() => Plugin.LeanReflections.Value = true)),
                         ("preset Balanced", () => Plugin.LeanPreset.Value = SiegeLeanPreset.Balanced),
                         ("preset Fast", () => Plugin.LeanPreset.Value = SiegeLeanPreset.Fast),
                     })
            {
                set();
                yield return new WaitForSecondsRealtime(1.5f);
                yield return Measure($"spot {n} ({name}), {label}", 6f);
            }
            Plugin.LeanShadows.Value = shadows;
            Plugin.LeanLights.Value = lights;
            Plugin.LeanDistance.Value = distance;
            Plugin.LeanDetail.Value = detail;
            Plugin.LeanBodies.Value = bodies;
            Plugin.LeanAnimators.Value = animators;
            Plugin.LeanReflections.Value = reflections;
            yield return new WaitForSecondsRealtime(1.5f);
        }

        private static IEnumerator Look(Player me, Vector3 stand, Vector3 at)
        {
            me.Teleport(stand, true);
            Vector3 look = at - (stand + Vector3.up * 1.6f);
            me.Rotation = new Vector2(Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg, -Mathf.Asin(Mathf.Clamp(look.normalized.y, -1f, 1f)) * Mathf.Rad2Deg);
            yield return new WaitForSecondsRealtime(2f);
        }

        private static IEnumerator Measure(string what, float seconds)
        {
            Clear();
            float end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end) { yield return null; Frame(); }
            Report(what);
        }

        // ---- what each frame's like ------------------------------------------------------------------------------------

        private static bool fighting;
        private const float Turn = 15f;
        private static float settleUntil;
        // Each wave's frames with the lean on and off, apart.
        private static readonly List<float> onFrames = new List<float>(), offFrames = new List<float>();
        private static readonly List<float> allOn = new List<float>(), allOff = new List<float>();
        private static SiegePhase segment;
        private static int segmentWave;
        private static readonly List<float> frames = new List<float>();
        private static readonly Dictionary<string, List<double>> counts = new Dictionary<string, List<double>>();
        private static double[] parts = new double[0];
        private static int gcAtStart, botFrames;
        private static long botSum;
        private static int botMost;
        // The whole run's waves together.
        private static readonly List<float> allFightFrames = new List<float>();

        private static void Clear()
        {
            frames.Clear();
            counts.Clear();
            onFrames.Clear();
            offFrames.Clear();
            parts = new double[names.Count];
            for (int i = 0; i < spent.Length; i++) spent[i] = 0;
            gcAtStart = GC.CollectionCount(0);
            botFrames = 0;
            botSum = 0;
            botMost = 0;
        }

        private static void Frame()
        {
            if (fighting)
            {
                var phase = SiegeState.Phase;
                if (phase != segment || SiegeState.Wave != segmentWave)
                {
                    if (frames.Count > 0) Report(segment + (segmentWave > 0 ? " " + segmentWave : ""));
                    segment = phase;
                    segmentWave = SiegeState.Wave;
                    Clear();
                    return;
                }
            }
            float ms = Time.unscaledDeltaTime * 1000f;
            frames.Add(ms);
            if (fighting && segment == SiegePhase.Fighting) allFightFrames.Add(ms);
            if (fighting && Time.realtimeSinceStartup >= settleUntil)
            {
                (SiegeLean.TestOff ? offFrames : onFrames).Add(ms);
                if (segment == SiegePhase.Fighting) (SiegeLean.TestOff ? allOff : allOn).Add(ms);
            }
            for (int i = 0; i < spent.Length && i < parts.Length; i++) { parts[i] += spent[i]; spent[i] = 0; }
            Sample();
            int bots = 0;
            try
            {
                var owners = Singleton<IBotGame>.Instantiated ? Singleton<IBotGame>.Instance.BotsController?.Bots?.BotOwners : null;
                if (owners != null) foreach (var b in owners) if (b != null && !b.IsDead) bots++;
            }
            catch (Exception) { }
            botFrames++;
            botSum += bots;
            if (bots > botMost) botMost = bots;
            Spike(ms, bots);
        }

        // ---- what a long frame was --------------------------------------------------------------------------------------

        // Each frame over 50 ms in the siege, with what changed in it (bots up, a GC) and what was logged just before: what
        // the 1% lows are made of. At most 80 a run.
        private static int spikes, lastBots = -1, lastGc = -1;
        private static Recent recent;

        private static void Spike(float ms, int bots)
        {
            int gc = GC.CollectionCount(0);
            if (recent == null) { recent = new Recent(); BepInEx.Logging.Logger.Listeners.Add(recent); }
            if (ms > 50f && lastBots >= 0 && spikes < 80 && SiegeState.Phase != SiegePhase.None)
            {
                spikes++;
                string said = string.Join(" | ", recent.Since(clock.ElapsedMilliseconds - (long)ms - 150));
                Say(FormattableString.Invariant($"Spike {ms:F0} ms in {SiegeState.Phase} {SiegeState.Wave}: bots {lastBots}->{bots}, GCs +{gc - lastGc}, lean {(SiegeLean.TestOff ? "off" : "on")}. Logged: {(said.Length > 0 ? said : "nothing")}"));
            }
            lastBots = bots;
            lastGc = gc;
        }

        private static readonly Stopwatch clock = Stopwatch.StartNew();

        // The last lines logged by anyone (off the main thread too), with when.
        private sealed class Recent : BepInEx.Logging.ILogListener
        {
            private readonly Queue<(long At, string Line)> lines = new Queue<(long, string)>();

            public void LogEvent(object sender, BepInEx.Logging.LogEventArgs e)
            {
                string text = e.Data?.ToString() ?? "";
                if (text.StartsWith("[bench]")) return;
                if (text.Length > 140) text = text.Substring(0, 140);
                lock (lines)
                {
                    lines.Enqueue((clock.ElapsedMilliseconds, e.Source.SourceName + ": " + text));
                    while (lines.Count > 30) lines.Dequeue();
                }
            }

            internal List<string> Since(long at)
            {
                lock (lines) return lines.Where(l => l.At >= at).Select(l => l.Line).Take(4).ToList();
            }

            public void Dispose() { }
        }

        private static void Report(string what)
        {
            if (frames.Count < 10) return;
            var sorted = frames.OrderBy(f => f).ToList();
            float mean = sorted.Average(), median = sorted[sorted.Count / 2], p99 = sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * .99f))];
            float worst = sorted[sorted.Count - 1];
            int over50 = sorted.Count(f => f > 50f);
            string timed = string.Join(", ", names.Select((name, i) => FormattableString.Invariant($"{name} {parts[i] / frames.Count:F2}")));
            string extra = string.Join(", ", counts.Where(c => c.Value.Count > 0).Select(c => FormattableString.Invariant($"{c.Key} {c.Value.Average():F0}")));
            if (fighting) Say($"{what}: lean ON {Brief(onFrames)} | lean OFF {Brief(offFrames)}");
            Say(FormattableString.Invariant($"{what}: {frames.Count} frames, {1000f / mean:F0} fps average ({mean:F1} ms), median {1000f / median:F0} fps, 1% low {1000f / p99:F0} fps, worst {worst:F0} ms, {over50} over 50 ms, {GC.CollectionCount(0) - gcAtStart} GCs; bots up {(botFrames > 0 ? (double)botSum / botFrames : 0):F1} (most {botMost}). Per frame (ms): {timed}. {extra}"));
        }

        private static string Brief(List<float> list)
        {
            if (list.Count < 10) return "-";
            var sorted = list.OrderBy(f => f).ToList();
            float mean = sorted.Average(), p99 = sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * .99f))];
            return FormattableString.Invariant($"{sorted.Count} frames, {1000f / mean:F0} fps average, 1% low {1000f / p99:F0} fps");
        }

        private static string Totals()
        {
            Say($"ALL WAVES: lean ON {Brief(allOn)} | lean OFF {Brief(allOff)}");
            if (allFightFrames.Count == 0) return "No fighting frames.";
            var sorted = allFightFrames.OrderBy(f => f).ToList();
            float mean = sorted.Average(), p99 = sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * .99f))], p999 = sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * .999f))];
            return FormattableString.Invariant($"ALL WAVES: {sorted.Count} frames, {1000f / mean:F0} fps average, median {1000f / sorted[sorted.Count / 2]:F0} fps, 1% low {1000f / p99:F0} fps, 0.1% low {1000f / p999:F0} fps, {sorted.Count(f => f > 50f)} frames over 50 ms, worst {sorted[sorted.Count - 1]:F0} ms.");
        }

        // ---- the renderer's own counts ---------------------------------------------------------------------------------

        private static readonly List<(string Name, ProfilerRecorder Recorder, bool Time)> recorders = new List<(string, ProfilerRecorder, bool)>();

        private static void StartCounters()
        {
            foreach (var (category, name, isTime) in new[]
                     {
                         (ProfilerCategory.Render, "Batches Count", false), (ProfilerCategory.Render, "SetPass Calls Count", false),
                         (ProfilerCategory.Render, "Shadow Casters Count", false), (ProfilerCategory.Render, "Triangles Count", false),
                         (ProfilerCategory.Internal, "Main Thread", true), (ProfilerCategory.Internal, "CPU Main Thread Frame Time", true),
                         (ProfilerCategory.Internal, "CPU Render Thread Frame Time", true), (ProfilerCategory.Internal, "GPU Frame Time", true),
                         (ProfilerCategory.Memory, "GC Allocated In Frame", false),
                     })
            {
                try { recorders.Add((name, ProfilerRecorder.StartNew(category, name, 1), isTime)); }
                catch (Exception e) { Say($"No {name}: {e.Message}"); }
            }
            Say("Counters: " + string.Join(", ", recorders.Select(r => $"{r.Name} {(r.Recorder.Valid ? "yes" : "no")}")) + ".");
        }

        private static void Sample()
        {
            foreach (var (name, recorder, isTime) in recorders)
            {
                if (!recorder.Valid) continue;
                long v = recorder.LastValue;
                if (v <= 0) continue;
                string key = isTime ? name + " ms" : name;
                if (!counts.TryGetValue(key, out var list)) counts[key] = list = new List<double>();
                list.Add(isTime ? v / 1e6 : v);
            }
        }

        private static void StopCounters()
        {
            foreach (var r in recorders) r.Recorder.Dispose();
            recorders.Clear();
        }
    }
}
