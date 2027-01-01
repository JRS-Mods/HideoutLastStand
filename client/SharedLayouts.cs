using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using System.Text.Json.Serialization;
using SPTushonka.Common.Http;
using UnityEngine;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    /// <summary>
    /// What other mods keep of a hideout's layout, as it is in the shared hideout. Hideout Interiors (the decorations and things
    /// put about), Hideout Extensions (moved areas, floor plans) and this mod (which room each area has) each keep a file
    /// per profile in BepInEx\config, named by the profile's id. In the shared hideout each is told the id's "shared", so they
    /// read and write jrs.hideout*.shared.json instead. As you go in (and each time the hideout's reloaded), the server's
    /// copies are written there; while you're in, one that's saved is sent to the server, and the others hear of the change and
    /// fetch it (Refresh), and each mod sees its file has changed and shows it.
    /// All by reflection: a mod that isn't installed is left alone.
    /// </summary>
    internal static class SharedLayouts
    {
        internal const string Id = "shared";

        /// <summary>
        /// Whether the other mods' files are the shared ones'. On from going in until the shared hideout has been unloaded, which is
        /// later than leaving: a mod that saves its layout as the hideout unloads must still write the shared file, not your own.
        /// </summary>
        internal static bool Active;

        // Each file as the server has it (or as we last sent it), by name: a write that changes nothing isn't sent.
        private static readonly Dictionary<string, string> known = new Dictionary<string, string>();
        private static readonly ConcurrentDictionary<string, float> saved = new ConcurrentDictionary<string, float>();
        private static FileSystemWatcher watcher;

        private sealed class FilesAnswer
        {
            public Dictionary<string, string> Files = new Dictionary<string, string>();
            // The hideout's version when they were read: a layout change after it is one this game hasn't got.
            public long Version = -1;
        }

        /// <summary>The hideout's version the layout files were last fetched at (0: not known, every change counts).</summary>
        internal static long DownloadedAt { get; private set; }

        // Every plugin has loaded by now.
        internal static void Patch()
        {
            // Hideout Extensions: its areas' layout and floor plans. Everything it keeps for the profile goes by this id.
            try
            {
                var type = AccessTools.TypeByName("HideoutExtensions.HideoutScene");
                var method = type == null ? null : AccessTools.Method(type, "ProfileId");
                if (method != null)
                {
                    new ExtensionsIdPatch(method).Enable();
                    Plugin.Log.LogInfo("[siege] shared: Hideout Extensions' layout and plans are the shared hideout's while you're in it.");
                }
                else if (type != null) Plugin.Log.LogWarning("[siege] shared: Hideout Extensions has changed (no ProfileId): its layout won't be shared.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] shared: Hideout Extensions: " + e.Message); }
            // Hideout Interiors: its decorations, things and cameras, each by a file name made here.
            try
            {
                var type = AccessTools.TypeByName("HideoutInteriors.Interiors");
                var method = type == null ? null : AccessTools.Method(type, "KeptIn");
                if (method != null)
                {
                    new InteriorsFilePatch(method).Enable();
                    interiors = type;
                    Plugin.Log.LogInfo("[siege] shared: Hideout Interiors' decorations are the shared hideout's while you're in it.");
                }
                else if (type != null) Plugin.Log.LogWarning("[siege] shared: Hideout Interiors has changed (no KeptIn): its decorations won't be shared.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] shared: Hideout Interiors: " + e.Message); }
        }

        private static Type interiors;

        private static void ExtensionsId(ref string __result)
        {
            if (Active && !string.IsNullOrEmpty(__result)) __result = Id;
        }

        private sealed class ExtensionsIdPatch : TargetedPatch
        {
            internal ExtensionsIdPatch(MethodBase target) : base(target) { }

            [PatchPostfix]
            private static void Postfix(ref string __result) => ExtensionsId(ref __result);
        }

        private static void InteriorsFile(ref string id)
        {
            if (Active && !string.IsNullOrEmpty(id)) id = Id;
        }

        private sealed class InteriorsFilePatch : TargetedPatch
        {
            internal InteriorsFilePatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static void Prefix(ref string id) => InteriorsFile(ref id);
        }

        /// <summary>This mod's own rooms file's profile: the shared one's, while you're in it.</summary>
        internal static string FileId(string own) => Active ? Id : own;

        // Hideout Interiors remembers which profile's things it has up: made to look again.
        private static void ForgetInteriors()
        {
            try { if (interiors != null) AccessTools.Field(interiors, "profileId")?.SetValue(null, null); }
            catch (Exception) { }
        }

        private static string Folder => BepInEx.Paths.ConfigPath;

        private static bool Ours(string name) => name.StartsWith("jrs.hideout", StringComparison.Ordinal) && name.EndsWith(".shared.json", StringComparison.Ordinal);

        /// <summary>The server's copies written to the config folder (on a background thread), and any left over from before taken away.</summary>
        internal static void Download()
        {
            DownloadedAt = 0;
            RefreshFailed = false;
            lock (refreshGate) refreshedFor = 0;
            lock (known) arrived.Clear();
            try
            {
                string body = RequestHandler.PostJson(SiegeIds.RouteSharedFiles, "{}");
                var answer = string.IsNullOrEmpty(body) ? null : Json.Read<FilesAnswer>(body);
                var served = answer?.Files ?? new Dictionary<string, string>();
                int written = 0;
                lock (known)
                {
                    foreach (var pair in served)
                    {
                        if (!Ours(pair.Key)) continue;
                        string path = Path.Combine(Folder, pair.Key);
                        known[pair.Key] = pair.Value;
                        if (File.Exists(path) && File.ReadAllText(path) == pair.Value) continue;
                        File.WriteAllText(path, pair.Value);
                        written++;
                    }
                    // Ones from an older shared hideout that the server's no longer got: not this one's.
                    foreach (string path in Directory.GetFiles(Folder, "jrs.hideout*.shared.json"))
                    {
                        string name = Path.GetFileName(path);
                        if (served.ContainsKey(name) || !Ours(name)) continue;
                        File.Delete(path);
                        known.Remove(name);
                    }
                }
                DownloadedAt = Math.Max(0, answer?.Version ?? 0);
                lock (refreshGate) refreshedFor = DownloadedAt;
                Plugin.Log.LogInfo($"[siege] shared: {served.Count} layout files from the server, {written} written here (version {DownloadedAt}).");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] shared: couldn't fetch the shared layouts: " + e.Message); }
            ForgetInteriors();
        }

        internal static void Watch(bool on)
        {
            try
            {
                if (watcher != null) { watcher.EnableRaisingEvents = false; watcher.Dispose(); watcher = null; }
                saved.Clear();
                ForgetInteriors();
                if (!on) return;
                watcher = new FileSystemWatcher(Folder, "jrs.hideout*.shared.json") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName };
                FileSystemEventHandler heard = (_, e) => { if (Ours(e.Name)) saved[e.Name] = Time.realtimeSinceStartup; };
                watcher.Changed += heard;
                watcher.Created += heard;
                watcher.Renamed += (_, e) => { if (Ours(e.Name)) saved[e.Name] = Time.realtimeSinceStartup; };
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] shared: couldn't watch the layout files: " + e.Message); }
        }

        // ---- someone else's changes, while you're in ----

        // Files of this game's on their way to the server, and when each last got there: the server's copy of one isn't written over
        // it until it has this game's (a copy fetched while it was on its way could be the one from before it). One of each at a time.
        private static readonly HashSet<string> onItsWay = new HashSet<string>();
        private static readonly Dictionary<string, long> arrived = new Dictionary<string, long>();
        private static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        private static readonly object refreshGate = new object();
        private static int refreshWanted, refreshDone;
        // The latest change by someone else that a fetch has been started for (or the hideout's files were fetched at).
        private static long refreshedFor;
        private static bool refreshing;
        private static int roomsWritten;

        /// <summary>Someone else's layout changes are being fetched and written here.</summary>
        internal static bool Refreshing { get { lock (refreshGate) return refreshing; } }

        /// <summary>The last refresh couldn't be done: the hideout's loaded again before a layout's edited (it'd be edited out of date).</summary>
        internal static volatile bool RefreshFailed;

        /// <summary>The siege's own rooms file written by a refresh since this was last asked (once each).</summary>
        internal static bool RoomsWritten() => System.Threading.Interlocked.Exchange(ref roomsWritten, 0) == 1;

        /// <summary>
        /// Someone else saved a layout file: the server's copies are fetched (off the main thread) and written here, and each mod
        /// that keeps one sees its file has changed and shows it, with the hideout up. Only a file the server has a different copy of
        /// is written, and never one this game has saved that hasn't reached the server yet (that one's the newer). Nothing's taken
        /// away. Asked again while it's at it, it goes once more when it's done.
        /// </summary>
        internal static void Refresh()
        {
            if (!Active) return;
            lock (refreshGate)
            {
                refreshWanted++;
                if (refreshing) return;
                refreshing = true;
            }
            System.Threading.Tasks.Task.Run(() =>
            {
                while (true)
                {
                    int doing;
                    lock (refreshGate)
                    {
                        if (refreshDone >= refreshWanted || !Active) { refreshing = false; return; }
                        doing = refreshWanted;
                    }
                    bool ok = RefreshNow();
                    lock (refreshGate) refreshDone = doing;
                    RefreshFailed = !ok;
                }
            });
        }

        /// <summary>
        /// Someone else's layout change, at this version of the shared hideout: fetched, unless a fetch has been started since one
        /// at it or later was heard (the server keeps the file before it tells anyone, so that fetch has it). The position poll says
        /// so first, and the hideout's changes again a moment later.
        /// </summary>
        internal static void RefreshFor(long version)
        {
            if (!Active) return;
            lock (refreshGate)
            {
                if (version <= refreshedFor) return;
                refreshedFor = version;
            }
            Refresh();
        }

        /// <summary>Until a refresh under way is done (at most a few seconds). False if it's still going, or it failed.</summary>
        internal static async System.Threading.Tasks.Task<bool> Settled(float seconds = 8f)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (Refreshing && Time.realtimeSinceStartup < until) await System.Threading.Tasks.Task.Delay(50);
            return !Refreshing && !RefreshFailed;
        }

        private static bool RefreshNow()
        {
            try
            {
                long asked = clock.ElapsedTicks;
                string body = RequestHandler.PostJson(SiegeIds.RouteSharedFiles, "{}");
                var answer = string.IsNullOrEmpty(body) ? null : Json.Read<FilesAnswer>(body);
                if (answer?.Files == null) throw new Exception("no answer");
                var written = new List<string>();
                var kept = new List<string>();
                lock (known)
                {
                    if (!Active) return true;
                    foreach (var pair in answer.Files)
                    {
                        string name = pair.Key;
                        if (!Ours(name) || pair.Value == null) continue;
                        known.TryGetValue(name, out string was);
                        if (was == pair.Value) continue;
                        // This game's own copy is on its way, or got there after the server's was read: the server's may be older.
                        if (onItsWay.Contains(name) || (arrived.TryGetValue(name, out long at) && at >= asked)) { kept.Add(name); continue; }
                        string path = Path.Combine(Folder, name);
                        string here = File.Exists(path) ? File.ReadAllText(path) : null;
                        if (here == pair.Value) { known[name] = here; continue; }
                        // Saved here a moment ago and waiting to be sent: that's the newer, and the others get it once it's sent.
                        if (here != null && here != was && saved.ContainsKey(name)) { kept.Add(name); continue; }
                        known[name] = pair.Value;
                        Swap(path, pair.Value);
                        written.Add(name);
                        if (name.StartsWith("jrs.hideoutsiege.rooms.", StringComparison.Ordinal)) System.Threading.Interlocked.Exchange(ref roomsWritten, 1);
                    }
                }
                if (written.Count > 0)
                {
                    Plugin.Log.LogInfo($"[siege] shared: someone else's layout changes written here, shown live: {string.Join(", ", written)}.");
                    // The mods look at their files on the next frame, not when they next would (SharedCarry.LayoutWritten).
                    System.Threading.Interlocked.Exchange(ref freshlyWritten, 1);
                }
                if (kept.Count > 0) Plugin.Log.LogInfo($"[siege] shared: kept this game's newer copy of {string.Join(", ", kept)} (it's on its way to the server).");
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[siege] shared: couldn't fetch someone else's layout changes (the hideout's loaded again before a layout's edited): " + e.Message);
                return false;
            }
        }

        // Written whole or not at all: a mod reading it at the same moment never sees half of it.
        private static void Swap(string path, string content)
        {
            string temp = path + ".siege-new";
            for (int tries = 0; ; tries++)
            {
                try
                {
                    File.WriteAllText(temp, content);
                    if (File.Exists(path)) File.Replace(temp, path, null);
                    else File.Move(temp, path);
                    return;
                }
                catch (IOException) when (tries < 4) { System.Threading.Thread.Sleep(100); }
                catch (UnauthorizedAccessException) when (tries < 4) { System.Threading.Thread.Sleep(100); }
            }
        }

        // ---- your own, for starting the shared hideout from ----

        // What was last sent of your own layouts, so the same again isn't.
        private static string ownSent;
        private static readonly object ownGate = new object();

        /// <summary>
        /// Your own layout files (named by your profile's id), as the shared ones would be named, so the shared hideout can start as a
        /// copy of your hideout even while you're not there. Hideout Interiors' decorations under Hideout Extensions' old name are left
        /// out where Interiors' own file is there too (Interiors reads its own first).
        /// </summary>
        internal static Dictionary<string, string> Own(string profileId)
        {
            var files = new Dictionary<string, string>();
            if (string.IsNullOrEmpty(profileId)) return files;
            string tail = "." + profileId + ".json";
            foreach (string path in Directory.GetFiles(Folder, "jrs.hideout*" + tail))
            {
                string name = Path.GetFileName(path);
                if (!name.EndsWith(tail, StringComparison.Ordinal)) continue;
                string asShared = name.Substring(0, name.Length - tail.Length) + ".shared.json";
                if (!Ours(asShared) || asShared.Count(c => c == '.') != 4) continue;
                if (asShared.StartsWith("jrs.hideoutextensions.", StringComparison.Ordinal)
                    && File.Exists(Path.Combine(Folder, "jrs.hideoutinteriors." + name.Substring("jrs.hideoutextensions.".Length)))) continue;
                files[asShared] = File.ReadAllText(path);
            }
            return files;
        }

        /// <summary>Your own layouts sent to the server if they've changed since they last were. Off the main thread.</summary>
        internal static void SendOwn(string profileId)
        {
            if (string.IsNullOrEmpty(profileId)) return;
            lock (ownGate)
            {
                try
                {
                    var files = Own(profileId);
                    string body = Json.Write(new { Files = files });
                    if (body == ownSent) return;
                    RequestHandler.PostJson(SiegeIds.RouteSharedOwn, body);
                    ownSent = body;
                    Plugin.Log.LogInfo($"[siege] shared: your own layouts sent to the server ({files.Count} files), for starting the shared hideout from.");
                }
                catch (Exception e) { Plugin.Log.LogWarning("[siege] shared: couldn't send your own layouts: " + e.Message); }
            }
        }

        // Layout files on their way to the server.
        private static int sending;

        // How long a saved file's left before it's sent: the mods swap a whole new file in, and this only lets a write or two in a
        // row go as one (the others see it about a quarter of a second after it's saved).
        private const float SendAfter = .1f;

        /// <summary>A layout file's been saved and hasn't reached the server yet.</summary>
        internal static bool Sending => !saved.IsEmpty || System.Threading.Volatile.Read(ref sending) > 0;

        // Someone else's layout files written here off the main thread, and the mods not yet told.
        private static int freshlyWritten;

        /// <summary>Every frame: a file that's been saved goes to the server a moment later (read and sent off the main thread).</summary>
        internal static void Update()
        {
            if (System.Threading.Interlocked.Exchange(ref freshlyWritten, 0) == 1) SharedCarry.LayoutWritten();
            if (saved.IsEmpty) return;
            if (!SharedHideout.In || !Active) { saved.Clear(); return; }
            float now = Time.realtimeSinceStartup;
            mainNow = now;
            foreach (var pair in saved)
            {
                if (now - pair.Value < SendAfter) continue;
                string name = pair.Key;
                lock (known)
                {
                    // The one before still on its way: this one goes after it, so the server never ends up with the older.
                    if (onItsWay.Contains(name)) continue;
                    // On its way from here: a refresh meanwhile doesn't write the server's older copy over it.
                    onItsWay.Add(name);
                }
                System.Threading.Interlocked.Increment(ref sending);
                // Before it's read: a write after this is heard again and sent after it.
                saved.TryRemove(name, out _);
                System.Threading.Tasks.Task.Run(() => Send(name));
            }
        }

        // The main thread's clock at its last look, for the sends off it.
        private static volatile float mainNow;

        private static void Send(string name)
        {
            try
            {
                string content;
                try { content = File.ReadAllText(Path.Combine(Folder, name)); }
                catch (IOException)
                {
                    // Still being written: looked at again in half a second. (By the main thread's clock: Unity's can't be
                    // read off it, and reading it here threw, so a file caught mid-write was never sent.)
                    saved[name] = mainNow + .5f - SendAfter;
                    return;
                }
                // Half-written by a mod that writes in place (the rest of the write is heard, and it's sent then), or not a layout at all.
                if (!Whole(content))
                {
                    Plugin.Log.LogWarning($"[siege] shared: {name} isn't whole just now; it's sent when it's next saved.");
                    return;
                }
                lock (known)
                {
                    if (known.TryGetValue(name, out string was) && was == content) return;
                    known[name] = content;
                }
                RequestHandler.PostJson(SiegeIds.RouteSharedFile, Json.Write(new { Name = name, Content = content }));
                Plugin.Log.LogInfo($"[siege] shared: sent {name} ({content.Length} characters) to the server.");
            }
            catch (Exception e) { Plugin.Log.LogWarning($"[siege] shared: couldn't send {name}: {e.Message}"); }
            finally
            {
                lock (known)
                {
                    onItsWay.Remove(name);
                    arrived[name] = clock.ElapsedTicks;
                }
                System.Threading.Interlocked.Decrement(ref sending);
            }
        }

        private static bool Whole(string content)
        {
            if (string.IsNullOrWhiteSpace(content)) return false;
            try { Json.Parse(content); return true; }
            catch (System.Text.Json.JsonException) { return false; }
        }
    }
}
