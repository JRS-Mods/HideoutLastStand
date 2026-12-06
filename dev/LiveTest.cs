using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using BepInEx.Logging;
using Comfort.Common;
using EFT;
using EFT.Hideout;
using Newtonsoft.Json;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HideoutSiege.Dev
{
    /// <summary>
    /// SIEGE_SHARED_LIVE=a|b, with SIEGE_SHARED and two games in the shared hideout: the live layouts, tried.
    /// A takes the extensions lock as Hideout Extensions does when an area's picked up, holds it while B tries to move one (B
    /// should be refused), then really carries the Kitchen home with Hideout Extensions (its mouse ray steered along a straight
    /// line for six seconds) and puts it down there as Backspace does. B should see the Kitchen move as it's carried, a moment
    /// behind, and end up home without loading the hideout again; both should then give Surveillance the room it left. Then A asks
    /// whether the Kitchen could go into Surveillance's room (it shouldn't), switches the generator off and on, and starts a build.
    /// B says what it sees all along, and times each of A's changes to the frame it shows here (both games are on one PC: one clock).
    /// </summary>
    internal static class LiveTest
    {
        private static ManualLogSource log;
        private static string shots;
        private static Type api;

        private static IEnumerator Wait(float seconds) { yield return new WaitForSecondsRealtime(seconds); }

        // When A put the Kitchen down (UTC ticks), for B to time what it sees by.
        private static string PutDownFile => Path.Combine(Path.GetTempPath(), "siege_live_putdown.txt");

        private static string Ms(long from, long to) => to == 0 ? "never" : $"{(to - from) / (double)TimeSpan.TicksPerMillisecond:F0} ms";

        // A's Kitchen as it carried it (ticks, x, z each frame), and A's changes as it made them (ticks, what), for B to time by.
        private static string CarryFile => Path.Combine(Path.GetTempPath(), "siege_live_carry_a.txt");
        private static string EventsFile => Path.Combine(Path.GetTempPath(), "siege_live_events_a.txt");

        private static void Event(string what)
        {
            try { File.AppendAllText(EventsFile, DateTime.UtcNow.Ticks + " " + what + "\n"); } catch (Exception) { }
        }

        private static List<(long Ticks, string What)> Events()
        {
            var list = new List<(long, string)>();
            try
            {
                if (!File.Exists(EventsFile)) return list;
                foreach (string line in File.ReadAllLines(EventsFile))
                {
                    int space = line.IndexOf(' ');
                    if (space > 0 && long.TryParse(line.Substring(0, space), out long t)) list.Add((t, line.Substring(space + 1)));
                }
            }
            catch (Exception) { }
            return list;
        }

        private const BindingFlags Any = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        // Hideout Extensions' mouse ray, while A carries the Kitchen: straight down onto the point it's steered to.
        private static Vector3 rayAt;
        private static bool steering;

        private static bool SteeredRay(ref Ray __result)
        {
            if (!steering) return true;
            __result = new Ray(rayAt + Vector3.up * 30f, Vector3.down);
            return false;
        }

        private static string F(float v) => v.ToString("F3", CultureInfo.InvariantCulture);

        private static Func<string, Action, bool> BeforeMove => api?.GetField("BeforeMove")?.GetValue(null) as Func<string, Action, bool>;
        private static Func<string, Vector3, string> CanPutDown => api?.GetField("CanPutDown")?.GetValue(null) as Func<string, Vector3, string>;

        private static Vector3 StandsAt(HideoutArea area)
        {
            var m = api?.GetMethod("StandsAt", new[] { typeof(HideoutArea) });
            return m != null ? (Vector3)m.Invoke(null, new object[] { area }) : area.transform.position;
        }

        private static HideoutArea Area(EAreaType type) =>
            Object.FindObjectsOfType<HideoutArea>(true).FirstOrDefault(a => a != null && a.Data?.Template != null && a.Data.Template.Type == type);

        private static bool Inside(SiegeRooms.Shape r, Vector3 p) => p.x >= r.Min.x && p.x <= r.Max.x && p.z >= r.Min.y && p.z <= r.Max.y;

        private static SiegeRooms.Shape RoomOf(Vector3 p) => SiegeRooms.Shapes().FirstOrDefault(r => Inside(r, p));

        private static string lastState;

        private static string State()
        {
            var rep = Singleton<HideoutRepresentation>.Instance;
            string ours = string.Join("; ", SiegeAreas.All.Select(t =>
            {
                string room = SiegeAreas.Roomless.Contains(t) ? "waiting for a room" : SiegeAreas.ShapeOf.TryGetValue(t, out var r) ? "in the " + r.Name : "?";
                string at = SiegeAreas.PartOf.TryGetValue(t, out var p) && p != null ? p.transform.position.ToString("F1") : "-";
                var d = rep.AreaDatas.FirstOrDefault(x => x.Template.Type == t);
                var panel = Object.FindObjectsOfType<AreaWorldPanel>(true).FirstOrDefault(x => x != null && x.Data == d);
                string icon = panel == null ? "no icon" : $"icon {(HarmonyLib.Traverse.Create(panel).Field("_isActive").GetValue<bool>() ? "on" : "off")} alpha {HarmonyLib.Traverse.Create(panel).Field("_targetIconAlpha").GetValue<float>():F0}";
                return $"{(int)t} {room} at {at}, level {d?.CurrentLevel} {d?.Status}, {icon}";
            }));
            var kitchen = Area(EAreaType.Kitchen);
            string k = kitchen == null ? "no Kitchen" : $"Kitchen stands at {StandsAt(kitchen):F1} ({RoomOf(StandsAt(kitchen))?.Name ?? "in no room"})";
            var gen = rep.AreaDatas.FirstOrDefault(d => d.Template.Type == EAreaType.Generator);
            var beh = gen?.Template.AreaBehaviour as GeneratorBehaviour;
            var energy = rep.EnergyController;
            string g = gen == null ? "no generator" : $"generator record {(gen.IsActive ? "on" : "off")}, switch {(energy._switchedOn ? "on" : "off")}, fuel {(beh?.SwitchedOn == true ? "on" : "off")}, burning {(beh?.IsWorking == true ? "yes" : "no")}, lights {(energy.IsEnergyGenerationOn ? "on" : "off")}";
            var building = new[] { EAreaStatus.Constructing, EAreaStatus.Upgrading, EAreaStatus.AutoUpgrading, EAreaStatus.ReadyToInstallConstruct, EAreaStatus.ReadyToInstallUpgrade };
            string b = string.Join(", ", rep.AreaDatas.Where(d => building.Contains(d.Status)).Select(d => $"{d.Template.Type} {d.CurrentLevel} {d.Status}"));
            return $"ours: {ours} | {k} | {g} | builds: {(b.Length > 0 ? b : "none")}";
        }

        private static void Say(string when, bool always = true)
        {
            string now = State();
            if (!always && now == lastState) return;
            lastState = now;
            log.LogInfo($"[test] live {when}: {now}");
        }

        private static void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(shots, name));

        internal static IEnumerator Run(string role, ManualLogSource logger, string shotFolder)
        {
            log = logger;
            shots = shotFolder;
            api = SiegeRooms.Api();
            if (api == null) { log.LogWarning("[test] live: no Hideout Extensions."); yield break; }
            // The overview: where areas are moved, and their icons are.
            if (SiegeLauncher.HideoutWalking) SiegeLauncher.ToOverview();
            yield return Wait(5f);
            Say("at the start");
            Shot($"live_{role}_start.png");
            if (role == "a") yield return A();
            else yield return B();
            log.LogInfo($"[test] live: {role} done.");
        }

        private static IEnumerator A()
        {
            var rep = Singleton<HideoutRepresentation>.Instance;
            try { File.Delete(PutDownFile); File.Delete(CarryFile); File.Delete(EventsFile); } catch (Exception) { }
            yield return Wait(3f);
            // Picked up.
            bool started = false;
            bool now = BeforeMove("Kitchen", () => started = true);
            float asked = Time.realtimeSinceStartup;
            while (!started && Time.realtimeSinceStartup - asked < 10f) yield return Wait(.25f);
            log.LogInfo($"[test] live a: picking up the Kitchen: answered {now}, started {started} after {Time.realtimeSinceStartup - asked:F1} s, holding the extensions lock: {SharedLocks.Holding("extensions")}.");
            // Held while B tries to move it (the lock's kept while nothing's moving yet: here, by asking again).
            for (int i = 0; i < 8; i++) { BeforeMove("Kitchen", () => { }); yield return Wait(1f); }
            long putDown;
            bool had;
            var mover = api.Assembly.GetType("HideoutExtensions.AreaMover");
            var kitchen = Area(EAreaType.Kitchen);
            var rayMethod = mover?.GetMethod("MouseRay", Any);
            if (mover == null || kitchen == null || rayMethod == null)
            {
                log.LogWarning($"[test] live a: can't carry the Kitchen with Hideout Extensions (mover {mover != null}, Kitchen {kitchen != null}, mouse ray {rayMethod != null}).");
                yield break;
            }
            // Carried home by Hideout Extensions itself, its mouse pointing along the way: six seconds from where it stands to home.
            var harmony = new HarmonyLib.Harmony("jrs.hideoutsiege.dev.livecarry");
            harmony.Patch(rayMethod, prefix: new HarmonyLib.HarmonyMethod(typeof(LiveTest).GetMethod(nameof(SteeredRay), Any)));
            var samples = new StringBuilder();
            try
            {
                object home = mover.GetMethod("HomeOf", Any).Invoke(null, new object[] { kitchen });
                Vector3 pivot = (Vector3)home.GetType().GetField("Pivot").GetValue(home);
                var layoutNow = (System.Collections.IDictionary)mover.GetField("layout", Any).GetValue(null);
                float x0 = 0f, z0 = 0f, yaw0 = 0f;
                had = layoutNow.Contains("Kitchen");
                if (had)
                {
                    object p = layoutNow["Kitchen"];
                    x0 = (float)p.GetType().GetField("X").GetValue(p);
                    z0 = (float)p.GetType().GetField("Z").GetValue(p);
                    yaw0 = (float)p.GetType().GetField("Yaw").GetValue(p);
                }
                mover.GetField("yaw", Any).SetValue(null, yaw0);
                rayAt = pivot + new Vector3(x0, 0f, z0);
                steering = true;
                mover.GetField("moving", Any).SetValue(null, kitchen);
                Event("carry start");
                log.LogInfo($"[test] live a: carrying the Kitchen home from ({F(x0)}, {F(z0)}) from its home spot, turned {yaw0:F0}°.");
            }
            catch (Exception e)
            {
                steering = false;
                harmony.UnpatchSelf();
                log.LogWarning("[test] live a: couldn't pick the Kitchen up: " + e);
                yield break;
            }
            {
                var layoutNow = (System.Collections.IDictionary)mover.GetField("layout", Any).GetValue(null);
                object home = mover.GetMethod("HomeOf", Any).Invoke(null, new object[] { kitchen });
                Vector3 pivot = (Vector3)home.GetType().GetField("Pivot").GetValue(home);
                Vector3 from = rayAt;
                float t0 = Time.realtimeSinceStartup, carryFor = 6f;
                bool told = false;
                while (Time.realtimeSinceStartup - t0 < carryFor)
                {
                    float f = (Time.realtimeSinceStartup - t0) / carryFor;
                    rayAt = Vector3.Lerp(from, pivot, f);
                    yield return null;
                    Vector3 at = kitchen.transform.position;
                    samples.Append(DateTime.UtcNow.Ticks).Append(' ').Append(F(at.x)).Append(' ').Append(F(at.z)).Append('\n');
                    if (!told && f > .5f)
                    {
                        told = true;
                        bool carrying = (bool)api.GetMethod("Carrying").Invoke(null, new object[] { null, 0f, 0f, 0f });
                        log.LogInfo($"[test] live a: half way, Hideout Extensions says it's carrying {(carrying ? "something" : "nothing")}; the extensions lock held: {SharedLocks.Holding("extensions")}.");
                    }
                }
                // Put down home, as Backspace does: the game's spot, saved.
                layoutNow.Remove("Kitchen");
                var placement = Activator.CreateInstance(mover.GetNestedType("Placement", Any));
                mover.GetMethod("Pose", Any).Invoke(null, new object[] { kitchen, home, placement });
                mover.GetMethod("Save", Any).Invoke(null, null);
                putDown = DateTime.UtcNow.Ticks;
                mover.GetMethod("Stop", Any).Invoke(null, null);
                steering = false;
                harmony.UnpatchSelf();
                try { mover.GetMethod("LightVacated", Any)?.Invoke(null, new object[] { true }); } catch (Exception) { }
                try { api.GetMethod("RaiseAreasMoved", Any)?.Invoke(null, null); } catch (Exception) { }
            }
            File.WriteAllText(CarryFile, samples.ToString());
            // When, for B (both games are on this PC: one clock).
            File.WriteAllText(PutDownFile, putDown.ToString());
            Event("put down");
            log.LogInfo($"[test] live a: the Kitchen put down where the game has it (it {(had ? "had" : "hadn't")} been moved).");
            // Heard, sent, and at the server.
            float sendUntil = Time.realtimeSinceStartup + 10f;
            while (!SharedLayouts.Sending && Time.realtimeSinceStartup < sendUntil && (DateTime.UtcNow.Ticks - putDown) < TimeSpan.TicksPerSecond) yield return null;
            while (SharedLayouts.Sending && Time.realtimeSinceStartup < sendUntil) yield return null;
            log.LogInfo($"[test] live a: the layout file reached the server {Ms(putDown, DateTime.UtcNow.Ticks)} after the put-down.");
            yield return Wait(8f);
            Say("after the put-down");
            Shot("live_a_put_down.png");
            // Into Surveillance's room: refused.
            if (SiegeAreas.ShapeOf.TryGetValue(SiegeAreas.Surveillance, out var room) && !SiegeAreas.Roomless.Contains(SiegeAreas.Surveillance))
            {
                var middle = new Vector3((room.Min.x + room.Max.x) / 2f, room.Floor, (room.Min.y + room.Max.y) / 2f);
                log.LogInfo($"[test] live a: could the Kitchen go into the {room.Name}? {CanPutDown?.Invoke("Kitchen", middle) ?? "yes"}");
                log.LogInfo($"[test] live a: could it go somewhere else? {CanPutDown?.Invoke("Kitchen", StandsAt(Area(EAreaType.Kitchen))) ?? "yes"}");
            }
            else log.LogWarning("[test] live a: Surveillance has no room after the put-down.");
            // The generator off, and on again.
            var overlay = Object.FindObjectOfType<HideoutScreenOverlay>();
            if (overlay != null)
            {
                Event("gen off");
                overlay.OnGeneratorSwitched(false);
                yield return Wait(8f);
                Say("with the generator switched off");
                Event("gen on");
                overlay.OnGeneratorSwitched(true);
                yield return Wait(8f);
                Say("with the generator switched on");
            }
            // A build that takes time.
            var d = rep.AreaDatas.FirstOrDefault(x => x.Status == EAreaStatus.ReadyToUpgrade && !SiegeAreas.Ours(x.Template.Type) && x.Template.Type != EAreaType.Generator
                && x.NextStage?.ConstructionTime != null && x.NextStage.ConstructionTime.Data > 0f && !x.NextStage.AutoUpgrade);
            if (d == null) { log.LogInfo("[test] live a: nothing ready to upgrade."); yield break; }
            log.LogInfo($"[test] live a: upgrading {d.Template.Type} from level {d.CurrentLevel} ({d.NextStage.ConstructionTime.Data:F0} s).");
            Event("upgrade " + d.Template.Type);
            _ = d.UpgradeAction();
            float pressed = Time.realtimeSinceStartup;
            while (d.Status == EAreaStatus.ReadyToUpgrade && Time.realtimeSinceStartup - pressed < 15f) yield return Wait(.5f);
            log.LogInfo($"[test] live a: {d.Template.Type} is {d.Status} after {Time.realtimeSinceStartup - pressed:F1} s.");
            // As long as the server says it takes (SPT's own rules can make it longer than the template's), and a little more.
            int done = rep.Areas?.FirstOrDefault(x => x.Type == (int)d.Template.Type)?.CompleteTime ?? 0;
            float left = done > 0 ? done - DateTimeExtensions.UtcNowUnixInt : d.NextStage.ConstructionTime.Data;
            log.LogInfo($"[test] live a: {d.Template.Type}'s build is done in {left:F0} s by the server.");
            float until = Time.realtimeSinceStartup + 150f;
            while (Time.realtimeSinceStartup < until && d.Status != EAreaStatus.ReadyToInstallUpgrade && d.Status != EAreaStatus.ReadyToInstallConstruct) yield return Wait(1f);
            yield return Wait(5f);
            Say($"with {d.Template.Type}'s build over");
            Shot("live_a_build.png");
        }

        // B: every change it shows to the generator's record and the stations' status, each with the frame's time.
        private static readonly List<(long Ticks, string What)> changes = new List<(long, string)>();
        private static bool recording;

        private static IEnumerator Record()
        {
            var rep = Singleton<HideoutRepresentation>.Instance;
            var was = new Dictionary<string, string>();
            while (recording)
            {
                long t = DateTime.UtcNow.Ticks;
                if (rep?.AreaDatas != null)
                    foreach (var d in rep.AreaDatas)
                    {
                        string key = d.Template.Type.ToString();
                        string now = d.Template.Type == EAreaType.Generator ? (d.IsActive ? "on" : "off") : d.Status.ToString();
                        if (was.TryGetValue(key, out string before) && before == now) continue;
                        if (before != null) changes.Add((t, key + " " + now));
                        was[key] = now;
                    }
                yield return null;
            }
        }

        // For each of A's changes, the first frame here that showed it.
        private static void Timings()
        {
            foreach (var (at, what) in Events())
            {
                string looking = what == "gen off" ? "Generator off" : what == "gen on" ? "Generator on" : what.StartsWith("upgrade ") ? what.Substring(8) + " " : null;
                if (looking == null) continue;
                var seen = changes.FirstOrDefault(c => c.Ticks >= at && (looking.EndsWith(" ") ? c.What.StartsWith(looking) && !c.What.EndsWith("ReadyToUpgrade") : c.What == looking));
                log.LogInfo($"[test] live b: A's \"{what}\" shown here {Ms(at, seen.Ticks)}{(seen.What != null ? " (" + seen.What + ")" : "")}.");
            }
        }

        private static IEnumerator B()
        {
            changes.Clear();
            recording = true;
            Plugin.Instance.StartCoroutine(Record());
            // Until A's carrying something.
            float since = Time.realtimeSinceStartup;
            while (!SharedLocks.Others.Any(l => l.Kind == "extensions") && Time.realtimeSinceStartup - since < 120f) yield return Wait(.5f);
            var holder = SharedLocks.Others.FirstOrDefault(l => l.Kind == "extensions");
            log.LogInfo($"[test] live b: the extensions lock is {(holder != null ? holder.Name + "'s" : "nobody's")} after {Time.realtimeSinceStartup - since:F0} s.");
            yield return Wait(2f);
            bool started = false;
            bool now = BeforeMove("Kitchen", () => started = true);
            yield return Wait(4f);
            log.LogInfo($"[test] live b: tried to pick up the Kitchen while it's held: answered {now}, started {started}, holding the extensions lock: {SharedLocks.Holding("extensions")}.");
            Shot("live_b_refused.png");
            // A carries the Kitchen home: it should move here as it's carried, a moment behind, then be put down home.
            var kitchen = Area(EAreaType.Kitchen);
            // Where it stands here before A picks it up.
            Vector3 kitchenWas = kitchen != null ? kitchen.transform.position : Vector3.zero;
            long carryStart = 0;
            float carryUntil = Time.realtimeSinceStartup + 30f;
            while (carryStart == 0 && Time.realtimeSinceStartup < carryUntil)
            {
                carryStart = Events().FirstOrDefault(e => e.What == "carry start").Ticks;
                if (carryStart == 0) yield return null;
            }
            if (carryStart == 0) log.LogWarning("[test] live b: A never started carrying the Kitchen.");
            var path = new List<(long Ticks, Vector3 At)>();
            var startRoom = kitchen != null ? RoomOf(StandsAt(kitchen)) : null;
            since = Time.realtimeSinceStartup;
            // (By name: the rooms are made afresh each time they're asked for.)
            string RoomName() => kitchen == null ? null : RoomOf(StandsAt(kitchen))?.Name;
            // Each frame, when each step's seen: the file written here, Hideout Extensions' layout, the Kitchen itself, Surveillance's room.
            string layoutFile = Path.Combine(BepInEx.Paths.ConfigPath, "jrs.hideoutextensions.layout.shared.json");
            DateTime fileWas = File.Exists(layoutFile) ? File.GetLastWriteTimeUtc(layoutFile) : DateTime.MinValue;
            bool waiting = SiegeAreas.Roomless.Contains(SiegeAreas.Surveillance);
            long written = 0, laidOut = 0, moved = 0, roomed = 0;
            while (kitchen != null && startRoom != null && Time.realtimeSinceStartup - since < 90f)
            {
                long t = DateTime.UtcNow.Ticks;
                path.Add((t, kitchen.transform.position));
                if (written == 0 && File.Exists(layoutFile) && File.GetLastWriteTimeUtc(layoutFile) != fileWas) written = t;
                if (laidOut == 0 && RoomName() != startRoom.Name) laidOut = t;
                if (moved == 0 && (kitchen.transform.position - kitchenWas).sqrMagnitude > .01f) moved = t;
                if (roomed == 0 && waiting && !SiegeAreas.Roomless.Contains(SiegeAreas.Surveillance)) roomed = t;
                if (laidOut != 0 && (roomed != 0 || !waiting) && t - laidOut > 3 * TimeSpan.TicksPerSecond) break;
                yield return null;
            }
            log.LogInfo($"[test] live b: the Kitchen {(startRoom == null ? "wasn't in a room" : RoomName() != startRoom.Name ? "left the " + startRoom.Name : "is still in the " + startRoom.Name)} after {Time.realtimeSinceStartup - since:F1} s; the hideout's been loaded again: {kitchen == null}.");
            long putDown = 0;
            float askUntil = Time.realtimeSinceStartup + 10f;
            while (putDown == 0 && Time.realtimeSinceStartup < askUntil)
            {
                try { if (File.Exists(PutDownFile)) long.TryParse(File.ReadAllText(PutDownFile), out putDown); } catch (Exception) { }
                if (putDown == 0) yield return Wait(.25f);
            }
            if (putDown > 0)
                log.LogInfo($"[test] live b: after A put the Kitchen down: the file written here {Ms(putDown, written)}, Hideout Extensions has it {Ms(putDown, laidOut)}, Surveillance in its room {(waiting ? Ms(putDown, roomed) : "(it had one)")}.");
            else log.LogWarning("[test] live b: A never said when it put the Kitchen down.");
            CarryReport(path, carryStart, putDown, moved);
            yield return Wait(4f);
            Say("after A's put-down");
            Shot("live_b_put_down.png");
            // What it sees from here on, as it changes.
            float watch = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - watch < 150f)
            {
                Say("watching", false);
                yield return Wait(2f);
            }
            Shot("live_b_end.png");
            recording = false;
            Timings();
        }

        // How the Kitchen moved here while A carried it: when it first moved, how far behind A's it was, and when it got home.
        private static void CarryReport(List<(long Ticks, Vector3 At)> path, long carryStart, long putDown, long firstMoved)
        {
            if (carryStart == 0 || path.Count == 0) return;
            var theirs = new List<(long Ticks, float X, float Z)>();
            try
            {
                foreach (string line in File.ReadAllLines(CarryFile))
                {
                    var parts = line.Split(' ');
                    if (parts.Length == 3 && long.TryParse(parts[0], out long t))
                        theirs.Add((t, float.Parse(parts[1], CultureInfo.InvariantCulture), float.Parse(parts[2], CultureInfo.InvariantCulture)));
                }
            }
            catch (Exception e) { log.LogWarning("[test] live b: couldn't read A's carry: " + e.Message); }
            log.LogInfo($"[test] live b: the Kitchen first moved here {Ms(carryStart, firstMoved)} after A picked it up ({(firstMoved != 0 && (putDown == 0 || firstMoved < putDown) ? "while it was carried" : "only once it was put down")}).");
            if (theirs.Count < 10) { log.LogWarning($"[test] live b: A's carry has {theirs.Count} frames: nothing to compare."); return; }
            // Each frame here in the middle of the carry: when A's Kitchen was where this one is (A's went one way along a line).
            var behind = new List<double>();
            float worst = 0f;
            long from = carryStart + TimeSpan.TicksPerSecond, to = (putDown > 0 ? putDown : theirs[theirs.Count - 1].Ticks) - TimeSpan.TicksPerSecond / 2;
            foreach (var (t, at) in path)
            {
                if (t < from || t > to) continue;
                var nearest = theirs.OrderBy(a => (a.X - at.x) * (a.X - at.x) + (a.Z - at.z) * (a.Z - at.z)).First();
                behind.Add((t - nearest.Ticks) / (double)TimeSpan.TicksPerMillisecond);
                var same = theirs.OrderBy(a => Math.Abs(a.Ticks - t)).First();
                worst = Mathf.Max(worst, new Vector2(same.X - at.x, same.Z - at.z).magnitude);
            }
            if (behind.Count == 0) { log.LogWarning("[test] live b: no frames here in the middle of the carry."); return; }
            behind.Sort();
            log.LogInfo($"[test] live b: while carried, the Kitchen here was {behind[behind.Count / 2]:F0} ms behind A's (90% within {behind[(int)(behind.Count * .9)]:F0} ms, worst {behind[behind.Count - 1]:F0} ms), at most {worst:F2} m from where A's was at the same moment, over {behind.Count} frames.");
            if (putDown > 0)
            {
                Vector3 end = path[path.Count - 1].At;
                long home = path.FirstOrDefault(p => p.Ticks >= putDown && (p.At - end).sqrMagnitude < .05f * .05f).Ticks;
                log.LogInfo($"[test] live b: put down, it was home here {Ms(putDown, home)} after A's put-down.");
            }
        }
    }
}
