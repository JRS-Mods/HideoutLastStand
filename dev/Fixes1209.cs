using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.Hideout;
using EFT.Interactive;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace HideoutSiege.Dev
{
    /// <summary>
    /// SIEGE_FIXES (dev/fixes1209.sh): the 2026-12-09 fixes, run through the player's checklist for them, in the game. Three
    /// sieges and then the hideout; each check logs "[fix] ...", ending PASS or FAIL where it can say.
    ///   1 practice   left from its countdown as the menu's Leave does; at the menu, nothing of it running and no report
    ///   2 invasion   Prep: one director, the stations' boxes off, your gun on the rack looked at and offering Take; the
    ///                sentry there with rounds, and firing them; PIT teammates never out front before the breach, moving and
    ///                fighting after it; every break its full length; a blown defence rebuilt in a break (the prompt's words,
    ///                what each kind costs, the materials gone, the defence back). Attackers left alive too long are killed
    ///                so the siege ends (the driver's own auto-kill would take PIT teammates too, and skips those held on the
    ///                stairs, so a last wave never ended).
    ///   menu         the after-action report stays up (not shown and closed every frame); the next raid's launched under it
    ///   3 practice   the report's gone and the raid's clicks work (practice 1 kills a PIT teammate: a practice mustn't cost him his
    ///                kit: the script reads the server's log); left from its countdown again; at the menu, nothing left
    ///   hideout      no wave on screen; Hideout Extensions' lamps against their ceilings with the lights off, on tubes and on
    ///                bulbs, and a tube fitted afresh in each; the sentry's Load opens a loaded case; rubble and its repair at
    ///                each blown spot (Hideout Extensions' rooms too), looked at from a step away; a repair done at the rubble,
    ///                the rubble gone when it's finished, and the Security station still offering the others
    /// </summary>
    internal static class Fixes1209
    {
        internal static readonly bool On = Environment.GetEnvironmentVariable("SIEGE_FIXES") != null;

        // For the driver: the hide waits while the racks are looked at; at the menu after the invasion, no NEXT on its report
        // and no launch until it's been watched (then the next siege is launched with it still up).
        internal static bool HoldHide => On && siegeNo == 2 && SiegeState.Phase == SiegePhase.Prep && !racksDone;
        internal static bool HoldLaunch => On && ((siegeNo == 2 && !reportDone) || HoldMenu);
        // After a practice: the menu's looked at again 14 s on (long enough for its countdown to have run out, had anything
        // of it carried on) before the next siege or the hideout. At most 30 s.
        internal static bool HoldMenu => On && (siegeNo == 1 || siegeNo == 3) && !menuChecked && (menuAt < 0f || Time.realtimeSinceStartup - menuAt < 30f);
        internal static bool LaunchUnderReport => On && siegeNo == 2 && reportDone;

        private static int siegeNo;
        private static bool wasInSiege;

        private static void Log(string what) => DevDriver.Log.LogInfo("[fix] " + what);
        private static string Verdict(bool ok) => ok ? "PASS" : "FAIL";

        private static int Directors() => UnityEngine.Object.FindObjectsOfType<SiegeDirector>().Length;

        internal static void Tick(MonoBehaviour host, string shots)
        {
            if (!On) return;
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            var me = world?.MainPlayer;
            if (me != null && world is HideoutGameWorld) { InHideout(host, me, shots); return; }
            bool inSiege = me != null && SiegeLauncher.InSiege;
            if (inSiege && !wasInSiege) NewSiege();
            wasInSiege = inSiege;
            if (inSiege) { InSiege(host, me, shots); return; }
            if (me == null) AtMenu(shots);
        }

        private static void NewSiege()
        {
            siegeNo++;
            prepSeenAt = -1f; left = false; menuAt = -1f; menuFirst = false; menuChecked = false; underReportChecked = false;
            Log($"Siege {siegeNo} ({(SiegeLauncher.Mode == SiegeLauncher.Practice ? "practice" : SiegeLauncher.Mode == SiegeLauncher.Endless ? "endless" : "invasion")}) is loading.");
        }

        // ---- the sieges -------------------------------------------------------------------------------------------------

        private static float prepSeenAt = -1f;
        private static bool left, underReportChecked, mateKilled;
        private static string baselineInput = "?";

        // Every UI event system and whether it's on, which is the current one, and the cursor.
        private static string Input()
        {
            var all = UnityEngine.Object.FindObjectsOfType<UnityEngine.EventSystems.EventSystem>(true);
            var current = UnityEngine.EventSystems.EventSystem.current;
            return $"event systems {string.Join(", ", all.Select(e => $"{e.name} {(e.enabled && e.gameObject.activeInHierarchy ? "on" : "OFF")}{(e == current ? " (current)" : "")}"))}; cursor {(Cursor.visible ? "visible" : "hidden")} {Cursor.lockState}";
        }

        private static void InSiege(MonoBehaviour host, Player me, string shots)
        {
            bool practice = SiegeLauncher.Mode == SiegeLauncher.Practice;
            if (practice) { Practice(me, shots); return; }
            Invasion(host, me, shots);
        }

        private static void Practice(Player me, string shots)
        {
            if (left || SiegeState.Phase != SiegePhase.Prep) return;
            if (prepSeenAt < 0f)
            {
                prepSeenAt = Time.time;
                Log($"Practice {siegeNo}: in Prep with {Directors()} director(s), {SiegeState.CountdownUntil - Time.time:F0} s of it.");
                return;
            }
            float since = Time.time - prepSeenAt, remaining = SiegeState.CountdownUntil - Time.time;
            // The game's input as a raid has it: practice 1's is how it is with no report before it; siege 3 was launched with
            // the invasion's report still up on the menu, and should have it the same.
            if ((siegeNo == 1 || siegeNo == 3) && !underReportChecked && since > 2f)
            {
                if (siegeNo == 3) underReportChecked = true;
                string input = Input();
                if (siegeNo == 1) baselineInput = input;
                if (siegeNo == 1) Log($"Practice 1 (no report before it): {input}.");
                else Log($"Practice launched under the report: report {(SiegeDefeatScreen.Showing ? "STILL UP" : "closed")}; {input} (with no report before it: {baselineInput}). {Verdict(!SiegeDefeatScreen.Showing && input == baselineInput)}");
                if (siegeNo == 1) underReportChecked = true;
                ScreenCapture.CaptureScreenshot(Path.Combine(shots, $"fix_raid_input_{siegeNo}.png"));
            }
            // A PIT teammate killed in a practice keeps his kit (the script reads the server's log for it). In the first practice:
            // by the third he may have been hurt in the invasion, and PIT won't send a wounded teammate in.
            if (siegeNo == 1 && !mateKilled && since > 5f)
            {
                var mate = Mates().FirstOrDefault(p => p.HealthController != null && p.HealthController.IsAlive);
                if (mate != null || since > 9f)
                {
                    mateKilled = true;
                    if (mate == null) Log("Practice: no PIT teammate here to kill.");
                    else
                    {
                        Log($"Practice: killing PIT teammate {mate.Profile?.Nickname} ({mate.ProfileId}), who carries {mate.Inventory?.Equipment?.GetAllItems().Count() ?? 0} things: a practice mustn't cost him them.");
                        mate.ActiveHealthController?.Kill(EDamageType.Bullet);
                    }
                }
            }
            float leaveAfter = siegeNo == 1 ? 10f : 6f;
            if (since < leaveAfter && remaining > 4f) return;
            if (siegeNo == 1 && !mateKilled && remaining > 4f) return;
            left = true;
            Log($"Practice {siegeNo}: hushed {SiegeSounds.Hushed}; leaving from Prep ({remaining:F0} s of it left), as the menu's Leave does.");
            var game = Singleton<AbstractGame>.Instance as BaseLocalGame<EftGamePlayerOwner>;
            if (game != null) game.Stop(me.ProfileId, ExitStatus.Left, null);
            else Log("Practice: no game to leave.");
        }

        private static bool invasionPrep, racksDone, fightSeen, endSaid;
        private static SiegePhase lastPhase = SiegePhase.None;
        private static float breakStart = -1f, nextSample, nextKill;
        private static int breakWave;

        private static void Invasion(MonoBehaviour host, Player me, string shots)
        {
            var phase = SiegeState.Phase;
            if (phase == SiegePhase.Prep && !invasionPrep)
            {
                invasionPrep = true;
                Log($"Invasion: in Prep with {Directors()} director(s), {SiegeState.CountdownUntil - Time.time:F0} s of it; {Materials(me)} building materials on you.");
                // The sandbags placed where sandbags were blown sit this siege out, and the screen says so as it starts.
                string notice = Time.time < SiegeState.NoticeUntil ? SiegeState.Notice : null;
                Log($"Invasion: on screen as it starts: \"{notice}\". {Verdict(notice != null && notice.Contains(Loc.T("decor.notRebuilt", Loc.T("decor.sandbags")).Split(':')[0]))}");
                Log($"Invasion: the notice names the blown shutter too: {Verdict(notice != null && notice.Contains(Loc.T("decor.shutter")))}");
                try { BlownCheck("Invasion", HideoutCopy.Damage(), false); } catch (Exception e) { Log("Blown in the invasion: " + e); }
                host.StartCoroutine(Racks(me, shots));
            }
            Sentries(phase);
            Attackers(phase);
            Teammates(me);
            Breaks(phase);
            if (phase == SiegePhase.Intermission || rebuildCheckAt > 0f) Rebuild(me);
            if ((phase == SiegePhase.Won || phase == SiegePhase.Lost) && !endSaid)
            {
                endSaid = true;
                Log($"Invasion over: {phase}, wave {SiegeState.Wave}/{SiegeState.TotalWaves}; {killedByTest} attackers killed by the test to keep it moving.");
                SentriesEnd();
            }
            lastPhase = phase;
        }

        // The stations' "use this" boxes are off (the bug left them over the racks), and a gun of yours on a rack, looked at
        // from a step away as you would, offers Take.
        private static IEnumerator Racks(Player me, string shots)
        {
            try
            {
                int on = 0, off = 0;
                foreach (var trigger in UnityEngine.Object.FindObjectsOfType<HideoutInteractionTrigger>())
                {
                    var area = trigger.GetComponentInParent<HideoutArea>();
                    bool works = trigger.transform.root.name == SiegeGenerator.Station || (area != null && SiegeStations.Works(area.AreaTemplate.Type));
                    if (works) continue;
                    foreach (var box in trigger.GetComponents<Collider>()) { if (box.enabled) on++; else off++; }
                }
                bool sealedUp = Traverse.Create(typeof(SiegeBreach)).Field("sealedUp").GetValue<bool>();
                Log($"Invasion Prep: the stations' boxes: {on} still on, {off} off; sealed {sealedUp}. {Verdict(on == 0 && off > 0)}");
            }
            catch (Exception e) { Log("Stations' boxes: " + e.Message); }
            var owner = me.GetComponent<GamePlayerOwner>();
            // The server's copies of what's on your racks and stands (they have no last owner: they were never in a hand).
            var mine = UnityEngine.Object.FindObjectsOfType<LootItem>().Where(l => l != null && l.Item != null && SiegeGear.IsRackGear(l)).ToList();
            var guns = mine.Where(l => l.Item is Weapon).ToList();
            int offered = owner == null ? -1 : mine.Count(l => InteractionContextHelper.GetAvailableActions(owner, l)?.Actions?.Any(a => a.Name == "Take") == true);
            Log($"Invasion Prep: {mine.Count} of your things on the racks and stands ({guns.Count} guns), Take offered on {offered}.");
            float until = Time.time + 9f;
            int n = 0;
            foreach (var gun in guns.Take(2))
            {
                if (Time.time > until || SiegeState.Phase != SiegePhase.Prep) break;
                var col = gun.GetComponentInChildren<Collider>();
                Vector3 c = col != null ? col.bounds.center : gun.transform.position;
                // A mannequin's own is kept far below (it wears a copy): only what hangs on a rack.
                if (c.y < -50f) continue;
                var at = StandNear(c, 1.1f, gun.transform, null, .45f);
                if (at == null) { Log($"  Rack gun {gun.Item.ShortName.Localized()} at {c:F1}: nowhere clear to stand and look at it ({standWhy}). FAIL"); continue; }
                var stand = (Vector3?)at.Value.Stand;
                me.Teleport(stand.Value, true);
                yield return new WaitForSeconds(.4f);
                for (int i = 0; i < 6; i++) { Showcase.Look(me, c, .2f); yield return new WaitForSeconds(.2f); }
                var seen = me.InteractableObject;
                bool take = seen == gun && owner != null && InteractionContextHelper.GetAvailableActions(owner, gun)?.Actions?.Any(a => a.Name == "Take" && !a.Disabled) == true;
                Log($"  Looking at your {gun.Item.ShortName.Localized()} on the rack from {stand.Value:F1}: the prompt is for {Describe(seen)}{(seen == gun ? $", Take {(take ? "offered" : "NOT offered")}" : "")}. {Verdict(take)}");
                ScreenCapture.CaptureScreenshot(Path.Combine(shots, $"fix_rack_{n++}.png"));
            }
            if (guns.Count == 0) Log("  No gun of yours on a rack to look at. FAIL");
            racksDone = true;
        }

        private static string Describe(object seen) =>
            seen == null ? "nothing" : seen is LootItem l ? $"loot {l.Item?.ShortName.Localized()}" : seen is SiegeDoorInteractive d ? "the siege's " + d.Place : $"{seen.GetType().Name} {(seen as Component)?.name}";

        // A floor point about this far from the point, clear to stand on, from which the point can be seen (the thing looked at,
        // and whatever it's on, not counting as in the way), and the point to look at from there. A zone is looked at where
        // it's nearest, as a player would (the middle of a repair spot can be inside the blown sandbags still standing in the
        // hideout); a gun on a rack through the last of the rack round it. Why none was found goes in standWhy.
        private static string standWhy = "";

        private static (Vector3 Stand, Vector3 Aim)? StandNear(Vector3 c, float distance, Transform target = null, Bounds? zone = null, float aimInside = .2f)
        {
            int floorMask = EFTHardSettings.Instance.MOVEMENT_MASK | 1 << LayerMask.NameToLayer("Default");
            int noFloor = 0, crowded = 0, hidden = 0;
            string lastBlock = "", lastCrowd = "";
            for (int ring = 0; ring < 3; ring++)
                for (int i = 0; i < 16; i++)
                {
                    float angle = i * 22.5f * Mathf.Deg2Rad, d = distance + ring * .4f;
                    Vector3 p = c + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * d;
                    if (!Physics.Raycast(new Vector3(p.x, c.y + 1f, p.z), Vector3.down, out var floor, 3.5f, floorMask, QueryTriggerInteraction.Ignore)) { noFloor++; continue; }
                    var near = Physics.OverlapCapsule(floor.point + Vector3.up * .45f, floor.point + Vector3.up * 1.6f, .3f, EFTHardSettings.Instance.MOVEMENT_MASK, QueryTriggerInteraction.Ignore);
                    if (near.Length > 0) { crowded++; lastCrowd = near[0].name; continue; }
                    Vector3 eye = floor.point + Vector3.up * 1.45f, aim = c;
                    if (zone != null)
                    {
                        aim = zone.Value.ClosestPoint(new Vector3(p.x, c.y, p.z));
                        aim += (new Vector3(c.x, aim.y, c.z) - aim).normalized * .1f;
                    }
                    float far = Vector3.Distance(eye, aim) - aimInside;
                    var block = Physics.RaycastAll(eye, (aim - eye).normalized, far, EFTHardSettings.Instance.MOVEMENT_MASK, QueryTriggerInteraction.Ignore)
                        .Where(h => target == null || !h.transform.IsChildOf(target)).OrderBy(h => h.distance).FirstOrDefault();
                    if (block.collider != null) { hidden++; lastBlock = block.collider.name; continue; }
                    return (floor.point, aim);
                }
            standWhy = $"{noFloor} with no floor, {crowded} too tight ({lastCrowd}), {hidden} out of sight ({lastBlock})";
            return null;
        }

        // ---- the sentry --------------------------------------------------------------------------------------------------

        private static Dictionary<int, int> sentryStart;

        private static List<(int Index, int Left, Vector3 At)> Turrets()
        {
            var all = Traverse.Create(typeof(SiegeTurret)).Field("all").GetValue<List<SiegeTurret>>() ?? new List<SiegeTurret>();
            return all.Where(t => t != null).Select(t => (Traverse.Create(t).Field("index").GetValue<int>(), Traverse.Create(t).Field("left").GetValue<int>(), t.transform.position)).ToList();
        }

        private static void Sentries(SiegePhase phase)
        {
            if (sentryStart != null || phase != SiegePhase.Fighting) return;
            var turrets = Turrets();
            sentryStart = turrets.ToDictionary(t => t.Index, t => t.Left);
            Log($"Invasion: {turrets.Count} sentries in the siege as it starts: {string.Join(", ", turrets.Select(t => $"#{t.Index} at {t.At:F1} with {t.Left} rounds"))}. {Verdict(turrets.Count > 0 && turrets.All(t => t.Left > 0))}");
        }

        private static void SentriesEnd()
        {
            if (sentryStart == null) { Log("Sentries: never seen the fight start."); return; }
            foreach (var t in Turrets())
            {
                sentryStart.TryGetValue(t.Index, out int was);
                Log($"Sentry #{t.Index}: {was} rounds at the start, {t.Left} now: fired {was - t.Left}. {Verdict(was - t.Left > 0)}");
            }
        }

        // ---- attackers: where each first appears, and an end to the ones that would hold the siege up -------------------------

        private static readonly Dictionary<BotOwner, float> firstSeen = new Dictionary<BotOwner, float>();
        private static int killedByTest, atStairs, appeared;
        private const float KillAfter = 150f;

        private static void Attackers(SiegePhase phase)
        {
            var director = SiegeDirector.Instance;
            var bots = Singleton<IBotGame>.Instantiated ? Singleton<IBotGame>.Instance.BotsController?.Bots?.BotOwners : null;
            if (director == null || bots == null) return;
            Vector3? stairs = null;
            try
            {
                var points = Traverse.Create(director).Field("spawnPoints").GetValue<List<EFT.Game.Spawning.SpawnPointMarker>>();
                if (points != null && points.Count > 0 && points[0] != null) stairs = points[0].transform.position;
            }
            catch (Exception) { }
            foreach (var b in bots.ToList())
            {
                if (b == null || b.IsDead || !director.IsAttacker(b) || firstSeen.ContainsKey(b)) continue;
                firstSeen[b] = Time.time;
                appeared++;
                bool atFoot = stairs != null && (b.Position - stairs.Value).sqrMagnitude < 2.5f * 2.5f;
                if (atFoot) atStairs++;
                if (atFoot || appeared <= 3)
                    Log($"Attacker {b.Profile.Info.Settings.Role} appeared at {b.Position:F1} in wave {SiegeState.Wave} ({phase}){(atFoot ? ", AT THE FOOT OF THE STAIRS (in sight of the door)" : "")}.");
            }
            if (phase != SiegePhase.Fighting || Time.time < nextKill) return;
            nextKill = Time.time + 2f;
            foreach (var b in bots.ToList())
            {
                if (b == null || b.IsDead || !director.IsAttacker(b) || !firstSeen.TryGetValue(b, out float at) || Time.time - at < KillAfter) continue;
                killedByTest++;
                Log($"Killed a {b.Profile.Info.Settings.Role} at {b.Position:F1}, alive {Time.time - at:F0} s{(SiegeDirector.Waiting.Contains(b) ? " (held on the stairs)" : "")}, to keep the test moving.");
                b.GetPlayer?.ActiveHealthController?.Kill(EDamageType.Bullet);
            }
        }

        // ---- PIT teammates: inside until the front door's down, then on the move ---------------------------------------------

        private static readonly System.Reflection.MethodInfo OutFrontMethod = AccessTools.Method(typeof(SiegeGuard), "OutFront");
        private static readonly Dictionary<string, int> outRun = new Dictionary<string, int>(), outLongest = new Dictionary<string, int>(), outSeen = new Dictionary<string, int>();
        private static readonly Dictionary<string, Vector3> lastAt = new Dictionary<string, Vector3>();
        private static readonly Dictionary<string, float> walked = new Dictionary<string, float>();
        private static readonly HashSet<string> fought = new HashSet<string>();
        private static int samples;
        private static float doorDownAt = -1f;
        private static bool matesSaid, afterSaid;

        private static IEnumerable<Player> Mates() =>
            SiegeDirector.Teammates().Where(p => p != null && p.IsAI && SiegeCompat.PitFollower(p));

        private static void Teammates(Player me)
        {
            if (Time.time < nextSample || afterSaid) return;
            nextSample = Time.time + 1f;
            var director = SiegeDirector.Instance;
            if (director == null) return;
            bool down = Traverse.Create(director).Field("frontDown").GetValue<bool>();
            var mates = Mates().Where(p => p.HealthController != null && p.HealthController.IsAlive).ToList();
            if (!down)
            {
                samples++;
                foreach (var p in mates)
                {
                    string name = p.Profile?.Nickname ?? p.ProfileId;
                    bool outside = OutFrontMethod != null && (bool)OutFrontMethod.Invoke(null, new object[] { p.Position });
                    outRun[name] = outside ? (outRun.TryGetValue(name, out int r) ? r + 1 : 1) : 0;
                    outLongest[name] = Math.Max(outLongest.TryGetValue(name, out int l) ? l : 0, outRun[name]);
                    if (outside)
                    {
                        outSeen[name] = (outSeen.TryGetValue(name, out int s) ? s : 0) + 1;
                        if (outSeen[name] == 1) Log($"PIT teammate {name} OUT FRONT at {p.Position:F1} before the breach ({SiegeState.Phase}).");
                    }
                }
                if (!matesSaid && mates.Count > 0 && SiegeState.Phase == SiegePhase.Fighting)
                {
                    matesSaid = true;
                    Log($"PIT teammates as the fight starts: {string.Join(", ", mates.Select(p => $"{p.Profile?.Nickname} at {p.Position:F1}"))}.");
                }
                return;
            }
            if (doorDownAt < 0f)
            {
                doorDownAt = Time.time;
                var names = outLongest.Keys.Union(mates.Select(p => p.Profile?.Nickname ?? p.ProfileId)).ToList();
                bool ok = names.All(n => !outLongest.TryGetValue(n, out int l) || l <= 1);
                Log($"The front door's down: {mates.Count} PIT teammates alive; before it, over {samples} looks a second apart, "
                    + (names.Count == 0 ? "no PIT teammate was ever seen" : string.Join(", ", names.Select(n => $"{n} out front {(outSeen.TryGetValue(n, out int s) ? s : 0)}x (longest {(outLongest.TryGetValue(n, out int l) ? l : 0)} s)")))
                    + $". {(names.Count == 0 ? "FAIL (no teammates)" : Verdict(ok))}");
                foreach (var p in mates) lastAt[p.Profile?.Nickname ?? p.ProfileId] = p.Position;
                return;
            }
            foreach (var p in mates)
            {
                string name = p.Profile?.Nickname ?? p.ProfileId;
                if (lastAt.TryGetValue(name, out var was)) walked[name] = (walked.TryGetValue(name, out float w) ? w : 0f) + Vector3.Distance(was, p.Position);
                lastAt[name] = p.Position;
                try { if (p.AIData?.BotOwner?.Memory?.GoalEnemy != null) fought.Add(name); } catch (Exception) { }
            }
            if (Time.time - doorDownAt < 45f) return;
            afterSaid = true;
            var all = lastAt.Keys.ToList();
            bool moving = all.Count > 0 && all.All(n => (walked.TryGetValue(n, out float w) ? w : 0f) > 2f || fought.Contains(n));
            Log($"PIT teammates in the 45 s after the breach: {string.Join(", ", all.Select(n => $"{n} walked {(walked.TryGetValue(n, out float w) ? w : 0f):F1} m, {(fought.Contains(n) ? "had an enemy" : "no enemy")}"))}. {(all.Count == 0 ? "FAIL (none)" : Verdict(moving))}");
        }

        // ---- breaks: their full length ---------------------------------------------------------------------------------------

        private static void Breaks(SiegePhase phase)
        {
            if (phase == SiegePhase.Intermission && lastPhase != SiegePhase.Intermission) { breakStart = Time.time; breakWave = SiegeState.Wave; }
            if (phase != SiegePhase.Intermission && lastPhase == SiegePhase.Intermission && breakStart > 0f)
            {
                float took = Time.time - breakStart, wanted = SiegeRules.BetweenWaves;
                Log($"The break after wave {breakWave} lasted {took:F0} s ({wanted:F0} s set). {Verdict(took >= wanted - 4f)}");
                breakStart = -1f;
            }
        }

        // ---- a rebuild in a break ---------------------------------------------------------------------------------------------

        private static float rebuildNext, rebuildCheckAt = -1f;
        private static bool rebuildDone, nothingYetSaid;
        private static int materialsBefore;
        private static SiegeRebuildSpot tried;
        private static Transform triedPiece;
        private static string triedKind;

        private static int Materials(Player me) =>
            me.Inventory.Equipment.GetAllItems().Count(i => SiegeRebuild.Materials.Contains(i.TemplateId.ToString()));

        private static void Rebuild(Player me)
        {
            if (rebuildDone || Time.time < rebuildNext) return;
            rebuildNext = Time.time + 1f;
            if (rebuildCheckAt < 0f)
            {
                var owner = me.GetComponent<GamePlayerOwner>();
                if (owner == null) return;
                var spots = UnityEngine.Object.FindObjectsOfType<SiegeRebuildSpot>().Where(s => s != null && s.Piece != null).ToList();
                if (spots.Count == 0)
                {
                    if (!nothingYetSaid) { nothingYetSaid = true; Log($"Break before wave {SiegeState.Wave + 1}: nothing of yours blown yet, nothing to rebuild."); }
                    return;
                }
                // What each kind costs: one for sandbags or a blast shield, two for a steel barricade or a shutter.
                var costs = spots.Select(s => (s.KindKey, s.Needs, Want: s.KindKey == "kind.steel" || s.KindKey == "kind.shutter" ? 2 : 1)).ToList();
                Log($"Break: {spots.Count} blown to rebuild: {string.Join(", ", costs.Select(c => $"{Loc.T(c.KindKey)} costs {c.Needs}"))}. {Verdict(costs.All(c => c.Needs == c.Want))}");
                // The steel or a shutter if there's one (two materials), else what there is.
                tried = spots.OrderByDescending(s => s.Needs).First();
                triedPiece = tried.Piece;
                triedKind = tried.KindKey;
                materialsBefore = Materials(me);
                var state = SiegeRebuild.ActionsFor(tried, owner);
                string said = state.Actions.FirstOrDefault()?.Name ?? "";
                string wanted = Loc.T(tried.Needs > 1 ? "rebuild.offerMany" : "rebuild.offerOne", Loc.T(triedKind), tried.Needs, materialsBefore);
                Log($"  At the {Loc.T(triedKind)} at {triedPiece.position:F1}: \"{string.Join("\" | \"", state.Actions.Select(a => a.Name + (a.Disabled ? " (disabled)" : "")))}\". "
                    + $"Expected \"{wanted}\". {Verdict(said == wanted)}");
                var act = state.Actions.FirstOrDefault(a => !a.Disabled);
                if (act == null) { rebuildDone = true; Log("Rebuild: nothing to press. FAIL"); return; }
                act.Action();
                rebuildCheckAt = Time.time + 4f;
                return;
            }
            if (Time.time < rebuildCheckAt) return;
            rebuildDone = true;
            int after = Materials(me);
            bool standing = triedPiece != null && triedPiece.gameObject.activeInHierarchy;
            int cost = triedKind == "kind.steel" || triedKind == "kind.shutter" ? 2 : 1;
            Log($"Rebuild: the {Loc.T(triedKind)} is {(standing ? "standing again" : "STILL DOWN")}, its spot {(tried == null ? "gone" : "still there")}, building materials {materialsBefore} -> {after} (should take {cost}), "
                + $"rebuilt state \"{SiegeState.Get("rebuilt")}\". {Verdict(standing && after == materialsBefore - cost)}");
        }

        // ---- the main menu, after each siege ------------------------------------------------------------------------------------

        private static float menuAt = -1f, reportSeenAt = -1f, reportShownAt;
        private static bool menuFirst, menuChecked, reportDone;

        private static void AtMenu(string shots)
        {
            if (siegeNo == 0 || !SiegeLauncher.MenuReady) return;
            if (menuAt < 0f) { menuAt = Time.realtimeSinceStartup; return; }
            float since = Time.realtimeSinceStartup - menuAt;
            if (siegeNo == 2) { AfterInvasion(since, shots); return; }
            if (!menuFirst && since > 2f)
            {
                menuFirst = true;
                Log($"At the menu after practice {siegeNo}: director {(SiegeDirector.Instance == null ? "gone" : "STILL THERE")}, {Directors()} in the scene, phase {SiegeState.Phase}, in a siege {SiegeLauncher.InSiege}, report {(SiegeDefeatScreen.Showing ? "SHOWING" : "none")}, hushed {SiegeSounds.Hushed}.");
                ScreenCapture.CaptureScreenshot(Path.Combine(shots, $"fix_menu_after_practice{siegeNo}.png"));
            }
            // Long enough for the practice's countdown to have run out, had anything of it carried on.
            if (!menuChecked && since > 14f)
            {
                menuChecked = true;
                bool clean = SiegeDirector.Instance == null && Directors() == 0 && SiegeState.Phase == SiegePhase.None && !SiegeDefeatScreen.Showing && SiegeAfterAction.Pending == null && !SiegeSounds.Hushed;
                Log($"At the menu 14 s after practice {siegeNo}: director {(SiegeDirector.Instance == null ? "gone" : "STILL THERE")}, {Directors()} in the scene, phase {SiegeState.Phase}, "
                    + $"report {(SiegeDefeatScreen.Showing ? "SHOWING" : SiegeAfterAction.Pending != null ? "PENDING" : "none")}, hushed {SiegeSounds.Hushed}. {Verdict(clean)}");
                ScreenCapture.CaptureScreenshot(Path.Combine(shots, $"fix_menu_after_practice{siegeNo}_later.png"));
            }
        }

        // The invasion's report on the menu (the end-of-raid screens were skipped): up steadily, not drawn and closed again.
        private static void AfterInvasion(float since, string shots)
        {
            if (reportDone) return;
            if (!SiegeDefeatScreen.Showing)
            {
                if (reportSeenAt >= 0f)
                {
                    reportDone = true;
                    Log($"The report on the menu CLOSED by itself after {Time.realtimeSinceStartup - reportSeenAt:F1} s. FAIL");
                }
                else if (since > 30f) { reportDone = true; Log("No report on the menu after the invasion (30 s). FAIL"); }
                return;
            }
            float shownAt = Traverse.Create(typeof(SiegeDefeatScreen)).Field("shownAt").GetValue<float>();
            if (reportSeenAt < 0f)
            {
                reportSeenAt = Time.realtimeSinceStartup;
                reportShownAt = shownAt;
                bool drawn = Traverse.Create(typeof(SiegeDefeatScreen)).Field("copy").GetValue<GameObject>() == null;
                Log($"The invasion's report is up on the menu ({(drawn ? "drawn" : "on the game's statistics screen")}). Watching it for 6 s.");
                return;
            }
            if (Time.realtimeSinceStartup - reportSeenAt < 6f) return;
            reportDone = true;
            var events = UnityEngine.EventSystems.EventSystem.current;
            Log($"The report on the menu 6 s on: still up, shown {(Mathf.Approximately(shownAt, reportShownAt) ? "once" : "AGAIN since (closed and re-shown)")}; the game's clicks {(events != null && events.enabled ? "on" : "muted")} under it. {Verdict(Mathf.Approximately(shownAt, reportShownAt))}");
            ScreenCapture.CaptureScreenshot(Path.Combine(shots, "fix_report_on_menu.png"));
            Log("Launching the next siege with the report still up (no NEXT).");
        }

        // ---- the hideout, afterwards ---------------------------------------------------------------------------------------

        private static float hideoutAt = -1f;
        private static bool hideoutDone;

        private static void InHideout(MonoBehaviour host, Player me, string shots)
        {
            if (hideoutDone || siegeNo == 0) return;
            if (hideoutAt < 0f) { hideoutAt = Time.realtimeSinceStartup; return; }
            // After the driver's own look round (40 s in).
            if (Time.realtimeSinceStartup - hideoutAt < 50f) return;
            hideoutDone = true;
            host.StartCoroutine(HideoutChecks(me, shots));
        }

        private static IEnumerator HideoutChecks(Player me, string shots)
        {
            Log($"Hideout: in a siege {SiegeLauncher.InSiege}, siege phase {SiegeState.Phase}: the wave and countdown {(SiegeLauncher.InSiege ? "WOULD SHOW" : "aren't drawn")}. {Verdict(!SiegeLauncher.InSiege)}");
            ScreenCapture.CaptureScreenshot(Path.Combine(shots, "fix_hideout_hud.png"));
            try { SentryLoad(me); } catch (Exception e) { Log("Sentry load: " + e); }

            var owner = me.GetComponent<GamePlayerOwner>();
            try
            {
                var root = GameObject.Find("Hideout Siege damage");
                Log($"Damage root: {(root == null ? "none" : $"{root.transform.childCount} children, zones {root.GetComponentsInChildren<SiegeDoorInteractive>(true).Length}")}.");
                int floorMask = EFTHardSettings.Instance.MOVEMENT_MASK | 1 << LayerMask.NameToLayer("Default");
                foreach (var part in Damage())
                {
                    bool floor = Physics.Raycast(part.At + Vector3.up * .5f, Vector3.down, out var hit, 3f, floorMask, QueryTriggerInteraction.Ignore);
                    var zone = Zones().OrderBy(z => (z.transform.position - part.At).sqrMagnitude).FirstOrDefault();
                    float d = zone == null ? 99f : Vector2.Distance(new Vector2(zone.transform.position.x, zone.transform.position.z), new Vector2(part.At.x, part.At.z));
                    Log($"  damage {part.Kind} \"{part.Name}\" at {part.At:F2}: floor {(floor ? $"{hit.point.y:F2} ({hit.collider.name}, layer {LayerMask.LayerToName(hit.collider.gameObject.layer)})" : "NOT FOUND")}; nearest repair spot {(zone == null ? "none" : $"{zone.Place} {d:F1} m off")}. {Verdict(zone != null && d < 1.6f && zone.Place.Contains(part.Kind))}");
                }
            }
            catch (Exception e) { Log("Damage look: " + e.Message); }
            try { BlownCheck("Hideout", Damage(), true); } catch (Exception e) { Log("Blown in the hideout: " + e); }
            var zones = Zones();
            Log($"Hideout: {zones.Count} repair spot(s) at the rubble{(zones.Count == 0 ? "" : ": " + string.Join(", ", zones.Select(z => $"{z.Place} at {z.transform.position:F1}")))}.");
            foreach (var z in zones) Log($"  {z.Place} offers: {Offers(owner, z)}");
            var security = UnityEngine.Object.FindObjectsOfType<SiegeDoorInteractive>().FirstOrDefault(z => z.Place == "security");
            Log($"  The Security station offers: {(security == null ? "NO SECURITY SPOT" : Offers(owner, security))}");

            // In the overview still (Hideout Interiors' decor mode shuts itself anywhere else).
            var decor = DecorMode();
            while (decor.MoveNext()) yield return decor.Current;
            // Walking about (the overview keeps you well under the floor), as the test tour does.
            try { UnityEngine.Object.FindObjectOfType<HideoutScreenOverlay>()?.EnterHideoutMode(); }
            catch (Exception e) { Log("Couldn't walk about: " + e.Message); }
            float since = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - since < 40f && (Singleton<GameWorld>.Instance?.MainPlayer == null || Singleton<GameWorld>.Instance.MainPlayer.Position.y < -100f))
                yield return new WaitForSecondsRealtime(1f);
            me = Singleton<GameWorld>.Instance?.MainPlayer ?? me;
            owner = me.GetComponent<GamePlayerOwner>();
            Log($"Walking about: player at {me.Position:F1}.");
            yield return new WaitForSecondsRealtime(4f);
            int n = 0;
            foreach (var z in Zones())
            {
                var box = z.GetComponent<BoxCollider>().bounds;
                Vector3 c = box.center;
                var at = StandNear(c, 1.4f, null, box);
                if (at == null) { Log($"  {z.Place} at {c:F1}: nowhere clear to stand a step away and look at it ({standWhy}). FAIL"); continue; }
                var stand = (Vector3?)at.Value.Stand;
                Vector3 aim = at.Value.Aim;
                me.Teleport(stand.Value, true);
                yield return new WaitForSeconds(.5f);
                for (int i = 0; i < 6; i++) { Showcase.Look(me, aim, .25f); yield return new WaitForSeconds(.25f); }
                var seen = me.InteractableObject;
                Vector3 look = aim - (stand.Value + Vector3.up * 1.45f);
                // A door in the doorway (a blown shutter's) may answer instead, as long as it offers the repair too.
                string viaDoor = seen != null && seen != z && (seen is Door || seen.GetType().Name.Contains("Door")) ? Offers(owner, seen) : null;
                bool doorOffers = viaDoor != null && z.Place.Substring(SiegeDoorUpgrades.RepairPlace.Length).Split('+')
                    .Any(k => viaDoor.IndexOf(k == "frontdoor" ? "repair the front door" : k == "wall" ? "patch the wall" : "rebuild your defences", StringComparison.OrdinalIgnoreCase) >= 0);
                Log($"  Looking down at {z.Place} from {stand.Value:F1} ({Mathf.Asin(-look.normalized.y) * Mathf.Rad2Deg:F0} deg down): the prompt is for {Describe(seen)}{(viaDoor != null ? $", which offers {viaDoor}" : "")}. {Verdict(seen == z || doorOffers)}");
                ScreenCapture.CaptureScreenshot(Path.Combine(shots, $"fix_repair_{n++}.png"));
                yield return new WaitForSeconds(1f);
            }
            var door = SecurityDoor(shots);
            while (door.MoveNext()) yield return door.Current;
            var lights = Lights(me, shots);
            while (lights.MoveNext()) yield return lights.Current;
            var repair = Repair(me, shots);
            while (repair.MoveNext()) yield return repair.Current;
            try { BlownCheck("Hideout", Damage(), true, true); } catch (Exception e) { Log("Blown after the repair: " + e); }
            var hire = Hire();
            while (hire.MoveNext()) yield return hire.Current;
            // Nothing in the hideout should sound like a gun, a reload or a grenade (a player heard them with nobody about).
            var guns = SiegeHideoutSounds.Guns.ToList();
            Log($"Sounds in the hideout this visit: {guns.Count} gun-like{(guns.Count == 0 ? "" : ": " + string.Join(" | ", guns.Take(8)))}. {Verdict(guns.Count == 0)}");
            Log("Hideout checks done.");
        }

        // ---- blown and not rebuilt: not there, in the hideout as in a siege (2026-12-10) --------------------------------------

        private static readonly (string Name, string Key)[] Blowable =
            { ("sandbags", SiegeSandbags.DecorKey), ("steel barricade", SiegeSteel.DecorKey), ("blast shield", SiegeShield.DecorKey) };

        // What the hideout check found hidden for being blown, to see back once the repair's done.
        private static readonly List<(string What, Transform T)> hiddenAtStart = new List<(string, Transform)>();

        // The placed defences blown in earlier sieges (dev/fixes1209_setup.py's: sandbags matched by where they stand, and a pair
        // moved since that's matched by Hideout Interiors' id) and a fitted shutter blown in its doorway: in a siege they sit
        // it out, in the hideout they're not there either (and everything else is). After the repair, all back.
        private static void BlownCheck(string label, List<SiegeDamagePart> damage, bool hideout, bool repaired = false)
        {
            damage = damage.Where(d => d.Kind == "defence").ToList();
            var lines = new List<string>();
            bool ok = true;
            int blownPlaced = 0, blownShutters = 0;
            foreach (var (name, key) in Blowable)
                foreach (var t in SiegeDecor.Raw(key))
                {
                    bool blown = SiegeDecor.IsBlown(t, key, damage), shown = t.gameObject.activeSelf;
                    string id = SiegeDecor.IdOf(t) ?? "?";
                    if (blown) { blownPlaced++; lines.Add($"{name} {id} at {t.position:F1} {(shown ? "STANDING" : "not there")}"); ok &= !shown; if (hideout && !repaired) hiddenAtStart.Add(($"{name} {id}", t)); }
                    else if (hideout) { if (!shown) lines.Add($"{name} {id} at {t.position:F1} NOT BLOWN BUT HIDDEN"); ok &= shown; }
                }
            for (int i = 0; i < SiegeShutters.All.Count; i++)
            {
                var s = SiegeShutters.All[i];
                if (s == null) continue;
                bool blown = SiegeDecor.ShutterBlown(s.position, damage), shown = s.gameObject.activeSelf;
                if (blown) { blownShutters++; lines.Add($"shutter {i + 1} at {s.position:F1} {(shown ? "STANDING" : "not there")}"); ok &= !shown; if (hideout && !repaired) hiddenAtStart.Add(($"shutter {i + 1}", s)); }
                else if (hideout && !shown) { lines.Add($"shutter {i + 1} at {s.position:F1} NOT BLOWN BUT HIDDEN"); ok = false; }
            }
            if (repaired)
            {
                var back = hiddenAtStart.Where(h => h.T != null).ToList();
                bool allBack = back.All(h => h.T.gameObject.activeSelf);
                Log($"{label}: after the repair, {blownPlaced + blownShutters} still blown; of the {hiddenAtStart.Count} hidden before it, " +
                    $"{back.Count(h => h.T.gameObject.activeSelf)} back ({string.Join(", ", back.Select(h => h.What + (h.T.gameObject.activeSelf ? " back" : " STILL GONE")))}). {Verdict(ok && allBack && blownPlaced + blownShutters == 0 && hiddenAtStart.Count > 0)}");
                return;
            }
            // dev/fixes1209_setup.py blows two pairs of sandbags and shutter 4 (at its own door), at least.
            bool expected = blownPlaced >= 2 && blownShutters >= 1;
            Log($"{label}: {damage.Count} defences blown and not rebuilt; {blownPlaced} placed and {blownShutters} shutters of them found: {string.Join("; ", lines)}. {Verdict(ok && expected)}");
        }

        // The game's Security station shows its level's front door (1 wood, 2 a grille, 3 the steel bunker door), and goes on
        // doing so when its level goes down (as the shared hideout's can, coming into it from your own, or knocked down).
        private static readonly string[] SecurityDoors = { null, "Inside_Door_Wood_8_R", "Inside_Door_Metal_Grille_L", "Bunker_Door_B_01_R_hideout_220-110" };

        private static string DoorsShowing(out int level, out bool ok)
        {
            level = -1;
            ok = false;
            var area = UnityEngine.Object.FindObjectsOfType<HideoutArea>().FirstOrDefault(a => a.AreaTemplate != null && a.AreaTemplate.Type == EAreaType.Security);
            if (area == null || area.Data == null) return "no Security station";
            level = area.Data.CurrentLevel;
            var levels = area.AreaLevels.Select((l, i) => l != null && l.gameObject.activeInHierarchy ? i : -1).Where(i => i >= 0).ToList();
            var showing = new List<string>();
            // Any showing in the front doorway, wherever it hangs now (Hideout Extensions' rooms have doors of their own).
            foreach (var t in UnityEngine.Object.FindObjectsOfType<Transform>())
            {
                if (t == null || !t.gameObject.activeInHierarchy || (t.position - SiegeBreach.Doorway).sqrMagnitude > 3f * 3f) continue;
                string door = SecurityDoors.Skip(1).FirstOrDefault(d => t.name == d);
                if (door != null && t.GetComponentsInChildren<Renderer>().Any(r => r.enabled)) showing.Add($"{t.name} (under {t.parent?.parent?.name ?? "nothing"})");
            }
            showing = showing.Distinct().ToList();
            string want = level >= 0 && level < SecurityDoors.Length ? SecurityDoors[level] : null;
            ok = levels.Count == 1 && levels[0] == level && (want == null ? showing.Count == 0 : showing.Count == 1 && showing[0].StartsWith(want));
            var front = SiegeShutters.Front;
            string shutter = front == null ? "no front shutter" : $"front shutter {(front.gameObject.activeSelf ? (SiegeShutters.IsOpen(front) ? "up" : "DOWN") : "not there")}";
            return $"Security level {level}: level object(s) on {string.Join(",", levels)}; doors showing: {(showing.Count == 0 ? "none" : string.Join(", ", showing))}; {shutter}";
        }

        private static IEnumerator SecurityDoor(string shots)
        {
            Log($"Front door: {DoorsShowing(out int level, out bool ok)}. {Verdict(ok)}");
            var area = UnityEngine.Object.FindObjectsOfType<HideoutArea>().FirstOrDefault(a => a.AreaTemplate != null && a.AreaTemplate.Type == EAreaType.Security);
            if (area?.Data == null || level < 1) yield break;
            // Down a level and back, as the shared hideout's levels are put in (the game's own SetCurrentLevel).
            try { area.Data.SetCurrentLevel(level - 1, true); }
            catch (Exception e) { Log("Front door: couldn't take Security down a level: " + e.Message); yield break; }
            yield return new WaitForSecondsRealtime(2f);
            Log($"Front door, Security taken down to {level - 1}: {DoorsShowing(out _, out bool down)}. {Verdict(down)}");
            ScreenCapture.CaptureScreenshot(Path.Combine(shots, "fix_security_down.png"));
            try { area.Data.SetCurrentLevel(level, true); }
            catch (Exception e) { Log("Front door: couldn't put Security back: " + e.Message); yield break; }
            yield return new WaitForSecondsRealtime(2f);
            Log($"Front door, Security back to {level}: {DoorsShowing(out _, out bool up)}. {Verdict(up)}");
        }

        // Decor mode shows what's hidden for being blown (to move or take away), and hides it again as it shuts.
        private static IEnumerator DecorMode()
        {
            var type = ModTypes.Find("HideoutInteriors", "HideoutInteriors.Interiors");
            var open = type == null ? null : AccessTools.Method(type, "OpenDecor");
            var shut = type == null ? null : AccessTools.Method(type, "CloseDecor");
            var hidden = hiddenAtStart.Where(h => h.T != null).ToList();
            if (open == null || shut == null || hidden.Count == 0) { Log($"Decor mode: {(open == null ? "Hideout Interiors' decor mode not found" : "nothing hidden")}: not tried."); yield break; }
            try { open.Invoke(null, null); }
            catch (Exception e) { Log("Decor mode: couldn't open it: " + (e.InnerException?.Message ?? e.Message)); yield break; }
            yield return new WaitForSecondsRealtime(1.5f);
            bool on = SiegeDecor.DecorOn;
            int shownIn = hidden.Count(h => h.T.gameObject.activeSelf && !h.What.StartsWith("shutter"));
            int placed = hidden.Count(h => !h.What.StartsWith("shutter"));
            try { shut.Invoke(null, null); }
            catch (Exception e) { Log("Decor mode: couldn't shut it: " + (e.InnerException?.Message ?? e.Message)); }
            yield return new WaitForSecondsRealtime(1.5f);
            int shownAfter = hidden.Count(h => h.T.gameObject.activeSelf);
            Log($"Decor mode {(on ? "open" : "DIDN'T OPEN")}: {shownIn} of the {placed} blown placed defences shown in it; shut, {shownAfter} of {hidden.Count} hidden things showing. {Verdict(on && shownIn == placed && shownAfter == 0)}");
        }

        private static List<SiegeDoorInteractive> Zones() =>
            UnityEngine.Object.FindObjectsOfType<SiegeDoorInteractive>().Where(z => z != null && z.Place.StartsWith(SiegeDoorUpgrades.RepairPlace)).ToList();

        private static string Offers(GamePlayerOwner owner, IInteractive z)
        {
            var state = owner == null ? null : InteractionContextHelper.GetAvailableActions(owner, z);
            return "\"" + string.Join("\" | \"", state?.Actions?.Select(a => a.Name + (a.Disabled ? " (disabled)" : "")) ?? new string[0]) + "\"";
        }

        private static object Reply() => Traverse.Create(typeof(SiegeDoorUpgrades)).Field("reply").GetValue();

        private static List<SiegeDamagePart> Damage() =>
            Traverse.Create(Reply()).Field("Damage").GetValue<List<SiegeDamagePart>>() ?? new List<SiegeDamagePart>();

        private static int InStash(params string[] templates)
        {
            if (!Singleton<HideoutRepresentation>.Instantiated) return -1;
            return Singleton<HideoutRepresentation>.Instance.AllStashItems.Count(i => templates.Contains(i.TemplateId.ToString()));
        }

        private const string Nails = "590c31c586f774245e3141b2", Bolts = "57347c5b245977448d35f6e1";

        // A repair done at the rubble: the materials go from the stash, the rubble goes when it's finished (without leaving the
        // hideout), and the Security station still offers the other repairs.
        private static IEnumerator Repair(Player me, string shots)
        {
            var owner = me.GetComponent<GamePlayerOwner>();
            var zone = Zones().FirstOrDefault(z => z.Place.Substring(SiegeDoorUpgrades.RepairPlace.Length).Split('+').Contains("defence"));
            if (zone == null) { Log("Repair: no rubble from a blown defence to repair at. FAIL"); yield break; }
            var state = InteractionContextHelper.GetAvailableActions(owner, zone);
            var act = state?.Actions?.FirstOrDefault(a => !a.Disabled && a.Name.IndexOf("defences", StringComparison.OrdinalIgnoreCase) >= 0);
            int nails = InStash(Nails), bolts = InStash(Bolts), blown = Damage().Count(d => d.Kind == "defence");
            if (act == null) { Log($"Repair: \"rebuild your defences\" can't be pressed at {zone.Place} ({Offers(owner, zone)}); stash nails {nails}, bolts {bolts}. FAIL"); yield break; }
            Log($"Repair: pressing \"{act.Name}\" at {zone.Place} for {blown} blown defence(s); stash nails {nails}, bolts {bolts}.");
            act.Action();
            yield return new WaitForSecondsRealtime(5f);
            int nailsAfter = InStash(Nails), boltsAfter = InStash(Bolts);
            var upgrade = (Traverse.Create(Reply()).Field("Upgrades").GetValue<List<SiegeDoorUpgrades.Upgrade>>() ?? new List<SiegeDoorUpgrades.Upgrade>()).FirstOrDefault(u => u.Repairs == "defence");
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Log($"Repair started: stash nails {nails} -> {nailsAfter}, bolts {bolts} -> {boltsAfter} (should each take {Math.Min(blown, 6)}); its state {upgrade?.State}, done in {(upgrade == null ? "?" : (upgrade.CompleteAt - now).ToString())} s. {Verdict(nails - nailsAfter == Math.Min(blown, 6) && bolts - boltsAfter == Math.Min(blown, 6))}");
            Log($"  The rubble now offers: {Offers(owner, zone)}");
            // Until it's finished, and a few seconds more.
            float until = Time.realtimeSinceStartup + 60f;
            while (Time.realtimeSinceStartup < until && upgrade != null && upgrade.CompleteAt > DateTimeOffset.UtcNow.ToUnixTimeSeconds()) yield return new WaitForSecondsRealtime(1f);
            yield return new WaitForSecondsRealtime(8f);
            bool damageGone = Damage().All(d => d.Kind != "defence");
            bool spotGone = Zones().All(z => !z.Place.Substring(SiegeDoorUpgrades.RepairPlace.Length).Split('+').Contains("defence"));
            Log($"Repair finished (in the hideout, without leaving it): the defences' damage {(damageGone ? "gone" : "STILL LISTED")}, its rubble's repair {(spotGone ? "gone" : "STILL THERE: " + Offers(owner, Zones().First(z => z.Place.Contains("defence"))))}. {Verdict(damageGone && spotGone)}");
            var security = UnityEngine.Object.FindObjectsOfType<SiegeDoorInteractive>().FirstOrDefault(z => z.Place == "security");
            var others = Damage().Select(d => d.Kind).Distinct().ToList();
            string offers = security == null ? "" : Offers(owner, security);
            bool still = others.All(k => offers.IndexOf(k == "frontdoor" ? "repair the front door" : k == "wall" ? "patch the wall" : "rebuild your defences", StringComparison.OrdinalIgnoreCase) >= 0);
            Log($"  The Security station now offers: {offers} (still broken: {string.Join(", ", others)}). {Verdict(security != null && still)}");
            ScreenCapture.CaptureScreenshot(Path.Combine(shots, "fix_repaired.png"));
        }

        // ---- a teammate hired in the hideout comes to the Barracks without leaving it ------------------------------------------

        private static IEnumerator Hire()
        {
            const string Name = "Siegetesthire";
            var crew = GameObject.Find("Hideout Siege crew");
            int before = crew == null ? 0 : crew.transform.Cast<Transform>().Count(t => t.name.StartsWith("Hideout Siege teammate"));
            // As PIT's hire screen does it (prepare, then create), with BuildOne's voice and head.
            const string Ask = "{\"nickname\":\"" + Name + "\",\"voice\":\"5fc615110b735e7b024c76ea\",\"head\":\"5cde96047d6c8b20b577f016\"}";
            var hiring = System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    string prep = SPT.Common.Http.RequestHandler.PostJson("/singleplayer/pitfireteam/teammate/prepare", Ask);
                    var j = Newtonsoft.Json.Linq.JObject.Parse(prep);
                    var data = j["data"] as Newtonsoft.Json.Linq.JObject ?? j;
                    string token = (string)(data["QuoteToken"] ?? data["quoteToken"]);
                    if (string.IsNullOrEmpty(token)) return "no quote: " + prep;
                    string made = SPT.Common.Http.RequestHandler.PostJson("/singleplayer/pitfireteam/teammate/create", "{\"quoteToken\":\"" + token + "\"," + Ask.Substring(1));
                    return "hired: " + (made.Length > 160 ? made.Substring(0, 160) : made);
                }
                catch (Exception e) { return "threw: " + e.Message; }
            });
            while (!hiring.IsCompleted) yield return null;
            Log($"Hire in the hideout ({before} teammates in the Barracks): PIT says {hiring.Result}");
            float until = Time.realtimeSinceStartup + 40f;
            Transform found = null;
            while (Time.realtimeSinceStartup < until && found == null)
            {
                yield return new WaitForSecondsRealtime(1f);
                crew = GameObject.Find("Hideout Siege crew");
                found = crew == null ? null : crew.transform.Cast<Transform>().FirstOrDefault(t => t.name == "Hideout Siege teammate " + Name);
            }
            int after = crew == null ? 0 : crew.transform.Cast<Transform>().Count(t => t.name.StartsWith("Hideout Siege teammate"));
            Log($"Hire: {Name} {(found != null ? $"is in the Barracks at {found.position:F1}" : "NEVER CAME to the Barracks (40 s)")}; {before} -> {after} teammates there. {Verdict(found != null)}");
        }

        // ---- the sentry's Load, in the hideout -------------------------------------------------------------------------------

        private static void SentryLoad(Player me)
        {
            const string CaseTemplate = "6a5e6e1e00000000000a0002";
            string profile = Singleton<HideoutRepresentation>.Instantiated ? Singleton<HideoutRepresentation>.Instance._session?.Profile?.Id : me.ProfileId;
            if (Singleton<HideoutRepresentation>.Instantiated)
            {
                var cases = Singleton<HideoutRepresentation>.Instance.AllStashItems.Where(i => i.TemplateId.ToString() == CaseTemplate).ToList();
                Log($"Sentry cases in the stash: {string.Join(", ", cases.Select(c => $"{c.Id} ({c.GetAllItems().Where(i => i != c && !(i is Magazine)).Sum(i => i.StackObjectsCount)} rounds)"))}.");
            }
            var placed = SiegeDecor.Raw(SiegeGun.DecorKey).Where(t => t != null && t.position.y > -500f).ToList();
            if (placed.Count == 0) { Log("Sentry: none placed in the hideout. FAIL"); return; }
            foreach (var t in placed)
            {
                string id = SiegeGun.CaseFor(t, profile, out int rounds, out string why);
                bool prompt = t.GetComponentInChildren<SiegeSentryInteractive>(true) != null;
                Log($"Sentry at {t.position:F1}: Load {(prompt ? "offered" : "NOT OFFERED")}, opens case {id ?? "none (" + why + ")"} with {rounds} rounds. {Verdict(prompt && id != null && rounds > 0)}");
            }
        }

        // ---- Hideout Extensions' lamps, with the lights off, on tubes and on bulbs --------------------------------------------

        private static IEnumerator Lights(Player me, string shots)
        {
            var controller = UnityEngine.Object.FindObjectOfType<HideoutController>(true);
            var lighting = AccessTools.TypeByName("HideoutExtensions.Lighting");
            ELightingLevel? was = lighting == null ? null : Traverse.Create(lighting).Field("level").GetValue<ELightingLevel?>();
            if (controller == null) { Log("Lamps: no hideout controller to switch the lights with."); try { Lamps("as they are"); } catch (Exception) { } yield break; }
            // Standing in a Hideout Extensions room under one of its lamps, looking up at it, for a picture in each setting.
            var lamp = UnityEngine.Object.FindObjectsOfType<LampController>(true).Where(l => l.Id != null && l.Id.StartsWith("HideoutExtensions.lamp.") && l.gameObject.activeInHierarchy)
                .OrderBy(l => (l.transform.position - new Vector3(24f, 2.9f, 21.4f)).sqrMagnitude).FirstOrDefault();
            Vector3? lookAt = lamp == null ? (Vector3?)null : lamp.transform.position;
            if (lookAt != null)
            {
                var stand = StandNear(new Vector3(lookAt.Value.x, 1f, lookAt.Value.z), 1.8f);
                if (stand != null) { me.Teleport(stand.Value.Stand, true); yield return new WaitForSeconds(.5f); }
                else lookAt = null;
            }
            foreach (var level in new[] { ELightingLevel.Off, ELightingLevel.FluorescentLamps, ELightingLevel.LightBulbs })
            {
                try { controller.SetLightLevel(level); }
                catch (Exception e) { Log($"Lamps: couldn't switch the lights to {level}: {e.Message}"); continue; }
                // Fluorescent tubes take a while to come on.
                for (int i = 0; i < 16; i++) { if (lookAt != null) Showcase.Look(me, lookAt.Value, .25f); yield return new WaitForSeconds(.5f); }
                ELightingLevel? now = lighting == null ? null : Traverse.Create(lighting).Field("level").GetValue<ELightingLevel?>();
                try
                {
                    int shining = Lamps($"{level} (Hideout Extensions has {now})");
                    bool on = level != ELightingLevel.Off;
                    Log($"  The rooms' lamps {(on ? "should shine" : "should be dark")}: {shining} lights shining. {Verdict(on ? shining > 0 : shining == 0)}");
                }
                catch (Exception e) { Log("Lamps: " + e); }
                try { FreshTube(level.ToString()); } catch (Exception e) { Log("Fresh tube: " + e); }
                if (lookAt != null) ScreenCapture.CaptureScreenshot(Path.Combine(shots, $"fix_lamps_{level}.png"));
                yield return new WaitForSeconds(.5f);
            }
            try { controller.SetLightLevel(was ?? ELightingLevel.FluorescentLamps); } catch (Exception) { }
            Log($"Lamps: the lights put back to {was?.ToString() ?? "fluorescent tubes"}.");
        }

        // Hideout Extensions' lamps (their game lamp scripts have its ids): each one's top against what's above it.
        private static int Lamps(string lights)
        {
            var lamps = UnityEngine.Object.FindObjectsOfType<LampController>(true).Where(l => l.Id != null && l.Id.StartsWith("HideoutExtensions.lamp.")).ToList();
            int bad = 0, shown = 0, lit = 0, shining = 0;
            var states = new Dictionary<string, int>();
            var holders = new HashSet<Transform>();
            foreach (var lamp in lamps)
            {
                Transform holder = lamp.transform;
                while (holder.parent != null && !holder.name.StartsWith("Extension ")) holder = holder.parent;
                if (!holders.Add(holder) || !holder.gameObject.activeInHierarchy) continue;
                shown++;
                if (lamp.LampState == Turnable.EState.On) lit++;
                states[lamp.LampState.ToString()] = (states.TryGetValue(lamp.LampState.ToString(), out int k) ? k : 0) + 1;
                shining += holder.GetComponentsInChildren<Light>().Count(l => l.enabled && l.intensity > 0f);
                var lods = holder.GetComponentInChildren<LODGroup>(true);
                var drawn = (lods == null ? new Renderer[0] : lods.GetLODs().SelectMany(l => l.renderers ?? new Renderer[0]))
                    .Where(r => r is MeshRenderer && r != null && r.enabled && r.gameObject.activeInHierarchy && r.GetComponent<MeshFilter>()?.sharedMesh != null).ToList();
                if (drawn.Count == 0)
                    drawn = holder.GetComponentsInChildren<MeshRenderer>().Where(r => r.enabled && r.GetComponent<MeshFilter>()?.sharedMesh != null && r.name.IndexOf("SHADOW", StringComparison.OrdinalIgnoreCase) < 0 && r.name.IndexOf("Area", StringComparison.Ordinal) < 0).Cast<Renderer>().ToList();
                if (drawn.Count == 0) continue;
                float top = drawn.Max(r => r.bounds.max.y);
                Vector3 mid = drawn.Aggregate(drawn[0].bounds, (b, r) => { b.Encapsulate(r.bounds); return b; }).center;
                var above = Physics.RaycastAll(new Vector3(mid.x, top - .02f, mid.z), Vector3.up, 4f, ~0, QueryTriggerInteraction.Ignore)
                    .Where(h => !h.transform.IsChildOf(holder)).OrderBy(h => h.distance).ToList();
                bool off = above.Count > 0 && above[0].point.y - top > .15f;
                if (!off) continue;
                bad++;
                if (bad <= 5) Log($"  {holder.name} at {mid:F1}: top {top:F2}, {above[0].point.y - top:F2} m under {above[0].collider.name} (HANGING LOW).");
            }
            Log($"Lamps with the lights {lights}: {shown} fittings showing ({string.Join(", ", states.Select(p => $"{p.Value} {p.Key}"))}), {shining} lights shining; {(bad == 0 ? "every one against the ceiling. PASS" : $"{bad} hanging low. FAIL")}");
            return shining;
        }

        // A tube fitted as Hideout Extensions fits a room's (from the shooting range's lamp, lit or not as the lights are now):
        // its model's top on the ceiling, whatever its lights' shapes reach.
        private static void FreshTube(string lights)
        {
            var extensions = AccessTools.TypeByName("HideoutExtensions.Extensions");
            var parts = extensions == null ? null : AccessTools.Property(extensions, "Parts")?.GetValue(null);
            if (parts == null) { Log("Fresh tube: Hideout Extensions' scene parts aren't there."); return; }
            var holder = new GameObject("Hideout Siege test tube");
            try
            {
                Vector3 at = new Vector3(0f, -300f, 0f);
                const float Ceiling = 3f;
                var tube = AccessTools.Method(parts.GetType(), "Tube")?.Invoke(parts, new object[] { holder.transform, at, 0f, Ceiling }) as Transform;
                if (tube == null) { Log("Fresh tube: none made."); return; }
                var lods = tube.GetComponentInChildren<LODGroup>(true);
                var model = (lods == null ? new Renderer[0] : lods.GetLODs().SelectMany(l => l.renderers ?? new Renderer[0])).Where(r => r is MeshRenderer && r != null && r.GetComponent<MeshFilter>()?.sharedMesh != null).ToList();
                var every = tube.GetComponentsInChildren<MeshRenderer>(true).Where(r => r.name.IndexOf("SHADOW", StringComparison.OrdinalIgnoreCase) < 0).ToList();
                if (model.Count == 0) { Log("Fresh tube: no model."); return; }
                float top = model.Max(r => r.bounds.max.y), everyTop = every.Max(r => r.bounds.max.y);
                var range = tube.GetComponentsInChildren<LampController>(true).FirstOrDefault();
                Log($"Fresh tube with the lights {lights}: model top {top - at.y:F2} m over the floor (ceiling {Ceiling:F2}); everything it has reaches {everyTop - at.y:F2} "
                    + $"(fitting by that would hang it {everyTop - top:F2} m low); its lamp {range?.LampState}. {Verdict(Mathf.Abs(top - (at.y + Ceiling)) < .03f)}");
            }
            finally { UnityEngine.Object.Destroy(holder); }
        }
    }
}
