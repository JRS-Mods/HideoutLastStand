using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using BepInEx.Logging;
using Comfort.Common;
using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>
    /// A diagnostic log of everything the mod does and everything it touches, in BepInEx\HideoutSiege.trace.log (the last
    /// game's kept as HideoutSiege.trace.prev.log). Every line has the time, the frame and where you were (the menu, your own
    /// or the shared hideout, a siege and its wave), which LogOutput.log has none of. In it:
    /// - every line this mod logs, and the lines of the mods it works with (Hideout Extensions and Interiors, K9, PIT, Fika);
    ///   warnings and errors from any mod;
    /// - every error and exception Unity logs, with its stack, marked OURS when this mod's code is in it (Unity's own log
    ///   doesn't reach LogOutput.log with some mod lists);
    /// - every exception thrown out of a game method this mod patches (each gets a finalizer that notes it and throws it on,
    ///   so nothing changes), naming the method;
    /// - long frames (a hitch), what each part of the mod's per-frame work costs when it's slow, and every 30 s the frame rate,
    ///   memory and what each part reports (the crew, the shared hideout, the siege);
    /// - a summary of what went wrong at each return to the menu and at quit.
    /// Written on a background thread: nothing waits on the disk.
    /// </summary>
    internal static class SiegeTrace
    {
        private static readonly ConcurrentQueue<string> queue = new ConcurrentQueue<string>();
        private static readonly AutoResetEvent wake = new AutoResetEvent(false);
        private static Thread writer;
        private static string path;
        private static volatile bool running;
        private static volatile string where = "boot";
        private static volatile int frame;
        private static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();

        // What's gone wrong, by kind, with how often: the first few in full, then only counted.
        private static readonly ConcurrentDictionary<string, int> seen = new ConcurrentDictionary<string, int>();
        private const int FullTimes = 4;

        /// <summary>Gauges a part of the mod reports for the 30-second status line ("crew" → "3 walking of 3").</summary>
        private static readonly Dictionary<string, Func<string>> gauges = new Dictionary<string, Func<string>>();

        internal static bool On => running;

        internal static void Start()
        {
            if (running) return;
            try
            {
                string folder = BepInEx.Paths.BepInExRootPath;
                path = Path.Combine(folder, "HideoutSiege.trace.log");
                string prev = Path.Combine(folder, "HideoutSiege.trace.prev.log");
                if (File.Exists(path))
                {
                    if (File.Exists(prev)) File.Delete(prev);
                    File.Move(path, prev);
                }
                File.WriteAllText(path, $"Hideout Last Stand {Plugin.Version} trace, started {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n");
                running = true;
                writer = new Thread(Write) { IsBackground = true, Name = "Hideout Siege trace" };
                writer.Start();
                BepInEx.Logging.Logger.Listeners.Add(new Listener());
                Application.logMessageReceivedThreaded += Unity;
                Application.quitting += Quit;
                WatchHeld();
                Plugin.Log.LogInfo("[trace] Writing the trace log to " + path + ".");
            }
            catch (Exception e)
            {
                running = false;
                Plugin.Log.LogWarning("[trace] Couldn't start the trace log: " + e.Message);
            }
        }

        // ---- writing ----

        private static void Add(string level, string source, string text)
        {
            if (!running) return;
            double t = clock.Elapsed.TotalSeconds;
            queue.Enqueue($"{DateTime.Now:HH:mm:ss.fff} {t,8:F2}s f{frame,-6} [{where}] {level} {source}: {text}");
            if (queue.Count > 200) wake.Set();
        }

        private static void Write()
        {
            var batch = new StringBuilder();
            while (running)
            {
                wake.WaitOne(250);
                Flush(batch);
            }
            Flush(batch);
        }

        private static void Flush(StringBuilder batch)
        {
            batch.Length = 0;
            while (queue.TryDequeue(out string line)) batch.Append(line).Append('\n');
            if (batch.Length == 0) return;
            try { File.AppendAllText(path, batch.ToString()); }
            catch (Exception) { }
        }

        private static void Quit()
        {
            try
            {
                Summary("the game's closing");
                running = false;
                wake.Set();
                writer?.Join(1000);
                Flush(new StringBuilder());
            }
            catch (Exception) { }
        }

        // ---- what's logged ----

        // BepInEx's log: this mod's lines, the lines of the mods it works with, and any mod's warnings and errors.
        private sealed class Listener : ILogListener
        {
            public LogLevel LogLevelFilter => LogLevel.All;

            public void LogEvent(object sender, LogEventArgs e)
            {
                if (!running || e == null) return;
                string source = e.Source?.SourceName ?? "?";
                // Unity's own: taken with their stacks in Unity() instead.
                if (source == "Unity Log") return;
                bool mine = ReferenceEquals(e.Source, Plugin.Log.Source);
                bool bad = (e.Level & (LogLevel.Warning | LogLevel.Error | LogLevel.Fatal)) != 0;
                string text = e.Data?.ToString() ?? "";
                if (!mine && !bad && !Partner(source, text)) return;
                if (bad) Count((mine ? "ours " : source + " ") + e.Level + ": " + FirstLine(text));
                Add(e.Level == LogLevel.Info ? "INF" : e.Level == LogLevel.Warning ? "WRN" : e.Level == LogLevel.Error || e.Level == LogLevel.Fatal ? "ERR" : e.Level.ToString().Substring(0, 3).ToUpperInvariant(),
                    mine ? "siege" : source, text);
            }

            public void Dispose() { }
        }

        // The mods this one works with, and its own server requests.
        private static bool Partner(string source, string text)
        {
            if (source == "RequestHandler") return text.IndexOf("/hideoutsiege", StringComparison.Ordinal) >= 0 || text.IndexOf("pitfireteam", StringComparison.OrdinalIgnoreCase) >= 0;
            return source.IndexOf("Hideout", StringComparison.OrdinalIgnoreCase) >= 0 || source.IndexOf("K9", StringComparison.Ordinal) >= 0
                || source.IndexOf("pit", StringComparison.OrdinalIgnoreCase) >= 0 || source.IndexOf("Fika", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void Unity(string message, string stack, LogType type)
        {
            if (!running || (type != LogType.Exception && type != LogType.Error && type != LogType.Assert)) return;
            bool ours = (stack != null && (stack.IndexOf("HideoutSiege", StringComparison.Ordinal) >= 0 || stack.IndexOf("Siege", StringComparison.Ordinal) >= 0))
                        || (message != null && message.IndexOf("HideoutSiege", StringComparison.Ordinal) >= 0);
            string top = FirstLine(stack);
            int times = Count((ours ? "OURS " : "") + type + ": " + FirstLine(message) + " @ " + top);
            if (times > FullTimes) return;
            Add(type == LogType.Exception ? "EXC" : "ERR", ours ? "unity OURS" : "unity", message + "\n    " + Lines(stack, 14));
        }

        // Thrown out of a game method this mod patches (the original, or any mod's patch on it).
        private static Exception Thrown(Exception __exception, MethodBase __originalMethod)
        {
            if (__exception == null || !running) return __exception;
            try
            {
                string name = __originalMethod == null ? "?" : __originalMethod.DeclaringType?.FullName + "." + __originalMethod.Name;
                var inner = __exception is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : __exception;
                bool ours = (inner.StackTrace ?? "").IndexOf("HideoutSiege", StringComparison.Ordinal) >= 0;
                int times = Count("patched " + name + ": " + inner.GetType().Name + " " + FirstLine(inner.Message));
                if (times <= FullTimes)
                    Add("EXC", ours ? "patched OURS" : "patched", $"{name} threw {inner.GetType().Name}: {inner.Message}\n    {Lines(inner.StackTrace, 14)}");
            }
            catch (Exception) { }
            return __exception;
        }

        private static int Count(string key) => seen.AddOrUpdate(key, 1, (_, n) => n + 1);

        private static string FirstLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            int cut = text.IndexOf('\n');
            text = cut >= 0 ? text.Substring(0, cut) : text;
            return text.Length > 220 ? text.Substring(0, 220) : text.TrimEnd('\r');
        }

        private static string Lines(string text, int most)
        {
            if (string.IsNullOrEmpty(text)) return "(no stack)";
            var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(most);
            return string.Join("\n    ", lines);
        }

        // ---- every game method the mod patches gets a finalizer ----

        private sealed class ThrownPatch : TargetedPatch
        {
            internal ThrownPatch(MethodBase target) : base(target) { }

            [PatchFinalizer]
            [HarmonyPriority(Priority.Last)]
            private static Exception Finalizer(Exception __exception, MethodBase __originalMethod) => Thrown(__exception, __originalMethod);
        }

        private static readonly HashSet<MethodBase> wrapped = new HashSet<MethodBase>();
        private static float nextWrap;
        private static int wrapRounds;

        /// <summary>Every patched method of this mod's (as they're patched: some only once other mods have loaded) noted when it throws.</summary>
        internal static void WrapPatched()
        {
            if (!running) return;
            int added = 0, failed = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (var method in Harmony.GetAllPatchedMethods().ToList())
            {
                if (method == null || wrapped.Contains(method)) continue;
                var info = Harmony.GetPatchInfo(method);
                // Patched by this mod: a patch method of its own (other than this one).
                if (info == null || !info.Prefixes.Concat(info.Postfixes).Concat(info.Finalizers)
                    .Any(p => p.PatchMethod?.DeclaringType is Type t && t.Assembly == typeof(SiegeTrace).Assembly && t != typeof(ThrownPatch) && t.DeclaringType != typeof(UnloadFreeze))) continue;
                wrapped.Add(method);
                // Iterators and async methods: what they throw isn't thrown from here.
                try
                {
                    new ThrownPatch(method).Enable();
                    added++;
                }
                catch (Exception e)
                {
                    failed++;
                    Add("WRN", "trace", $"Couldn't watch {method.DeclaringType?.Name}.{method.Name}: {e.Message}");
                }
            }
            if (added > 0 || failed > 0)
                Add("INF", "trace", $"Watching {wrapped.Count - failed} patched game methods for exceptions (+{added} now, {failed} couldn't be, {sw.ElapsedMilliseconds} ms).");
        }

        // ---- the game's objects managed code holds ----

        // Asset unloading keeps every game object some mod's code still holds (Il2CppInterop roots them all): each unload says
        // what they are. There were 185000 loading a practice siege (2026-12-24), against about 1500 at boot.
        private static ConcurrentDictionary<IntPtr, WeakReference<Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase>> wrappers;

        private static void WatchHeld()
        {
            try
            {
                wrappers = AccessTools.Field(AccessTools.TypeByName("Il2CppInterop.Runtime.Runtime.Il2CppObjectPool"), "s_cache")?.GetValue(null)
                    as ConcurrentDictionary<IntPtr, WeakReference<Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase>>;
                if (wrappers == null) Add("WRN", "trace", "Can't see what asset unloading keeps: Il2CppInterop has changed.");
            }
            catch (Exception e) { Add("WRN", "trace", "Can't see what asset unloading keeps: " + e.Message); }
        }

        /// <summary>An asset unload's about to stop the engine's threads (see UnloadFreeze).</summary>
        internal static void Unloading(double? gatheredMs)
        {
            if (running && wrappers != null) Held(gatheredMs is double ms ? $"Asset unloading (gathered early, {ms:F0} ms) keeps" : "Asset unloading keeps");
        }

        // A managed delegate handed to the game: the method it calls says whose it is.
        private static FieldInfo delegateHeld;
        private static int heldAtLastCount;

        // Managed only, no engine calls: it also runs inside the engine's unload.
        private static void Held(string what)
        {
            try
            {
                var byType = new Dictionary<string, int>();
                var byDelegate = new Dictionary<string, int>();
                int n = 0;
                foreach (var pair in wrappers)
                {
                    if (!pair.Value.TryGetTarget(out var held)) continue;
                    n++;
                    var type = held.GetType();
                    string name = type.FullName ?? "?";
                    byType[name] = byType.TryGetValue(name, out int had) ? had + 1 : 1;
                    if (type.Name != "Il2CppToMonoDelegateReference") continue;
                    delegateHeld ??= AccessTools.Field(type, "ReferencedDelegate");
                    var m = (delegateHeld?.GetValue(held) as Delegate)?.Method;
                    string from = m == null ? "?" : $"{m.DeclaringType?.FullName}.{m.Name}";
                    byDelegate[from] = byDelegate.TryGetValue(from, out had) ? had + 1 : 1;
                }
                heldAtLastCount = wrappers.Count;
                string Top(Dictionary<string, int> d, int count) => string.Join(", ", d.OrderByDescending(p => p.Value).Take(count).Select(p => $"{p.Key} {p.Value}"));
                Add(n > 20000 ? "WRN" : "INF", "trace", $"{what} {n} game objects managed code holds: {Top(byType, 15)}."
                    + (byDelegate.Count > 0 ? $" Delegates given to the game, by what they call: {Top(byDelegate, 10)}." : ""));
            }
            catch (Exception e) { Add("WRN", "trace", "Couldn't count the game objects managed code holds: " + e.Message); }
        }

        // ---- every frame ----

        private static float lastFps = -1f, worst, periodStart, nextStatus = 30f, frames;
        private static float hitchesSince, lastHitchLine;
        private static int hitchCount;
        private static string lastWhere;

        /// <summary>Main thread, every frame: where you are, hitches, and now and then the status line.</summary>
        internal static void Tick()
        {
            if (!running) return;
            frame = Time.frameCount;
            float now = Time.realtimeSinceStartup, dt = Time.unscaledDeltaTime;
            // Patched methods: a few times in the first minutes (some are patched once other mods are up), then now and then.
            if (now >= nextWrap)
            {
                nextWrap = now + (wrapRounds++ < 12 ? 10f : 120f);
                try { WrapPatched(); }
                catch (Exception e) { Add("WRN", "trace", "Couldn't look for patched methods: " + e.Message); }
            }
            string here = Where();
            where = here;
            if (here != lastWhere)
            {
                if (lastWhere != null) Add("INF", "trace", $"--- {lastWhere} → {here}" + (Fov() is string fov ? $" ({fov})" : ""));
                if (here == "menu" && lastWhere != null && lastWhere != "boot") Summary("back at the menu");
                lastWhere = here;
                worst = 0f;
                frames = 0f;
                periodStart = now;
                return;
            }
            frames++;
            if (dt > worst) worst = dt;
            // A long frame (not while loading, when they're all long): noted with what the mod's parts cost if they were slow.
            if (dt > .1f && !Loading())
            {
                hitchCount++;
                if (now - lastHitchLine > 2f)
                {
                    lastHitchLine = now;
                    Add("HCH", "trace", $"{dt * 1000f:F0} ms frame ({hitchCount} long frames so far){Slow()}");
                }
            }
            if (now >= nextStatus)
            {
                nextStatus = now + 30f;
                float span = Mathf.Max(.01f, now - periodStart);
                var parts = new List<string> { $"{frames / span:F0} fps (worst {worst * 1000f:F0} ms)", $"heap {GC.GetTotalMemory(false) / 1048576f:F0} MB" };
                // Live and not yet collected alike: cheap enough every 30 s, and shows when they pile up.
                if (wrappers != null) parts.Add($"{wrappers.Count} game object wrappers");
                // Piling up: what they are, again only once they've grown by as many more.
                if (wrappers != null && wrappers.Count - heldAtLastCount > 25000) Held("Piling up:");
                if (Fov() is string fov) parts.Add(fov);
                lock (gauges)
                    foreach (var g in gauges)
                        try { string v = g.Value(); if (!string.IsNullOrEmpty(v)) parts.Add(g.Key + " " + v); }
                        catch (Exception) { }
                Add("STA", "trace", string.Join(" · ", parts));
                worst = 0f;
                frames = 0f;
                periodStart = now;
            }
            ResetCosts();
        }

        // The camera's field of view against the player's setting: a siege didn't keep a player's 90 (2026-12-24).
        private static string Fov()
        {
            try
            {
                var cam = EFT.CameraControl.CameraManager.Instance?.Camera;
                if (cam == null || !Singleton<EFT.Settings.SettingsManager>.Instantiated) return null;
                return $"FOV {cam.fieldOfView:F0}, setting {Singleton<EFT.Settings.SettingsManager>.Instance.Game.Settings.FieldOfView.Value}";
            }
            catch (Exception) { return null; }
        }

        private static bool Loading()
        {
            try
            {
                var screens = EFT.UI.Screens.EftScreenManager.Instance;
                return screens == null || screens.CurrentScreenController == null || Time.frameCount < 300;
            }
            catch (Exception) { return true; }
        }

        private static string Where()
        {
            try
            {
                var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                if (Interop.IsHideout(world)) return SharedHideout.In ? "hideout shared" : "hideout own";
                if (world != null)
                {
                    if (!SiegeLauncher.IsSiege(world.LocationId)) return "raid " + world.LocationId;
                    string mode = SiegeLauncher.CurrentMode;
                    return $"siege {(string.IsNullOrEmpty(mode) ? "invasion" : mode)} {SiegeState.Phase} w{SiegeState.Wave}/{SiegeState.TotalWaves}";
                }
                return SharedHideout.In ? "menu shared" : "menu";
            }
            catch (Exception) { return "?"; }
        }

        // ---- what the mod's per-frame parts cost ----

        private static readonly Dictionary<string, float> costs = new Dictionary<string, float>();

        /// <summary>A part of the mod's per-frame work took this long (only noted if it's over a millisecond).</summary>
        internal static void Cost(string part, float ms)
        {
            if (!running || ms < 1f) return;
            costs.TryGetValue(part, out float had);
            costs[part] = had + ms;
            if (ms > 50f) Add("SLW", "trace", $"{part} took {ms:F0} ms in one frame");
        }

        private static string Slow()
        {
            if (costs.Count == 0) return "";
            return "; the mod's slow parts this frame: " + string.Join(", ", costs.OrderByDescending(c => c.Value).Take(4).Select(c => $"{c.Key} {c.Value:F1} ms"));
        }

        private static void ResetCosts() { if (costs.Count > 0) costs.Clear(); }

        // ---- gauges and notes from the mod's parts ----

        internal static void Gauge(string name, Func<string> read)
        {
            lock (gauges) gauges[name] = read;
        }

        /// <summary>A line for the trace alone (too detailed for LogOutput.log).</summary>
        internal static void Note(string part, string text) => Add("DBG", part, text);

        // ---- summaries ----

        private static void Summary(string why)
        {
            if (seen.Count == 0) { Add("SUM", "trace", $"Nothing went wrong ({why})."); return; }
            var sb = new StringBuilder();
            sb.Append($"What went wrong so far ({why}): {seen.Count} kinds, {seen.Values.Sum()} times, {hitchCount} long frames.");
            foreach (var pair in seen.OrderByDescending(p => p.Key.StartsWith("OURS") || p.Key.StartsWith("ours") || p.Key.Contains("OURS")).ThenByDescending(p => p.Value).Take(25))
                sb.Append("\n    ").Append(pair.Value).Append("× ").Append(pair.Key);
            Add("SUM", "trace", sb.ToString());
        }
    }
}
