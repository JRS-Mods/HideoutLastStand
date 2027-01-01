using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.Game.Spawning;
using UnityEngine;
using UnityEngine.AI;
using System.Reflection;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    // New phases go on the end: the number is what goes over the network.
    internal enum SiegePhase { None, Cinematic, Intermission, Fighting, Won, Lost, Prep }

    /// <summary>What the HUD shows. The host's director writes it, and Fika carries it to the other players.</summary>
    internal static class SiegeState
    {
        internal static SiegePhase Phase;
        internal static int Wave, TotalWaves, Remaining, Tier, Kills;
        internal static string Banner = "", Notice = "";
        internal static float BannerUntil, CountdownUntil, NoticeUntil;

        /// <summary>
        /// Everything else the HUD shows that the host works out, by name: kills by player, where they're breaching, the
        /// siege's events and objectives. Carried to the other players with the rest. Times in it are seconds from now.
        /// </summary>
        internal static readonly Dictionary<string, string> Shared = new Dictionary<string, string>();

        internal static string Get(string key) => Shared.TryGetValue(key, out var v) ? v : "";

        internal static void Set(string key, string value)
        {
            if (string.IsNullOrEmpty(value)) Shared.Remove(key);
            else Shared[key] = value;
        }

        /// <summary>
        /// A place as the host writes one into what it shares ("x|y|z", the invariant way), read from parts[from] on. False
        /// (and nowhere) if they aren't three numbers.
        /// </summary>
        internal static bool TryPoint(string[] parts, int from, out Vector3 point)
        {
            point = default;
            const System.Globalization.NumberStyles number = System.Globalization.NumberStyles.Float;
            var invariant = System.Globalization.CultureInfo.InvariantCulture;
            if (parts == null || from < 0 || parts.Length < from + 3
                || !float.TryParse(parts[from], number, invariant, out float x)
                || !float.TryParse(parts[from + 1], number, invariant, out float y)
                || !float.TryParse(parts[from + 2], number, invariant, out float z)) return false;
            point = new Vector3(x, y, z);
            return true;
        }

        internal static string EncodeShared() => string.Join("\n", Shared.Select(p => p.Key + "=" + p.Value.Replace("\n", " ")));

        internal static void DecodeShared(string info)
        {
            Shared.Clear();
            if (string.IsNullOrEmpty(info)) return;
            foreach (string line in info.Split('\n'))
            {
                int at = line.IndexOf('=');
                if (at > 0) Shared[line.Substring(0, at)] = line.Substring(at + 1);
            }
        }

        internal static void Reset()
        {
            SiegeCamAlert.Reset();
            Shared.Clear();
            Phase = SiegePhase.None;
            Wave = TotalWaves = Remaining = Tier = Kills = 0;
            Banner = Notice = "";
            BannerUntil = CountdownUntil = NoticeUntil = 0f;
        }

        /// <summary>A small line for this player alone, never sent to the others.</summary>
        internal static void Notify(string text, float seconds = 2.5f)
        {
            Notice = text;
            NoticeUntil = Time.time + seconds;
        }

        // The only banners shown: the sabotage ones, which say something you have to go and put right, and held with the time to loot. The rest (waves,
        // breaches, shutters, the thief, a prisoner) were cut 2026-12-06 as too much on the screen: the counter, the
        // markers, the objectives and the camera blips say those.
        private static readonly HashSet<string> Shown = new HashSet<string>
        {
            "banner.powerCut", "banner.powerSurge", "banner.powerRestored", "banner.batteryFlat",
            "banner.generatorSabotaged", "banner.ventsDamaged", "banner.ventsRestored", "banner.intelWrecked",
            // And held, with how long you've got to loot them.
            "banner.held", "banner.wavesHeld", "banner.heldLoot", "banner.wavesHeldLoot",
        };

        internal static void Announce(string text, float seconds)
        {
            if (!Shown.Any(key => text != null && text.StartsWith(Loc.K(key).TrimEnd('\u0003'), System.StringComparison.Ordinal)))
            {
                Plugin.Log.LogInfo($"[siege] Banner not shown (cut): {Loc.Show(text)}");
                return;
            }
            Banner = text;
            BannerUntil = Time.time + seconds;
        }
    }

    /// <summary>Who attacks, weakest first: a siege's waves are mixes of these that get harder, as far as the hideout's defences call for.</summary>
    internal enum Rung { Scavs, Raiders, Pmcs, Smugglers, Rogues, BlackDivision }

    /// <summary>A boss, the guards he never comes without, and who else comes with him.</summary>
    internal sealed class BossPack
    {
        internal string Name;
        internal WildSpawnType Boss;
        internal (WildSpawnType Role, int Count)[] Guards = new (WildSpawnType, int)[0];
        internal (Rung Rung, int Count)[] Escort = new (Rung, int)[0];
        internal int FromTier;
    }

    internal sealed class WaveSpec
    {
        internal readonly (Rung Rung, int Count)[] Parts;
        // The boss whose wave this is, if it's one's: he and his guards, and the parts with them.
        internal readonly BossPack Boss;
        internal WaveSpec((Rung, int)[] parts, BossPack boss = null) { Parts = parts ?? new (Rung, int)[0]; Boss = boss; }

        /// <summary>
        /// The same wave for a bigger group: never smaller, nobody turns up who wasn't coming, and still the one boss with
        /// the guards he had (he's harder to put down instead: see the director's Toughen).
        /// </summary>
        internal WaveSpec Times(float by) => new WaveSpec(Parts.Select(p => (p.Rung, p.Count == 0 ? 0 : Mathf.Max(p.Count, Mathf.RoundToInt(p.Count * by)))).ToArray(), Boss);

        internal int Total => Parts.Sum(p => p.Count) + (Boss == null ? 0 : 1 + Boss.Guards.Sum(g => g.Count));

        /// <summary>Black Division cut the power before they come in. Nobody else does, a boss included.</summary>
        internal bool CutsPower => Boss == null && Parts.Any(p => p.Rung == Rung.BlackDivision && p.Count > 0);

        /// <summary>For the banner: the boss, or the hardest of who's in it; nothing for plain scavs.</summary>
        internal string Name
        {
            get
            {
                if (Boss != null) return Boss.Name;
                switch (Parts.Where(p => p.Count > 0).Select(p => p.Rung).DefaultIfEmpty(Rung.Scavs).Max())
                {
                    case Rung.Raiders: return "RAIDERS";
                    case Rung.Pmcs: return "PMCS";
                    case Rung.Smugglers: return "SMUGGLERS";
                    case Rung.Rogues: return "ROGUES";
                    case Rung.BlackDivision: return SiegeDirector.HaveBlackDivision() ? "BLACK DIVISION" : "RAIDERS AND ROGUES";
                    default: return "";
                }
            }
        }

        public override string ToString()
        {
            string parts = string.Join(" + ", Parts.Select(p => p.Count + " " + p.Rung));
            if (Boss == null) return parts;
            return $"{Boss.Name.ToLowerInvariant()} + {Boss.Guards.Sum(g => g.Count)} guards{(parts.Length > 0 ? " + " + parts : "")}";
        }
    }

    /// <summary>
    /// Runs the attack on the host (or alone). The first few attackers wait outside the front door while the defenders
    /// wake up and get ready. Then the door goes, and every wave comes down the stairwell and through it.
    /// </summary>
    internal sealed partial class SiegeDirector : MonoBehaviour
    {
        public SiegeDirector(System.IntPtr pointer) : base(pointer) { }

        // Black Division's bot types, added by that mod when it's installed.
        // Black Division's assault troops and its raiders: the two it gives gear to (its lead, breacher and support types have
        // none yet, and arrive empty-handed).
        private static readonly int[] BlackDivisionRoles = { 848421, 848426 };
        private const float RetargetEvery = 4f, PlantSeconds = 1.2f, WalkingSpeed = .15f, WalkGivesUp = 6f, StartOfWalk = 4.6f, AtTheDoorDistance = .6f;

        private readonly List<BotOwner> attackers = new List<BotOwner>();

        /// <summary>For the trace's status line: attackers alive and in all, the phase and the wave.</summary>
        internal static string Gauge()
        {
            var d = Instance;
            if (d == null) return null;
            int alive = 0;
            foreach (var b in d.attackers) if (b != null && !b.IsDead) alive++;
            return $"{SiegeState.Phase} wave {SiegeState.Wave}/{SiegeState.TotalWaves}, {alive} attackers alive of {d.attackers.Count}, {SiegeState.Remaining} left, {SiegeState.Kills} kills";
        }
        // The same attackers as a set: whether a bot is one of them is asked for every bot several times a frame (the AI
        // layer, the patches on bots' legs, doors and enemies, the sentries), and the list was walked each time.
        private readonly HashSet<BotOwner> attackerSet = new HashSet<BotOwner>();
        private readonly List<SpawnPointMarker> spawnPoints = new List<SpawnPointMarker>();
        private WaveSpec[] waves;
        private BotSpawner spawner;
        private int spawning;
        private readonly List<float> arriving = new List<float>();
        private float nextRetarget;
        private bool finished;
        private const float DoorClearsAfter = .5f, RushGivesUp = 8f, ArrivedWithin = 1.5f, StartsFightingWithin = 7f;
        private const float BehindTheDoor = 2f, SecondEntryAtLeast = 5f;
        private const int SecondEntryFromWave = 1, SecondEntryShare = 2;
        // They cut the power this long before they come in.
        private const float PowerCutBefore = 4f;
        private const int HandsAttempts = 3;
        private const float HandsGiveUp = 2f;
        private const float StageGivesUp = 15f, LeftByTheDoor = 1f, HoldingApart = .8f, ReleaseApart = .3f;
        private const float DoorCheckEvery = 1f, FuseSeconds = 5f, StuckSeconds = 8f, BreachWalkSeconds = 15f;
        internal const float InnerFuse = PlantSeconds + FuseSeconds;
        // From a reinforced door holding to the next charge on it going off.
        private const float Rebreach = 14f;
        private readonly Dictionary<BotOwner, (Vector3 Where, float When)> lastMoved = new Dictionary<BotOwner, (Vector3, float)>();
        private int staged;
        private float nextDoorCheck;
        private readonly List<BotOwner> toWalk = new List<BotOwner>();

        /// <summary>
        /// Waiting, and not one the siege walks itself (a breacher, or the one with the charge on the camera): his legs
        /// get no asking to move from anyone.
        /// </summary>
        internal static bool HeldStill(BotOwner bot) => bot != null && Waiting.Count > 0 && Waiting.Contains(bot) && !Breachers.Contains(bot)
            && !(SiegeState.Phase == SiegePhase.Cinematic && Instance != null && Instance.toWalk.Contains(bot));
        private bool breachInProgress, staging;
        private List<Vector3> holding;
        private Vector3 emergencyWay = Vector3.forward;
        // Which way each waiting attacker comes in, how many of the wave being staged go through the tunnel, and how many
        // have gone to each place so far.
        private enum Way { Stairs, Gate, Second }
        private enum Second { None, Tunnel, Emergency }
        private readonly Dictionary<BotOwner, Way> wayIn = new Dictionary<BotOwner, Way>();
        // The second way in this wave: where its share waits (staged with the rest during the break, so nothing heavy
        // happens as the wave starts), and for the Emergency Wall which side of its door they're on.
        private Second second;
        private readonly List<Vector3> secondSpots = new List<Vector3>();
        private int secondQuota, gateStaged, secondStaged;
        private float emergencySide;
        private Vector3 emergencyCentre;
        private bool emergencyBlown;
        private bool gateCharged;
        internal static readonly HashSet<BotOwner> Waiting = new HashSet<BotOwner>(), Breachers = new HashSet<BotOwner>();

        internal static SiegeDirector Instance;

        internal static void Begin()
        {
            if (Instance != null) return;
            Instance = new GameObject("Hideout Siege Director").AddComponent<SiegeDirector>();
        }

        internal static void End()
        {
            if (Instance != null)
            {
                // Stopped now, not at the end of the frame when Destroy gets to it. Left to then, a siege you'd left before the
                // breach carried on through that frame after its state was cleared: it blew the door of a hideout being taken
                // down, sealed it up again and set the phase to Fighting, so its wave stayed on screen back home and the next
                // siege skipped sealing (its stations' boxes stayed in front of the racks).
                Instance.finished = true;
                Instance.StopAllCoroutines();
                Instance.enabled = false;
                Destroy(Instance.gameObject);
            }
            Instance = null;
        }

        private void Awake()
        {
            Instance = this;
            SiegeState.Reset();
            SiegePush.Reset();
            SiegeTally.Reset();
            SiegeMarkers.Reset();
            SiegeEvents.Reset();
        }

        internal bool IsAttacker(BotOwner bot) => attackerSet.Contains(bot);

        private void AddAttacker(BotOwner bot)
        {
            attackers.Add(bot);
            attackerSet.Add(bot);
        }

        // Gone from the siege (taken off the map, away with what he came for): no longer one of them.
        private void DropAttacker(BotOwner bot)
        {
            attackers.Remove(bot);
            attackerSet.Remove(bot);
        }

        private void DropDeadAttackers()
        {
            attackers.RemoveAll(b => b == null || b.IsDead);
            attackerSet.RemoveWhere(b => b == null || b.IsDead);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            SiegePush.Reset();
            Waiting.Clear();
            Breachers.Clear();
            wayIn.Clear();
            rail?.Off();
        }

        // On IL2CPP the game only calls a void Start on a mod's component, never one returning IEnumerator.
        private void Start() => StartCoroutine(Run());

        private IEnumerator Run()
        {
            while (!Ready()) yield return new WaitForSeconds(.5f);
            // The camera comes on the moment everyone's in, held on the empty stairwell: your gear, the first wave and the
            // charge get ready behind it.
            SetPhase(SiegePhase.Cinematic);
            bool filmed = false;
            StartCoroutine(Tracked(SiegeCinematic.Play(), () => filmed = true));
            // The server's timings, for this siege: it's the host's game that keeps them.
            yield return SiegeRules.Ask();
            StartCoroutine(TeammatesInside());
            spawner = Singleton<IBotGame>.Instance.BotsController.BotSpawner;
            spawnPoints.AddRange(SiegeMap.Entrances);

            int tier = DefenceRating.Tier(DefenceRating.Percent(HideoutCopy.Levels()));
            SiegeState.Tier = tier;
            waves = SiegeModes.Scale(DefenceRating.Waves(tier, HideoutCopy.Seed));
            SiegeModes.Share();
            // Counted now, with everyone in: on the loading screen nobody knows yet who's joining.
            int defenders = Defenders().Count();
            float more = MoreFor(defenders);
            atOnce = AtOnceFor(defenders);
            bossHealth = Mathf.Max(more, BossHealthForTest);
            if (more > 1f)
            {
                waves = waves.Select(w => w.Times(more)).ToArray();
                Plugin.Log.LogInfo($"[siege] {defenders} defenders: waves are {more:0.##} times the size, {atOnce} attackers at once.");
            }
            SiegeState.TotalWaves = waves.Length;
            // On a headless, which siege this is comes from the server with the hideout of the one it's hosting for.
            SiegeOwner.Ask();
            SiegeState.Set("mode", SiegeLauncher.Mode);
            SiegeState.Set("place", SiegeLauncher.Place);
            endless = SiegeLauncher.Mode == SiegeLauncher.Endless;
            scheduled = waves.Length;
            if (endless) SiegeState.TotalWaves = 0;
            SiegeEvents.Plan(waves.Length, HideoutCopy.Seed ?? 0);
            gasSiege = SiegeGas.ThisSiege;
            SiegeState.Set("gasplan", gasSiege ? "1" : "");
            SiegeState.Set("intel", HideoutCopy.SeedKnown ? "1" : "");
            if (SiegeGas.Installed) Plugin.Log.LogInfo($"[siege] This siege {(gasSiege ? "brings" : "doesn't bring")} gas{(HideoutCopy.SeedKnown ? " (Intelligence knew)" : "")}.");
            PlanObjectives();
            Plugin.Log.LogInfo($"[siege] Tier {tier}: {string.Join(", ", waves.Select(w => w.ToString()))}. Black Division bots: {(HaveBlackDivision() ? "mod" : "stand-ins")}.");

            SiegeState.Wave = 1;
            var firstOrder = OrderFor(waves[0]);
            int firstStaged = Mathf.Min(firstOrder.Count, atOnce);
            float giveUp = Time.time + StageGivesUp;
            yield return Stage(firstOrder, giveUp, .3f);
            yield return new WaitUntil(new System.Func<bool>(() => staged >= firstStaged || Time.time >= giveUp));
            Plugin.Log.LogInfo($"[siege] {staged}/{firstStaged} attackers up the stairs.");
            if (!filmed) yield return TakeUpTheCharge(toWalk.FirstOrDefault());
            SiegeGun.Place();
            // Worked out now, while the door's still whole.
            var emergencyDoor = SiegeBreach.EmergencyDoor();
            if (emergencyDoor != null) emergencyWay = SiegeBreach.ThroughDoor(emergencyDoor);
            Coroutine walk = null;
            if (!filmed)
            {
                walk = StartCoroutine(WalkToTheDoor());
                StartCoroutine(KeepOutsideOnCamera());
            }
            // He's set off: the camera starts pushing in, in every game.
            SiegeState.Set("rolling", "1");
            Net.Broadcast();
            yield return new WaitUntil(new System.Func<bool>(() => filmed));
            // The camera's gone (or was skipped): whoever's not where he waits goes back there, out of sight. Skipped before
            // he'd set it, the charge goes on the door by itself.
            if (walk != null) StopCoroutine(walk);
            rail?.Off();
            if (!frontPlanted)
            {
                SiegeBreach.StopCarrying();
                Net.SendCarry("");
                PlantAt(SiegeBreach.FrontCharge);
                frontPlanted = true;
            }
            BackToWaiting();

            float prep = SiegeModes.PrepTime(HideoutCopy.Seed ?? 0);
            SiegeState.CountdownUntil = Time.time + prep;
            Plugin.Log.LogInfo($"[siege] {prep:F0} s to prepare, at {SiegeModes.Current}.");
            SiegeBreach.UpdateDoorBlocks();
            SetPhase(SiegePhase.Prep);
            // Placed, but not built at the Security station: it isn't there this siege, and here's why.
            string unbuilt = SiegeDecor.UnbuiltNote(), sentries = SiegeGun.StartLine();
            if (sentries != null) unbuilt = unbuilt == null ? sentries : sentries + "  \u00b7  " + unbuilt;
            unbuilt = SiegeGear.WhereItIs(unbuilt);
            // Only in the log now: the line across the screen as you woke was too much (the user, 2026-12-13).
            if (unbuilt != null) Plugin.Log.LogInfo("[siege] As you wake: " + unbuilt);
            SiegeBarracks.MusterIn();
            // An upgraded front door holds against a charge for each upgrade: another goes on, and the countdown starts again.
            int holds = HideoutCopy.DoorLevel;
            float nextHeldCheck = 0f;
            while (!finished)
            {
                while (Time.time < SiegeState.CountdownUntil && !finished)
                {
                    // Nobody's inside before the door goes.
                    if (Time.time >= nextHeldCheck) { nextHeldCheck = Time.time + .5f; KeepOutside(); }
                    if (holds == 0 && waves[0].CutsPower && SiegeState.CountdownUntil - Time.time <= PowerCutBefore) CutThePower();
                    // The cultist room's gate goes at the same moment as the front door.
                    if (holds == 0 && !gateCharged && SiegeEntries.Gate != null && SiegeState.CountdownUntil - Time.time <= InnerFuse)
                    {
                        gateCharged = true;
                        PlantAt(SiegeEntries.GateCharge);
                    }
                    yield return null;
                }
                if (finished || holds == 0) break;
                holds--;
                SiegeBreach.Held(SiegeBreach.FrontCharge);
                Net.SendDoor(true, SiegeBreach.FrontCharge, true);
                SiegeState.Announce(Loc.K("banner.doorHeld"), 3f);
                SiegeState.CountdownUntil = Time.time + Rebreach;
                Net.Broadcast();
                Plugin.Log.LogInfo($"[siege] The front door held: another charge, {holds} more it'll take.");
                yield return new WaitForSeconds(2f);
                PlantAt(SiegeBreach.FrontCharge);
            }
            if (finished) yield break;

            // The first wave's charges: the front door's one of them, however many times its upgrades made them set one.
            WaveCharges(0);
            TakeCharge("the front door");
            frontDown = true;
            SiegeBreach.Blow();
            SiegeMarkers.Breach(SiegeBreach.FrontCharge, Loc.K("place.frontDoor"));
            FlashThrough(SiegeBreach.Doorway, 0);
            GasThrough(SiegeBreach.Doorway, 0);
            Broke("frontdoor", "Front door", SiegeBreach.FrontCharge);
            GotIn();
            if (gateCharged)
            {
                SiegeBreach.Blast(SiegeEntries.GateCharge);
                Net.SendDoor(true, SiegeEntries.GateCharge);
                GotIn();
            }
            SiegeSounds.QuietAlarm();
            SiegeState.Announce(Loc.K("banner.breach"), 4f);
            SiegeShutters.Alarm("breach");
            SetPhase(SiegePhase.Fighting);
            SiegeSounds.Play("wave");
            StartCoroutine(Release());
            StartCoroutine(ClearRooms(0));
            bool firstWaveOver = false;
            StartCoroutine(Tracked(RunWave(firstOrder, 0), () => firstWaveOver = true));
            yield return new WaitUntil(new System.Func<bool>(() => firstWaveOver || finished));
            if (finished) yield break;

            for (int i = 1; endless || i < waves.Length; i++)
            {
                if (i >= waves.Length)
                {
                    System.Array.Resize(ref waves, i + 1);
                    waves[i] = EndlessWave(i);
                    Plugin.Log.LogInfo($"[siege] Endless wave {i + 1}: {waves[i]}.");
                }
                SiegeState.Wave = i + 1;
                SetPhase(SiegePhase.Intermission);
                SiegeState.CountdownUntil = Time.time + SiegeRules.BetweenWaves;
                Net.Broadcast();
                OutsideAtBreak();
                // The next wave comes in during the break rather than the fight, and waits up the stairs.
                var order = OrderFor(waves[i]);
                PlanSecondEntry(i, order.Count);
                StartCoroutine(Scout(waves[i]));
                // Advanced breach detection: where this wave's coming in, before it does.
                if (HideoutCopy.Unlocked(SiegeUnlocks.Detection))
                {
                    string way = second == Second.Tunnel ? "way.frontAndWall" : second == Second.Emergency ? "way.frontAndEmergency" : "way.front";
                    SiegeState.Announce(Loc.K("banner.nextWave", Loc.K(way)), 4f);
                }
                var comingIn = StartCoroutine(Stage(order, SiegeState.CountdownUntil, .5f));
                if (SiegeEvents.SilentNow(i)) StartCoroutine(Silent(waves[i]));
                while (Time.time < SiegeState.CountdownUntil && !finished)
                {
                    string broken = HoldBroken();
                    if (broken != null)
                    {
                        Plugin.Log.LogInfo("[siege] They're coming early: " + broken + ".");
                        SiegeState.Announce(Loc.K("banner.early"), 3f);
                        SiegeState.CountdownUntil = Time.time;
                        Net.Broadcast();
                    }
                    if (Time.time >= nextKeptCheck) { nextKeptCheck = Time.time + .5f; KeepOutside(); }
                    KeepOnTheMap();
                    if (waves[i].CutsPower && SiegeState.CountdownUntil - Time.time <= PowerCutBefore) CutThePower();
                    if (HideoutCopy.Unlocked(SiegeUnlocks.Alarm)) Sensors();
                    yield return new WaitForSeconds(.25f);
                }
                StopCoroutine(comingIn);
                if (finished) yield break;

                SetPhase(SiegePhase.Fighting);
                if (slipping.Count > 0) { yield return SlipIn(); if (finished) yield break; }
                SiegeSounds.Play("wave");
                // Who it is, the first time they turn up (a boss always).
                string who = waves[i].Name;
                bool said = waves[i].Boss == null && waves.Take(i).Any(w => w.Name == who);
                string title = !endless && i == waves.Length - 1 ? Loc.K("banner.finalWave") : Loc.K("banner.wave", i + 1);
                SiegeState.Announce(who.Length > 0 && !said ? Loc.K("banner.waveWho", title, Loc.Who(who)) : title, 4f);
                Net.Broadcast();
                SiegeEvents.WaveStarted(i);
                if (second == Second.Tunnel) StartCoroutine(TunnelEntry());
                else if (second == Second.Emergency) StartCoroutine(EmergencyEntry());
                StartCoroutine(Release(TogetherAfter()));
                StartCoroutine(Saboteur(i));
                StartCoroutine(Suppression(i));
                StartCoroutine(GasHoldouts(i));
                StartCoroutine(ClearRooms(i));
                StartCoroutine(Thief(i));
                StartCoroutine(IntelSaboteur(i));
                yield return RunWave(order, i);
                if (finished) yield break;
            }
            Victory();
        }

        private bool endless;
        // For the after-action report.
        private int defencesLost, doorsBlown;

        // How many ways in they've made: the front door, the cultist room's gate, the wall at the tunnel's end and the
        // Emergency Wall, each once. The after-action report's "times they got in" and the threat board's record. (It was
        // the count of every marker shown, the alarm's, the thief's and the scout's among them: 35 in a five-wave siege.)
        private int waysIn;

        private void GotIn() => SiegeState.Set("in", (++waysIn).ToString());

        // The intrusion alarm: a sensor on each doorway (the front door, the Emergency Wall and your inner doors). The first
        // of them through one sets it off: the alarm, and a marker on it. Each doorway once a wave, and not all at once.
        // A doorway's known by its kind and where it is, to the metre.
        private const int FrontDoorSensor = 0, EmergencySensor = 1, DoorSensor = 2;
        private readonly HashSet<(int Kind, Vector3Int At)> tripped = new HashSet<(int, Vector3Int)>();
        private readonly List<(int Kind, Vector3 At)> sensed = new List<(int, Vector3)>();
        private float nextSensor, nextTrip;
        private int sensorWave;

        private void Sensors()
        {
            if (Time.time < nextSensor) return;
            nextSensor = Time.time + .25f;
            if (sensorWave != SiegeState.Wave) { sensorWave = SiegeState.Wave; tripped.Clear(); }
            sensed.Clear();
            sensed.Add((FrontDoorSensor, SiegeBreach.Doorway));
            if (emergencyCentre != Vector3.zero) sensed.Add((EmergencySensor, emergencyCentre));
            foreach (var (_, centre) in SiegeBreach.InnerDoors()) sensed.Add((DoorSensor, centre));
            foreach (var bot in attackers)
            {
                if (bot == null || bot.IsDead || Waiting.Contains(bot)) continue;
                Vector3 position = bot.Position;
                foreach (var (kind, at) in sensed)
                {
                    var key = (kind, Vector3Int.RoundToInt(at));
                    if (tripped.Contains(key) || Flat(position - at).sqrMagnitude > 1.2f * 1.2f || Mathf.Abs(position.y - at.y) > 2f) continue;
                    if (Time.time < nextTrip) return;
                    tripped.Add(key);
                    nextTrip = Time.time + 2f;
                    SiegeSounds.Play("beep");
                    SiegeMarkers.Breach(at, Loc.K("marker.alarm", Loc.K(kind == FrontDoorSensor ? "place.frontDoor" : kind == EmergencySensor ? "place.emergencyWall" : "place.door")));
                    Plugin.Log.LogInfo($"[siege] The intrusion alarm: one of them through the {(kind == FrontDoorSensor ? "front door" : kind == EmergencySensor ? "emergency wall" : "door")} at {at:F1}.");
                    return;
                }
            }
        }
        private readonly HashSet<EFT.Interactive.Door> heldLocks = new HashSet<EFT.Interactive.Door>();
        // What this siege broke, for the server to keep until it's repaired.
        private readonly List<SiegeDamagePart> broke = new List<SiegeDamagePart>();

        // A placed defence's Hideout Interiors id goes with it, so it's that one that sits out until it's rebuilt, wherever it's moved.
        private void Broke(string kind, string name, Vector3 at, string key = null) => broke.Add(new SiegeDamagePart { Kind = kind, Name = name, X = at.x, Y = at.y, Z = at.z, Key = key });

        // Said once, as it ends: never for a practice.
        private void ReportDamage()
        {
            if (SiegeLauncher.Mode == SiegeLauncher.Practice || broke.Count == 0) return;
            SiegeBackend.Damage(broke);
            Plugin.Log.LogInfo($"[siege] This siege broke {broke.Count} things: " + string.Join(", ", broke.Select(b => b.Name)));
        }
        private int scheduled;

        // Past the siege's own waves: its last mixed wave again, a fifth bigger each time, and every fourth its last wave
        // (the boss, or Black Division) again, bigger too.
        private WaveSpec EndlessWave(int i)
        {
            int k = i - scheduled + 1;
            var last = waves[scheduled - 1];
            var mixed = scheduled >= 2 ? waves[scheduled - 2] : waves[0];
            return k % 4 == 0 ? last.Times(1f + .15f * k) : mixed.Times(1f + .2f * k);
        }

        /// <summary>Endless: leave in a break. It's held as far as it got, and what's in the stash boxes is kept.</summary>
        internal void LeaveEndless()
        {
            if (finished || !endless || SiegeState.Phase != SiegePhase.Intermission) return;
            Victory();
        }

        // Who's in a wave, the last to turn up first.
        private static List<WildSpawnType> OrderFor(WaveSpec wave)
        {
            var order = new List<WildSpawnType>();
            foreach (var (rung, count) in wave.Parts)
                for (int i = 0; i < count; i++) order.Add(RoleOn(rung, i));
            if (wave.Boss != null)
            {
                order.Add(wave.Boss.Boss);
                foreach (var (role, count) in wave.Boss.Guards)
                    for (int i = 0; i < count; i++) order.Add(role);
            }
            order = order.OrderBy(_ => UnityEngine.Random.value).ToList();
            // The boss comes in before his guards, who are given him as they do (BoarGuardsPatch). They're sent from the end.
            if (wave.Boss != null)
            {
                int boss = order.IndexOf(wave.Boss.Boss), guard = order.FindLastIndex(r => wave.Boss.Guards.Any(g => g.Item1 == r));
                if (guard > boss)
                {
                    order.RemoveAt(boss);
                    order.Insert(guard, wave.Boss.Boss);
                }
            }
            return order;
        }

        // Smugglers are the game's own (its "arenaFighterEvent" bots, which Acid's Bot Placement System calls Smugglers).
        private static WildSpawnType RoleOn(Rung rung, int index)
        {
            switch (rung)
            {
                case Rung.Raiders: return WildSpawnType.pmcBot;
                case Rung.Pmcs: return index % 2 == 0 ? WildSpawnType.pmcBEAR : WildSpawnType.pmcUSEC;
                case Rung.Smugglers: return WildSpawnType.arenaFighterEvent;
                case Rung.Rogues: return WildSpawnType.exUsec;
                case Rung.BlackDivision: return EliteRole(index);
                default: return WildSpawnType.assault;
            }
        }

        // With more of you, a wave has more in it; but there's only ever the one boss (Killa and Tagilla come alone), so
        // he takes that much more putting down instead: every part of him, by as much as the waves have grown.
        private float bossHealth = 1f;
        /// <summary>For the test driver: a boss's health as it would be with this many times the players' share.</summary>
        internal static float BossHealthForTest = 1f;
        // For the test driver (SIEGE_ALWAYS): every chance of the attackers' tactics and the objectives comes up.
        internal static bool TestAlways;
        private static readonly HashSet<string> toughened = new HashSet<string>();

        private static void Toughen(Profile profile, float by)
        {
            try
            {
                var role = profile?.Info?.Settings?.Role;
                if (role == null || !role.Value.ToString().StartsWith("boss", StringComparison.OrdinalIgnoreCase) || profile.Health?.BodyParts == null) return;
                // Once each: a profile that didn't spawn can come round again.
                if (!toughened.Add(profile.Id)) return;
                foreach (var part in profile.Health.BodyParts.Values)
                {
                    if (part?.Health == null) continue;
                    part.Health.Maximum *= by;
                    part.Health.Current *= by;
                }
                Plugin.Log.LogInfo($"[siege] {role} has {by:0.##} times his health, for the number of you.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't toughen the boss: " + e.Message); }
        }

        // A boss or one of his guards: as the game sends them, not hardened like the rest.
        private static bool BossOrGuard(WildSpawnType role)
        {
            string name = role.ToString();
            return name.StartsWith("boss", StringComparison.OrdinalIgnoreCase) || name.StartsWith("follower", StringComparison.OrdinalIgnoreCase);
        }

        private static WildSpawnType EliteRole(int index)
        {
            if (HaveBlackDivision()) return (WildSpawnType)BlackDivisionRoles[index % BlackDivisionRoles.Length];
            return index % 2 == 0 ? WildSpawnType.pmcBot : WildSpawnType.exUsec;
        }

        // The hideout only has room for so many, however many of you there are: they wait past the gate, which has about this many places.
        private const int MostAtOnceForAGroup = 10;
        private int atOnce = SiegeRules.AttackersAtOnce;

        /// <summary>How much bigger each wave is for this many defenders: the setting's share more for each one after the first.</summary>
        internal static float MoreFor(int defenders) => 1f + Mathf.Max(0, defenders - 1) * SiegeRules.MorePerPlayer / 100f;

        // One more at a time for each extra defender, while waves grow for them. Never under what's been set.
        private static int AtOnceFor(int defenders)
        {
            int set = SiegeRules.AttackersAtOnce;
            if (defenders <= 1 || SiegeRules.MorePerPlayer <= 0) return set;
            return Mathf.Max(set, Mathf.Min(set + defenders - 1, MostAtOnceForAGroup));
        }

        private static BotDifficulty DifficultyFor(WildSpawnType role, int tier)
        {
            var usual = (role == WildSpawnType.assault && tier < 3) || BossOrGuard(role) ? BotDifficulty.normal : BotDifficulty.hard;
            return SiegeModes.Shots(usual, BossOrGuard(role));
        }

        // Everyone this hideout's siege will send, for loading up front.
        internal static List<CountTypeBotWave> Expected()
        {
            UnarmedAhead.Clear();
            int tier = DefenceRating.Tier(DefenceRating.Percent(HideoutCopy.Levels()));
            var counts = new Dictionary<WildSpawnType, int>();
            foreach (var wave in SiegeModes.Scale(DefenceRating.Waves(tier, HideoutCopy.Seed)))
                foreach (var role in OrderFor(wave))
                {
                    counts.TryGetValue(role, out int count);
                    counts[role] = count + 1;
                }
            // Reinforcements might come in any wave after the first: room for them too, so they don't load mid-fight.
            if (SiegeRules.Reinforcements)
            {
                var all = SiegeModes.Scale(DefenceRating.Waves(tier, HideoutCopy.Seed));
                for (int i = 1; i < all.Length; i++)
                {
                    int most = Mathf.Max(1, Mathf.RoundToInt(all[i].Total * .25f));
                    var rungs = all[i].Parts.Where(p => p.Count > 0).Select(p => p.Rung).ToList();
                    foreach (var role in rungs.Count == 0 ? new[] { WildSpawnType.pmcBot } : new[] { RoleOn(rungs.Max(), 0), RoleOn(rungs.Max(), 1) }.Distinct())
                    {
                        counts.TryGetValue(role, out int count);
                        counts[role] = count + most;
                    }
                }
            }
            return counts.Select(pair => new CountTypeBotWave(pair.Value, pair.Key, DifficultyFor(pair.Key, tier))).ToList();
        }

        // Brings attackers in ahead of time and holds them up the stairs, frozen, so the slow part isn't during a fight.
        private IEnumerator Stage(List<WildSpawnType> order, float until, float apart)
        {
            staging = true;
            staged = 0;
            for (int i = Mathf.Min(order.Count, atOnce); i > 0 && Time.time < until && !finished; i--)
            {
                SpawnOne(order[order.Count - 1]);
                order.RemoveAt(order.Count - 1);
                yield return new WaitForSeconds(apart);
            }
        }

        // One after another: all of them at once would jam on the stairs.
        private IEnumerator Release(float after = 0f)
        {
            staging = false;
            // Route-finding only learns the way through a blown door a moment after it's gone.
            yield return new WaitForSeconds(DoorClearsAfter + after);
            foreach (var bot in Waiting.ToList())
            {
                if (finished) yield break;
                if (wayIn.TryGetValue(bot, out Way way) && way == Way.Second) continue;
                Waiting.Remove(bot);
                if (bot == null || bot.IsDead) continue;
                Tell(bot);
                StartCoroutine(RushIn(bot));
                yield return new WaitForSeconds(ReleaseApart);
            }
        }

        // From the third wave, with Hideout Extensions' rooms: those in the tunnel blow the wall it ends at (the first time),
        // and come through it into the room.
        private IEnumerator TunnelEntry()
        {
            var group = SecondGroup();
            if (group.Count == 0) yield break;
            // The wall caving in: no charge, no warning, it just goes.
            if (!SiegeEntries.TunnelOpen && SiegeEvents.CollapseThisWave)
            {
                Vector3 at = SiegeEntries.TunnelCharge;
                SiegeBreach.Blast(at);
                Net.SendDoor(true, at);
                Broke("wall", "Wall", at);
                GotIn();
                SiegeMarkers.Breach(at, Loc.K("marker.wallGivenWay"));
                Plugin.Log.LogInfo("[siege] The tunnel wall caved in.");
                yield return new WaitForSeconds(DoorClearsAfter);
            }
            else if (!SiegeEntries.TunnelOpen)
            {
                SiegeState.Announce(Loc.K("banner.throughWall"), 4f);
                Vector3 at = SiegeEntries.TunnelCharge;
                SiegeMarkers.Breach(at, Loc.K("marker.throughWall"));
                float planted = Time.time;
                var charge = SiegeCharge.OnItsOwn(at).PutOn(at, SiegeEntries.TunnelOut, () => planted + InnerFuse - Time.time, false);
                yield return new WaitForSeconds(InnerFuse);
                if (charge != null) Destroy(charge);
                if (finished) yield break;
                SiegeBreach.Blast(at);
                Net.SendDoor(true, at);
                Broke("wall", "Wall", at);
                GotIn();
                FlashThrough(SiegeEntries.TunnelInside, SiegeState.Wave - 1);
                GasThrough(SiegeEntries.TunnelInside, SiegeState.Wave - 1);
                yield return new WaitForSeconds(DoorClearsAfter);
            }
            Vector3 inside = NavMesh.SamplePosition(SiegeEntries.TunnelInside, out var hit, 2f, NavMesh.AllAreas) ? hit.position : SiegeEntries.TunnelInside;
            foreach (var bot in group)
            {
                if (finished) yield break;
                Waiting.Remove(bot);
                if (bot == null || bot.IsDead) continue;
                Tell(bot);
                StartCoroutine(RushTo(bot, inside));
                yield return new WaitForSeconds(ReleaseApart);
            }
        }

        private List<BotOwner> SecondGroup() => Waiting.Where(b => b != null && !b.IsDead && wayIn.TryGetValue(b, out Way w) && w == Way.Second).ToList();

        // From the third wave, some of each wave come another way: through the tunnel to Hideout Extensions' room if
        // there is one, otherwise through the Emergency Wall's door from the side nobody's on. Worked out as the break starts.
        private void PlanSecondEntry(int wave, int coming)
        {
            second = Second.None;
            secondSpots.Clear();
            secondStaged = 0;
            secondQuota = 0;
            if (wave < SecondEntryFromWave) return;
            if (SiegeEntries.TunnelUsable)
            {
                second = Second.Tunnel;
                secondSpots.AddRange(SiegeEntries.TunnelHolding);
            }
            else if (EmergencySpots(secondSpots)) second = Second.Emergency;
            if (second != Second.None) secondQuota = SecondShare(Mathf.Min(coming, atOnce));
        }

        // Out of sight behind the Emergency Wall's door, on the side further from everyone defending.
        private bool EmergencySpots(List<Vector3> spots)
        {
            var door = SiegeBreach.EmergencyDoor();
            var defenders = Defenders().ToList();
            if (door == null || defenders.Count == 0) return false;
            bool No(string why)
            {
                spots.Clear();
                Plugin.Log.LogInfo($"[siege] Nobody comes through the Emergency Wall this wave ({why}): they all come by the front door.");
                return false;
            }
            // Only while it's a wall: in a hideout built out past it, its door is one between two of your rooms, and those
            // waiting "behind" it stood in the middle of your hideout. Once they've blown it, it's the way they made.
            if (!emergencyBlown && !SiegeBreach.IsShut(door)) return No("its door is open");
            Vector3 centre = SiegeBreach.CentreOf(door), way = emergencyWay;
            Vector3 PointOn(float side) => centre + way * (side * BehindTheDoor);
            float Clearance(Vector3 p) => defenders.Min(d => (d.Position - p).sqrMagnitude);
            float far = Clearance(PointOn(1f)) >= Clearance(PointOn(-1f)) ? 1f : -1f;
            if (!NavMesh.SamplePosition(PointOn(far), out var hit, 1.5f, NavMesh.AllAreas)) return No("no floor behind it");
            if (Clearance(hit.position) < SecondEntryAtLeast * SecondEntryAtLeast) return No("one of you is by it");
            if (!emergencyBlown)
            {
                // With the door shut, a way round to the far side means that side's part of the hideout you're defending.
                var round = new NavMeshPath();
                foreach (var defender in defenders)
                    if (NavMesh.SamplePosition(defender.Position, out var feet, 2f, NavMesh.AllAreas)
                        && NavMesh.CalculatePath(feet.position, hit.position, NavMesh.AllAreas, round) && round.status == NavMeshPathStatus.PathComplete)
                        return No("the far side of it is part of your hideout");
            }
            Vector3 across = Vector3.Cross(Vector3.up, way);
            for (int i = 0; i < 6; i++)
            {
                Vector3 spot = hit.position + way * far * (i % 2) * .8f + across * (i / 2 - 1) * .8f;
                spots.Add(NavMesh.SamplePosition(spot, out var near, 1.5f, NavMesh.AllAreas) ? near.position : hit.position);
            }
            if (spots.Any(SiegeMoves.Seen)) return No("you'd see them waiting");
            emergencySide = far;
            emergencyCentre = centre;
            Plugin.Log.LogInfo($"[siege] Some of this wave come through the Emergency Wall at {centre:F2}, from {hit.position:F2}.");
            return true;
        }

        // They blow the Emergency Wall's door if it's shut, then come through it.
        private IEnumerator EmergencyEntry()
        {
            var group = SecondGroup();
            if (group.Count == 0) yield break;
            var door = SiegeBreach.EmergencyDoor();
            Vector3 PointOn(float side) => emergencyCentre + emergencyWay * (side * BehindTheDoor);
            if (door != null && SiegeBreach.IsShut(door) && !breachInProgress)
            {
                breachInProgress = true;
                SiegeState.Announce(Loc.K("banner.emergencyWall"), 4f);
                SiegeMarkers.Breach(emergencyCentre, Loc.K("place.emergencyWall"));
                Vector3 at = SiegeBreach.ChargeSpot(emergencyCentre, PointOn(emergencySide));
                PlantAt(at);
                yield return new WaitForSeconds(InnerFuse);
                SiegeBreach.Blast(at);
                Net.SendDoor(true, at);
                emergencyBlown = true;
                Broke("wall", "Emergency Wall", at);
                GotIn();
                FlashThrough(emergencyCentre, SiegeState.Wave - 1);
                GasThrough(emergencyCentre, SiegeState.Wave - 1);
                yield return new WaitForSeconds(DoorClearsAfter);
                breachInProgress = false;
            }
            Vector3 beyond = NavMesh.SamplePosition(PointOn(-emergencySide), out var other, 2f, NavMesh.AllAreas) ? other.position : emergencyCentre;
            foreach (var bot in group)
            {
                if (finished) yield break;
                Waiting.Remove(bot);
                if (bot == null || bot.IsDead) continue;
                Tell(bot);
                StartCoroutine(RushTo(bot, beyond));
                yield return new WaitForSeconds(ReleaseApart);
            }
        }

        // Your teammates stay your side of the front door until it's down (PIT may start them out on the stairs), checked
        // from the start (PIT's come in a few seconds after you) through the camera and the countdown.
        private bool frontDown;

        private IEnumerator TeammatesInside()
        {
            while (!finished && !frontDown)
            {
                try { SiegeGuard.KeepInside(); }
                catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't keep your teammates inside: " + e.Message); }
                yield return new WaitForSeconds(.5f);
            }
        }

        // Left to think for themselves on the stairs, attackers who know you're somewhere inside take cover up there and stay.
        // So they come through the door on their own legs first, and start thinking once they're in or someone's close.
        private IEnumerator RushIn(BotOwner bot)
        {
            Vector3 across = Vector3.Cross(Vector3.up, SiegeBreach.Outward);
            Vector3 spot = SiegeBreach.Doorway - SiegeBreach.Outward * UnityEngine.Random.Range(2f, 4f) + across * UnityEngine.Random.Range(-1.5f, 1.5f);
            spot = NavMesh.SamplePosition(spot, out var hit, 2f, NavMesh.AllAreas) ? hit.position : SiegeBreach.Doorway - SiegeBreach.Outward * 1.5f;
            return RushTo(bot, spot);
        }

        private IEnumerator RushTo(BotOwner bot, Vector3 spot)
        {
            if (bot == null || bot.IsDead || Breachers.Contains(bot)) yield break;
            Breachers.Add(bot);
            SiegePush.Order(bot, spot);
            float giveUp = Time.time + RushGivesUp;
            float nextRoute = 0f, stillSince = Time.time;
            Vector3 wasAt = bot.Position;
            // Not past the raid's end, nor once the bot's been taken down (its mover and body go before it's marked dead).
            while (Time.time < giveUp && !finished && bot != null && !bot.IsDead && bot.Mover != null && bot.GetPlayer != null
                && (bot.Position - spot).sqrMagnitude > ArrivedWithin * ArrivedWithin
                && !DefenderWithin(bot.Position, StartsFightingWithin))
            {
                // Its thinking's stopped while it's on this, so it's walked from here, along the siege's floor.
                if (Time.time >= nextRoute) { nextRoute = Time.time + 1f; SiegePush.Route(bot, spot); }
                // Jammed (in a tunnel's tight spots, or against another): a step along the way.
                if ((bot.Position - wasAt).sqrMagnitude > .4f * .4f) { wasAt = bot.Position; stillSince = Time.time; }
                else if (Time.time - stillSince > 3f)
                {
                    var way = new NavMeshPath();
                    if (NavMesh.SamplePosition(bot.Position, out var here, 1.5f, NavMesh.AllAreas) && NavMesh.CalculatePath(here.position, spot, NavMesh.AllAreas, way) && way.corners.Length > 1)
                        SiegeMoves.Step(bot, Vector3.MoveTowards(way.corners[0], way.corners[1], 1.2f), "a step along the way");
                    wasAt = bot.Position;
                    stillSince = Time.time;
                }
                bot.Mover.Sprint(false);
                bot.Mover.SetTargetMoveSpeed(1f);
                bot.Steering.LookToMovingDirection();
                yield return null;
            }
            Breachers.Remove(bot);
            SiegePush.Release(bot);
            Tell(bot);
        }

        // They can't defend themselves while they're held, so nobody gets to pick them off: leave by the door or hit one, and it starts.
        // Each waiting attacker's health as he took his place: one that comes in hurt hasn't been hit by you.
        private readonly Dictionary<BotOwner, float> heldAt = new Dictionary<BotOwner, float>();

        // Defenders already out of the front door as the break began (gone up the stairs after the last of the wave): they
        // don't bring the next wave on until they've been back in. A player's report: the last one hid up the stairs, they
        // went up and killed him, and the next wave came at once, with no break at all.
        private readonly HashSet<int> outsideAtBreak = new HashSet<int>();

        private static float OutOfTheDoor(Player p) => Vector3.Dot(p.Position - SiegeBreach.Doorway, SiegeBreach.Outward);

        private void OutsideAtBreak()
        {
            outsideAtBreak.Clear();
            foreach (var d in Defenders())
                if (OutOfTheDoor(d) > LeftByTheDoor)
                {
                    outsideAtBreak.Add(d.Id);
                    Plugin.Log.LogInfo($"[siege] {d.Profile?.Nickname} is out of the front door ({OutOfTheDoor(d):F1} m) as the break begins: it holds until they've been back in.");
                }
        }

        /// <summary>Why they come before the countdown's out (null if they don't): you went out to them, or one's been hit.</summary>
        private string HoldBroken()
        {
            foreach (var d in Defenders())
            {
                float outside = OutOfTheDoor(d);
                if (outsideAtBreak.Contains(d.Id)) { if (outside <= 0f) outsideAtBreak.Remove(d.Id); continue; }
                if (outside > LeftByTheDoor) return $"{d.Profile?.Nickname} went out of the front door ({outside:F1} m)";
            }
            foreach (var bot in Waiting)
            {
                if (Interop.Same(bot, lookingOut)) continue;
                if (bot == null || bot.IsDead) return "one of them was killed";
                // A bot whose body has already gone (being taken off the map) has nothing to ask: the throw would have
                // stopped the whole siege, which runs in the coroutine this is called from.
                var health = bot.GetPlayer?.ActiveHealthController?.GetBodyPartHealth(EBodyPart.Common);
                if (health == null) continue;
                if (!heldAt.TryGetValue(bot, out float was)) { heldAt[bot] = health.Value.Current; continue; }
                if (health.Value.Current < was - 1f) return $"a {bot.Profile?.Info?.Settings?.Role} was hurt ({was:F0} to {health.Value.Current:F0})";
            }
            return null;
        }

        // Spots near the top of the stairs, apart from each other: people standing inside each other can't walk.
        private Vector3 HoldingSpot(int index)
        {
            if (holding == null)
            {
                Vector3 first = StairSpot(StartOfWalk);
                holding = new List<Vector3> { first };
                // Behind the first if there's room: anyone nearer the door is in the way of the one who walks down on the camera.
                float Out(Vector3 p) => Vector3.Dot(p - SiegeBreach.Doorway, SiegeBreach.Outward);
                foreach (Vector3 p in SiegeMap.Walkable
                    .Where(p => Out(p) >= StartOfWalk - .3f)
                    .OrderBy(p => Out(p) >= StartOfWalk + .2f ? 0 : 1)
                    .ThenBy(p => (p - first).sqrMagnitude))
                {
                    if (holding.Count >= 20) break;
                    if (holding.All(h => (h - p).sqrMagnitude > HoldingApart * HoldingApart)) holding.Add(p);
                }
                Plugin.Log.LogInfo($"[siege] {holding.Count} places to wait up the stairs.");
            }
            return holding[index % holding.Count];
        }

        // On the camera: one of them walks down the stairs, sets the charge, turns round and walks back up, kept to the
        // middle of the stairwell (see SiegeRail): a bot's own movement picks its own speed and way through that narrow space.
        private bool frontPlanted;

        private SiegeRail rail;

        private IEnumerator WalkToTheDoor()
        {
            float started = Time.time;
            var planter = toWalk.FirstOrDefault();
            if (planter == null || planter.IsDead) yield break;
            rail = new SiegeRail(planter);
            yield return new WaitForSeconds(.2f);
            // Straight down the middle to the door, facing it all the way.
            yield return rail.Walk(StandAtTheDoor, WalkingSpeed, WalkGivesUp);
            // Down on his haunches, the charge on, and up again, all by hand. The game's own kneel for planting stops him
            // turning while it lasts, and when it ends it hands him back the walk he was doing before it: toward the door.
            yield return Crouch(planter, CrouchedPose);
            PlantAt(SiegeBreach.FrontCharge);
            frontPlanted = true;
            Plugin.Log.LogInfo($"[siege] Charge going on, {Time.time - started:F1} s after the camera came on, {rail.At:F2} m out from the door.");
            yield return new WaitForSeconds(PlantSeconds);
            yield return Crouch(planter, 1f);
            // Round as he sets off, and back up the same line to where he waits.
            yield return rail.Walk(StartOfWalk, WalkingBackSpeed, WalkGivesUp);
            Plugin.Log.LogInfo($"[siege] Clear of the door, {Time.time - started:F1} s after the camera came on, {rail.At:F2} m out from it.");
            // Round again to wait facing the door, as the rest do.
            yield return rail.Turn(-SiegeBreach.Outward, TurnSeconds);
            rail.Off();
            GunBack(planter);
        }

        // Gun on his back, both hands free, charge in his hand. It's in everyone's game: the others see his hands through the game's own networking.
        private static IEnumerator TakeUpTheCharge(BotOwner bot)
        {
            if (bot == null || bot.IsDead) yield break;
            var player = bot.GetPlayer;
            for (int attempt = 0; attempt < HandsAttempts && !(player.HandsController is IEmptyHandsController); attempt++)
            {
                bool answered = false;
                Interop.EmptyHands(player, _ => answered = true);
                float giveUp = Time.time + HandsGiveUp;
                while (!answered && Time.time < giveUp) yield return null;
                if (bot == null || bot.IsDead) yield break;
            }
            if (!(player.HandsController is IEmptyHandsController))
            {
                Plugin.Log.LogWarning("[siege] The one with the charge couldn't free his hands: it'll just appear on the door.");
                yield break;
            }
            SiegeBreach.Carry(player);
            Net.SendCarry(bot.ProfileId);
        }

        private static void GunBack(BotOwner bot)
        {
            if (bot == null || bot.IsDead || !(bot.GetPlayer.HandsController is IEmptyHandsController)) return;
            try { bot.WeaponManager.Selector.TakeMainWeapon(); }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't get a gun back in his hands: " + e.Message); }
        }

        // All of him: his body as well as where he's looking.
        private static void Face(BotOwner bot, Vector3 way)
        {
            if (bot != null && !bot.IsDead) SiegeRail.Square(bot.GetPlayer, Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg);
        }

        // How low he gets to set the charge on the front door (1 is standing), and how long getting down or up takes.
        private const float CrouchedPose = .1f, PoseSeconds = .45f;

        // Down or up, smoothly, as someone would. Nothing else about him changes: he can still turn and walk the moment he's up.
        private static IEnumerator Crouch(BotOwner bot, float to)
        {
            if (bot == null || bot.IsDead) yield break;
            var movement = bot.GetPlayer.MovementContext;
            float from = movement.PoseLevel;
            for (float t = 0f; t < PoseSeconds; t += Time.deltaTime)
            {
                if (bot == null || bot.IsDead) yield break;
                movement.SetPoseLevel(Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, t / PoseSeconds)));
                yield return null;
            }
            if (bot != null && !bot.IsDead) movement.SetPoseLevel(to);
        }

        // The game's own kneeling and fiddling with something, as when a player plants an item.
        private static void Kneel(BotOwner bot)
        {
            if (bot == null || bot.IsDead) return;
            try { bot.GetPlayer.CurrentManagedState.Plant(true, false, PlantSeconds + .3f, _ => { }); }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] " + e.Message); }
        }

        // The middle of a body on the stairs side of the shut front door is never nearer it than this: the door's in the way.
        // Nearer, something's put him through it.
        private const float KeepOutFromDoor = .1f;

        // Further than this from where he waits, someone waiting has been moved.
        private const float WanderedFrom = 1.5f;

        // How far out from the door he stands to set the charge: far enough that getting up again doesn't bump it.
        private const float StandAtTheDoor = .5f;
        // Down the stairs at a walk, and back up them rather quicker: the fuse is lit. Turning round takes this long.
        private const float WalkingBackSpeed = .3f, TurnSeconds = .8f;

        // On the stairs this far out from the door. The nearest walked floor, unless that's in or past the doorway: then
        // straight down on to the steps.
        private static Vector3 StairSpot(float outward)
        {
            Vector3 spot = SiegeBreach.Doorway + SiegeBreach.Outward * outward + Vector3.up * .7f;
            if (NavMesh.SamplePosition(spot, out var hit, 1.5f, NavMesh.AllAreas) && Vector3.Dot(hit.position - SiegeBreach.Doorway, SiegeBreach.Outward) > KeepOutFromDoor + .1f)
                return hit.position;
            return Physics.Raycast(spot + Vector3.up * .5f, Vector3.down, out var floor, 3f, EFTHardSettings.Instance.MOVEMENT_MASK, QueryTriggerInteraction.Ignore) ? floor.point : spot;
        }

        private static void PlantAt(Vector3 at)
        {
            SiegeBreach.Plant(at);
            Net.SendDoor(false, at);
        }

        private static IEnumerator Tracked(IEnumerator routine, System.Action done)
        {
            yield return routine;
            done();
        }

        private static bool Ready()
        {
            return Singleton<IBotGame>.Instantiated && Singleton<GameWorld>.Instantiated
                && Singleton<IBotGame>.Instance.BotsController?.BotSpawner != null
                && Singleton<AbstractGame>.Instantiated && Singleton<AbstractGame>.Instance.Status == GameStatus.Started
                && Defenders().Any();
        }

        private static void SetPhase(SiegePhase phase)
        {
            SiegeState.Phase = phase;
            Plugin.Log.LogInfo($"[siege] {phase}, wave {SiegeState.Wave}/{SiegeState.TotalWaves}");
            if (phase == SiegePhase.Fighting && SiegeQuiet.Kept > 0)
            {
                Plugin.Log.LogInfo($"[siege] Kept {SiegeQuiet.Kept} of the waiting attackers' voice lines quiet before this wave.");
                SiegeQuiet.Kept = 0;
            }
            Net.Broadcast();
        }

        private IEnumerator RunWave(List<WildSpawnType> order, int index)
        {
            WaveCharges(index);
            int queued = order.Count;
            // Staged in the break, some of the wave are already in: the wave's whole size is those and the rest.
            int size = queued + Waiting.Count;
            int reinforcing = SiegeModes.Reinforcing(index, size);
            bool regroup = Regroups(index);
            float regroupAt = 0f;
            while (!finished)
            {
                // Going badly for them: the last few pull back, and come again with more.
                if (regroup && regroupAt == 0f && queued == 0 && SiegeState.Remaining >= 2 && SiegeState.Remaining <= Mathf.Max(2, size * 2 / 5))
                {
                    FallBack();
                    regroupAt = Time.time + RegroupAfter;
                }
                if (regroup && regroupAt > 0f && Time.time >= regroupAt)
                {
                    regroup = false;
                    int more = Mathf.Max(1, Mathf.RoundToInt(size * .3f));
                    var role = Reinforcement(waves[index]);
                    for (int r = 0; r < more; r++) order.Insert(0, role);
                    queued += more;
                    SiegeState.Announce(Loc.K("banner.comingBack"), 3f);
                    SiegeMarkers.Breach(SiegeBreach.Doorway, Loc.K("banner.comingBack"));
                    Plugin.Log.LogInfo($"[siege] They're back, with {more} more.");
                }
                // Half of them down: the reinforcements turn up, by the front door, of the toughest kind in the wave.
                if (reinforcing > 0 && SiegeState.Remaining > 0 && SiegeState.Remaining <= size / 2)
                {
                    var role = Reinforcement(waves[index]);
                    for (int r = 0; r < reinforcing; r++) order.Insert(0, role);
                    queued += reinforcing;
                    Plugin.Log.LogInfo($"[siege] Reinforcements: {reinforcing} {role} for wave {index + 1}.");
                    reinforcing = 0;
                    SiegeState.Announce(Loc.K("banner.reinforcements"), 3f);
                    SiegeMarkers.Breach(SiegeBreach.Doorway, Loc.K("banner.reinforcements"));
                }
                DropDeadAttackers();
                arriving.RemoveAll(sent => Time.time - sent > 45f);
                int alive = attackers.Count + spawning + arriving.Count;
                while (queued > 0 && alive < atOnce)
                {
                    SpawnOne(order[--queued]);
                    alive++;
                    yield return new WaitForSeconds(.35f);
                }
                int remaining = alive + queued;
                if (remaining != SiegeState.Remaining) { SiegeState.Remaining = remaining; Net.Broadcast(); }
                if (remaining == 0) yield break;
                if (Time.time >= nextRetarget) { nextRetarget = Time.time + RetargetEvery; Retarget(); }
                if (Time.time >= nextDoorCheck) { nextDoorCheck = Time.time + DoorCheckEvery; CheckDoors(); CheckDefences(); CheckStuck(); SmokeIn(index); }
                KeepOnTheMap();
                if (HideoutCopy.Unlocked(SiegeUnlocks.Alarm)) Sensors();
                // Who the cameras can see, for everyone's HUD.
                string cams = SiegeCctv.Spotting(attackers);
                if (cams != SiegeState.Get("cams"))
                {
                    // A camera that's newly seen one of them sounds the camera alarm: the shutters come down (with the
                    // Surveillance room's second level; SiegeShutters.Alarm checks that, and keeps quiet for a while after).
                    var before = new HashSet<string>(SiegeState.Get("cams").Split(',').Select(c => c.Split(':')[0]).Where(c => c != ""));
                    var newly = cams.Split(',').Select(c => c.Split(':')[0]).Where(c => c != "" && !before.Contains(c)).ToList();
                    SiegeState.Set("cams", cams);
                    if (newly.Count > 0)
                    {
                        if (before.Count == 0) Plugin.Log.LogInfo($"[siege] Camera alarm: {(newly.Count == 1 ? "camera" : "cameras")} {string.Join(", ", newly.Select(c => int.Parse(c) + 1))} {(newly.Count == 1 ? "sees" : "see")} one of them.");
                        SiegeShutters.Alarm("camera");
                    }
                    Net.Broadcast();
                }
                TrackObjectives();
                if (!Defenders().Any()) { Defeat(); yield break; }
                yield return new WaitForSeconds(.5f);
            }
        }

        // Two of them come in quietly as the break ends, ahead of the wave: no charge, no warning, no banner till the rest
        // come. Only the alarm says so. (They came in during the break itself until a player's report: nobody comes inside
        // before the wave now, so they wait with the rest till then.)
        private int silentPending;
        private readonly List<BotOwner> slipping = new List<BotOwner>();

        private const float SlipAhead = 15f;

        private IEnumerator Silent(WaveSpec wave)
        {
            yield return new WaitForSeconds(Mathf.Min(8f, SiegeRules.BetweenWaves * .3f));
            if (finished) yield break;
            silentPending = 2;
            Plugin.Log.LogInfo("[siege] Two of them will slip in ahead of the wave.");
            for (int n = 0; n < 2; n++) { SpawnOne(Reinforcement(wave)); yield return new WaitForSeconds(1f); }
        }

        // The break's over: those slipping in go first, and the rest wait till they've had a head start, one of them's
        // down, someone's gone out to them or one of the rest is hit.
        private IEnumerator SlipIn()
        {
            var two = slipping.Where(b => b != null && !b.IsDead).ToList();
            slipping.Clear();
            if (two.Count == 0) yield break;
            Plugin.Log.LogInfo($"[siege] {two.Count} of them slipping in ahead of the wave.");
            foreach (var bot in two)
            {
                Waiting.Remove(bot);
                heldAt.Remove(bot);
                Tell(bot);
                StartCoroutine(RushIn(bot));
                yield return new WaitForSeconds(1f);
            }
            float until = Time.time + SlipAhead;
            while (Time.time < until && !finished && two.All(b => b != null && !b.IsDead) && HoldBroken() == null) yield return new WaitForSeconds(.25f);
        }

        // The toughest kind that's in the wave, short of a boss: Raiders for a boss who came alone.
        private static WildSpawnType Reinforcement(WaveSpec wave)
        {
            var rungs = wave.Parts.Where(p => p.Count > 0).Select(p => p.Rung).ToList();
            if (rungs.Count == 0) return WildSpawnType.pmcBot;
            return RoleOn(rungs.Max(), UnityEngine.Random.Range(0, 2));
        }

        private readonly HashSet<WildSpawnType> unarmed = new HashSet<WildSpawnType>(UnarmedAhead);

        /// <summary>Roles whose profiles came without weapons on the loading screen, with stand-ins loaded for them there.</summary>
        internal static readonly HashSet<WildSpawnType> UnarmedAhead = new HashSet<WildSpawnType>();

        internal static bool Armed(Profile profile)
        {
            var equipment = profile?.Inventory?.Equipment;
            if (equipment == null) return true;
            return equipment.GetSlot(EFT.InventoryLogic.EquipmentSlot.FirstPrimaryWeapon).ContainedItem != null
                || equipment.GetSlot(EFT.InventoryLogic.EquipmentSlot.SecondPrimaryWeapon).ContainedItem != null
                || equipment.GetSlot(EFT.InventoryLogic.EquipmentSlot.Holster).ContainedItem != null;
        }

        private WildSpawnType StandIn(WildSpawnType role) => StandIn(role, unarmed);

        // A Black Division role with no gear falls back to their assault troops, then Raiders and Rogues, then scavs.
        internal static WildSpawnType StandIn(WildSpawnType role, ICollection<WildSpawnType> unarmed)
        {
            var troops = (WildSpawnType)BlackDivisionRoles[0];
            // Only for Black Division's own (its roles are numbered together): a boss or a smuggler with no gear isn't one of theirs.
            bool theirs = (int)role >= 848420 && (int)role <= 848429;
            if (HaveBlackDivision() && theirs && role != troops && !unarmed.Contains(troops)) return troops;
            if (role == WildSpawnType.assault || (unarmed.Contains(WildSpawnType.pmcBot) && unarmed.Contains(WildSpawnType.exUsec))) return WildSpawnType.assault;
            return UnityEngine.Random.value < .5f && !unarmed.Contains(WildSpawnType.pmcBot) ? WildSpawnType.pmcBot : !unarmed.Contains(WildSpawnType.exUsec) ? WildSpawnType.exUsec : WildSpawnType.pmcBot;
        }

        private async void SpawnOne(WildSpawnType role)
        {
            for (int i = 0; i < 4 && unarmed.Contains(role); i++) role = StandIn(role);
            spawning++;
            try
            {
                var difficulty = DifficultyFor(role, SiegeState.Tier);
                BotCreationData data = null;
                for (int attempt = 0; attempt < 4 && !finished && (data == null || data.Count == 0); attempt++)
                {
                    // The server can come back empty-handed when asked for several at once: it's fine a moment later.
                    if (attempt > 0) await Task.Delay(700);
                    var ask = attempt < 2 ? role : WildSpawnType.assault;
                    data = await BotCreationData.Create(new GetProfileDataParams(EPlayerSide.Savage, ask, difficulty, 0f, new BotSpawnParams { Id_spawn = "hideoutsiege" }), spawner._botCreator, 1, spawner);
                    if ((data == null || data.Count == 0) && attempt == 1 && role != WildSpawnType.assault) Plugin.Log.LogWarning($"[siege] The server has no {role} bots: sending a scav instead.");
                }
                if (data == null || data.Count == 0) { Plugin.Log.LogError("[siege] Couldn't get a bot from the server."); return; }
                if (finished) return;
                foreach (var profile in data.Profiles) SiegeNvg.Equip(profile);
                if (bossHealth > 1f) foreach (var profile in data.Profiles) Toughen(profile, bossHealth);
                // Out of sight whenever there's somewhere hidden, mid-wave too: one who appeared on the stairs could be
                // seen (and shot) through the blown front door as he came, which looked like him spawning in front of you.
                var point = HiddenSpawn();
                arriving.Add(Time.time);
                // As the game used to work it out from the role: a boss is one, and nobody's made to join a group.
                bool boss = false;
                foreach (var profile in data.Profiles) boss |= profile.Info.Settings.Role.IsBoss();
                spawner.SpawnBotsInZoneOnPositions(new List<ISpawnPoint> { point.SpawnPoint }.ToIl2CppList(), SiegeMap.Zone, data, (System.Action<BotOwner>)OnSpawned, new BotSpawnBossAndGroupParams(boss, false));
            }
            catch (Exception e) { Plugin.Log.LogError("[siege] Spawning failed: " + e); }
            finally { spawning--; }
        }

        private readonly Dictionary<Vector3, SpawnPointMarker> hiddenMarkers = new Dictionary<Vector3, SpawnPointMarker>();
        private int hiddenNext;

        // Where a wave being staged appears: past the cultist room's gate, out of everyone's sight. They used to appear on
        // the stairs, which can be seen from inside once the front door's blown (or through a grille door), and a bot is
        // held still until he's moved to where he waits, so he could be shot as he appeared. The stairs if nowhere's hidden.
        private SpawnPointMarker HiddenSpawn()
        {
            var spots = SiegeEntries.GateHolding;
            for (int i = 0; i < spots.Count && SiegeMap.Zone != null; i++)
            {
                Vector3 p = spots[(hiddenNext + i) % spots.Count];
                if (SiegeMoves.Seen(p)) continue;
                // Not on top of anyone: those waiting at the gate stand on these same spots.
                if (attackers.Any(b => b != null && !b.IsDead && (b.Position - p).sqrMagnitude < 1f)) continue;
                hiddenNext = (hiddenNext + i + 1) % spots.Count;
                if (!hiddenMarkers.TryGetValue(p, out var marker) || marker == null)
                    hiddenMarkers[p] = marker = SiegeMap.Marker(SiegeMap.Zone, p, "siege_hidden_" + hiddenMarkers.Count);
                return marker;
            }
            return spawnPoints[0];
        }

        // Not straight away: the game is still in the middle of registering this bot when we find out.
        private static IEnumerator RemoveSoon(BotOwner bot)
        {
            yield return new WaitForSeconds(1.5f);
            try { if (bot != null && !bot.IsDead) bot.LeaveData.RemoveFromMap(); }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't remove an unarmed bot: " + e.Message); }
        }

        private static bool Armed(BotOwner bot) => Armed(bot.Profile);

        private void OnSpawned(BotOwner bot)
        {
            if (arriving.Count > 0) arriving.RemoveAt(0);
            // A bot with nothing to shoot never wakes up, and the wave would wait for it forever.
            // That happens when a bot mod's gear comes from another mod that isn't installed.
            var role = bot.Profile.Info.Settings.Role;
            if (!Armed(bot))
            {
                if (unarmed.Add(role)) Plugin.Log.LogWarning($"[siege] {role} bots came without weapons (is a gear mod they rely on missing?). Using stand-ins for them.");
                StartCoroutine(RemoveSoon(bot));
                SpawnOne(StandIn(role));
                return;
            }
            AddAttacker(bot);
            CheckCarrier(bot);
            BoarGuardsPatch.Spawned(bot, role);
            // Killed, not merely gone: a scout who got back, a thief away with your things, a prisoner taken and one lost
            // off the map are all taken off it too, and were counted as kills.
            bot.GetPlayer.OnPlayerDead += (victim, killer, damage, ___) =>
            {
                SiegeState.Kills++;
                SiegeTally.Killed(killer, victim, damage);
            };
            bot.GetPlayer.BeingHitAction += (damage, _, __) => SiegeTally.Hit(bot.GetPlayer, damage);
            Plugin.Log.LogInfo($"[siege] {bot.Profile.Info.Settings.Role} in at {bot.Position}. Alive: {attackers.Count}");
            if (role.ToString().StartsWith("boss", StringComparison.OrdinalIgnoreCase))
            {
                var whole = bot.GetPlayer.ActiveHealthController?.GetBodyPartHealth(EBodyPart.Common);
                if (whole != null) Plugin.Log.LogInfo($"[siege] {role}'s health: {whole.Value.Current:F0} of {whole.Value.Maximum:F0}.");
            }
            // The scout's held where he looks from by Scout() (told and sent in there if the wave's already begun).
            if (scoutPending)
            {
                scoutPending = false;
                scout = bot;
                return;
            }
            if (silentPending > 0)
            {
                silentPending--;
                // Held with the rest till the break's over, then first in (SlipIn): nobody comes inside before the wave.
                if (SiegeState.Phase == SiegePhase.Intermission) { Wait(bot, true); slipping.Add(bot); }
                else { Tell(bot); StartCoroutine(RushIn(bot)); }
                return;
            }
            if (staging)
            {
                Wait(bot);
                return;
            }
            Tell(bot);
            StartCoroutine(RushIn(bot));
        }

        // Held out of sight up the stairs. The first of the first wave is the one on the camera. Front: never the second way
        // (those slipping in ahead of a wave are let go on their own, and the second way's lot wait behind a wall till it's blown).
        private void Wait(BotOwner bot, bool front = false)
        {
            Waiting.Add(bot);
            Vector3 spot;
            if ((SiegeState.Phase == SiegePhase.None || SiegeState.Phase == SiegePhase.Cinematic) && toWalk.Count == 0)
            {
                toWalk.Add(bot);
                wayIn[bot] = Way.Stairs;
                spot = HoldingSpot(0);
            }
            // The second way, unless one of you has since come where you'd see him appear there: then with the rest.
            // Never the boss himself: he comes by the front door with whoever's with him, not on his own down a tunnel.
            else if (!front && secondStaged < secondQuota && secondSpots.Count > 0 && !bot.Profile.Info.Settings.Role.ToString().StartsWith("boss", StringComparison.OrdinalIgnoreCase)
                && !(second == Second.Emergency && SiegeMoves.Seen(secondSpots[secondStaged % secondSpots.Count])))
            {
                wayIn[bot] = Way.Second;
                spot = secondSpots[secondStaged++ % secondSpots.Count];
                Plugin.Log.LogInfo($"[siege] A {bot.Profile.Info.Settings.Role} waits to come the second way at {spot:F2}.");
            }
            else if (SiegeEntries.GateHolding.Count > 0)
            {
                wayIn[bot] = Way.Gate;
                spot = SiegeEntries.GateHolding[gateStaged++ % SiegeEntries.GateHolding.Count];
            }
            else
            {
                wayIn[bot] = Way.Stairs;
                // Up the stairs where none of you can see him from inside (through the blown front door, say), if there's one.
                // Once the camera's been, well back from the door (WaitBack).
                spot = waitBack ? WaitBackSpot(bot) : HoldingSpot(staged);
                for (int i = 1; i < 20 && SiegeMoves.Seen(spot); i++) spot = HoldingSpot(staged + i);
            }
            SiegeMoves.Put(bot, spot);
            // The one on the camera already faces down the stairs, so he sets off as it comes on rather than turning first.
            if (toWalk.Count > 0 && toWalk[0] == bot) Face(bot, StairSpot(AtTheDoorDistance) - spot);
            waitingAt[bot] = spot;
            staged++;
        }

        private readonly Dictionary<BotOwner, Vector3> waitingAt = new Dictionary<BotOwner, Vector3>();

        // After the camera: the one who set the charge, and anyone else not where he waits, goes back there. Nobody can see
        // the stairs or the cultist room from the bed.
        private void BackToWaiting()
        {
            waitBack = true;
            int backed = 0;
            foreach (var bot in Waiting.ToList())
            {
                if (bot == null || bot.IsDead || !waitingAt.TryGetValue(bot, out Vector3 spot)) continue;
                if (Breachers.Remove(bot))
                {
                    bot.Mover.Stop();
                    bot.GetPlayer.Move(Vector2.zero);
                }
                // The one who set the charge waited at the foot of the stairs, 4.6 m from the door, facing it with his laser
                // on, and stood there through the blast: everyone on the stairs waits well back from it now.
                if ((!wayIn.TryGetValue(bot, out Way way) || way == Way.Stairs) && OutFromDoor(spot) < WaitBackFrom)
                {
                    spot = waitingAt[bot] = WaitBackSpot(bot);
                    backed++;
                }
                if ((bot.Position - spot).sqrMagnitude < .6f * .6f) continue;
                Plugin.Log.LogInfo($"[siege] A {bot.Profile.Info.Settings.Role} was at {bot.Position:F1} after the camera, not where he waits: back to {spot:F1}.");
                SiegeMoves.Put(bot, spot);
            }
            GunBack(toWalk.FirstOrDefault());
            if (backed > 0) Plugin.Log.LogInfo($"[siege] {backed} waiting on the stairs moved back to {WaitBackFrom:F0} m or more from the door.");
        }

        // After the camera, everyone coming down the stairs waits at least this far up them from the door.
        private const float WaitBackFrom = 7f;
        private bool waitBack;

        private static float OutFromDoor(Vector3 p) => Vector3.Dot(p - SiegeBreach.Doorway, SiegeBreach.Outward);

        // The nearest place to wait that's far enough up the stairs and nobody else's; the farthest free one if none are.
        private Vector3 WaitBackSpot(BotOwner bot)
        {
            HoldingSpot(0);
            var taken = Waiting.Where(b => b != null && b != bot && waitingAt.ContainsKey(b)).Select(b => waitingAt[b]).ToList();
            var free = holding.Where(p => taken.All(t => (t - p).sqrMagnitude > HoldingApart * HoldingApart)).ToList();
            if (free.Count == 0) return holding[holding.Count - 1];
            var back = free.Where(p => OutFromDoor(p) >= WaitBackFrom).OrderBy(OutFromDoor).ToList();
            return back.Count > 0 ? back[0] : free.OrderByDescending(OutFromDoor).First();
        }

        // Their guns' lights and lasers off while they wait: a laser down the stairs gave one away through the door. The
        // game's own handling turns them on again once they're let go. While they wait nothing turns them on (WaitingLightsPatch):
        // SAIN turned one on, this turned it off half a second later, and so on, every switch a click and a fiddle with the gun.
        private void LightsOffWhileWaiting(BotOwner bot)
        {
            try
            {
                if (bot.GetPlayer != null) KeptDark[bot.GetPlayer.Id] = Time.time + 1.5f;
                if (!(bot.GetPlayer?.HandsController is Player.FirearmController hands) || hands.Item == null) return;
                var on = hands.Item.GetItemComponentsInChildren<EFT.InventoryLogic.LightComponent>().Where(l => l != null && l.IsActive).ToList();
                if (on.Count == 0) return;
                hands.SetLightsState(on.Select(l => new LightsState { Id = l.Item.Id, IsActive = false, LightMode = l.SelectedMode }).ToArray());
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] A waiting attacker's light didn't go off: " + e.Message); }
        }

        /// <summary>Attackers kept waiting (by player id), until when their gun lights stay off: renewed while they wait.</summary>
        internal static readonly Dictionary<int, float> KeptDark = new Dictionary<int, float>();

        internal static bool IsKeptDark(Player player) =>
            player != null && KeptDark.TryGetValue(player.Id, out float until) && Time.time < until;

        private float nextKeptCheck;

        // While the front door's shut, any of them inside it goes back to where he waits. So does anyone waiting to come the
        // second way who's got away from where he waits (one waiting in the tunnel turned up in the room beside it).
        private void KeepOutside(BotOwner walking = null)
        {
            foreach (var bot in Waiting)
            {
                if (bot == null || bot.IsDead || bot == walking || !waitingAt.TryGetValue(bot, out Vector3 spot)) continue;
                // Not the one walking down on the camera: he's seen with it.
                if (!(SiegeState.Phase == SiegePhase.Cinematic && toWalk.Contains(bot))) LightsOffWhileWaiting(bot);
                if (wayIn.TryGetValue(bot, out Way way) && way == Way.Second)
                {
                    if ((bot.Position - spot).sqrMagnitude > WanderedFrom * WanderedFrom && !Breachers.Contains(bot))
                    {
                        Plugin.Log.LogWarning($"[siege] A {bot.Profile.Info.Settings.Role} waiting to come the second way was at {bot.Position:F2}, not where he waits: back to {spot:F2}.");
                        SiegeMoves.Put(bot, spot);
                    }
                    continue;
                }
                // In the door itself counts as in: one left standing in its leaf showed through it from inside (a player's
                // report), and only a body past the middle of it was ever moved.
                float outFrom = Vector3.Dot(bot.Position - SiegeBreach.Doorway, SiegeBreach.Outward);
                // Up against it from outside (they wait 4 m or more up the stairs): the one who'd set the charge was found
                // walked back down into it in the break, his gun showing through it (a player's report). Back, and stopped.
                if (outFrom > KeptOutPast && outFrom < AgainstTheDoor && Flat(bot.Position - SiegeBreach.Doorway).sqrMagnitude < 3f * 3f)
                {
                    Plugin.Log.LogWarning($"[siege] A {bot.Profile.Info.Settings.Role} waiting to come in was up against the front door at {bot.Position:F1} ({outFrom:F2} m out): back to {spot:F1}. {WhatMovesHim(bot)}");
                    Hold(bot, spot);
                    continue;
                }
                if (outFrom > KeptOutPast)
                {
                    // Walked off from where he waits at all (his thinking's stopped, yet the one who'd set the charge walked
                    // back down to the door every few seconds, 2026-12-13): back, and his legs stopped, before he gets far.
                    if (!Breachers.Contains(bot) && (bot.Position - spot).sqrMagnitude > WanderedFrom * WanderedFrom
                        && !(SiegeState.Phase == SiegePhase.Cinematic && toWalk.Contains(bot)))
                    {
                        wandered.TryGetValue(bot, out int times);
                        wandered[bot] = ++times;
                        if (times == 1 || times % 20 == 0)
                            Plugin.Log.LogWarning($"[siege] A {bot.Profile.Info.Settings.Role} waiting on the stairs walked off to {bot.Position:F1} ({times} times): back to {spot:F1}. {WhatMovesHim(bot)}");
                        Hold(bot, spot);
                    }
                    continue;
                }
                Plugin.Log.LogWarning($"[siege] A {bot.Profile.Info.Settings.Role} waiting to come in was inside the front door at {bot.Position:F1}: back to {spot:F1}.");
                SiegeMoves.Put(bot, spot);
            }
        }

        private readonly Dictionary<BotOwner, int> wandered = new Dictionary<BotOwner, int>();

        // Put back and stopped: no walk asked of his legs, no route left to follow.
        private static void Hold(BotOwner bot, Vector3 spot)
        {
            SiegeMoves.Put(bot, spot);
            try
            {
                bot.Mover?.Stop();
                var player = bot.GetPlayer;
                if (player == null) return;
                player.Move(Vector2.zero);
                player.EnableSprint(false);
                player.CharacterController?.SetSteerDirection(Vector3.zero);
            }
            catch (Exception) { }
        }

        // For the log: what state his body's in and what's asking it to move, to find who walks a held attacker about.
        private static string WhatMovesHim(BotOwner bot)
        {
            try
            {
                var player = bot.GetPlayer;
                var layer = bot.Brain?.BaseBrain?.CurLayerInfo;
                return $"State {player.CurrentStateName}, moving {player.MovementContext?.MovementDirection}, sprinting {player.Physical?.Sprinting}, layer {layer}, hands {player.HandsController?.GetType().Name}.";
            }
            catch (Exception e) { return "(couldn't tell what moves him: " + e.Message + ")"; }
        }

        private const float KeptOutPast = .3f, AgainstTheDoor = 2f;

        // On the camera too, everyone but the one with the charge: one went through the door as it went on (a player's report).
        private IEnumerator KeepOutsideOnCamera()
        {
            while (!finished && SiegeState.Phase == SiegePhase.Cinematic)
            {
                try { KeepOutside(toWalk.FirstOrDefault()); }
                catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't keep them outside on the camera: " + e.Message); }
                yield return new WaitForSeconds(.5f);
            }
        }

        // A wave only ends when everyone in it is dead, so nobody can be left standing around. Still on the stairs and going
        // nowhere gets you moved inside the door. Already inside gets you sent after the nearest defender.
        private void CheckStuck()
        {
            var defenders = Defenders().ToList();
            if (defenders.Count == 0) return;
            // The walls the bots see by too: with the movement layers alone, a wall not on them (Hideout Extensions' rooms
            // may have some) let an attacker behind it count as in sight of you, and it was never moved on.
            int mask = EFTHardSettings.Instance.MOVEMENT_MASK | LayersMaskController.HighPolyWithTerrainMask;
            // One a check is moved to the door, so a queue on the stairs comes in one after another, not in a heap.
            bool movedToDoor = false;
            foreach (var bot in attackers)
            {
                if (bot == null || bot.IsDead || Breachers.Contains(bot)) continue;
                Vector3 now = bot.Position;
                if (!lastMoved.TryGetValue(bot, out var seen) || (now - seen.Where).sqrMagnitude > 1f)
                {
                    lastMoved[bot] = (now, Time.time);
                    continue;
                }
                if (Time.time - seen.When < StuckSeconds) continue;
                lastMoved[bot] = (now, Time.time);
                if (defenders.Any(d => !Physics.Linecast(now + Vector3.up * 1.4f, d.Position + Vector3.up * 1.4f, mask, QueryTriggerInteraction.Ignore))) continue;
                bool outside = Vector3.Dot(now - SiegeBreach.Doorway, SiegeBreach.Outward) > .5f;
                // Just outside the front door, not past it: he still comes in through it, where you can see him do it.
                if (outside && Vector3.Dot(now - SiegeBreach.Doorway, SiegeBreach.Outward) > 3.5f)
                {
                    if (!movedToDoor && ByTheDoor(bot, out Vector3 step) && SiegeMoves.Unseen(bot, step, "stuck on the stairs")) movedToDoor = true;
                    // Not this time (one's just gone, or there's no room by the door): he's next, in a second, not another 8.
                    else lastMoved[bot] = seen;
                }
                else if (outside) continue;
                else
                {
                    Player closest = defenders.OrderBy(d => (d.Position - now).sqrMagnitude).First();
                    if (!SiegePush.Active) bot.GoToPoint(closest.Position, false, -1f, false, false);
                    bool cut = CutOff(now, closest);
                    // Nowhere it can walk from here leads to you. Not when it's a door you've shut that's in the way (nor your
                    // defences, WalledOff): that's blown (CheckDoors), never walked round. Moved round it, an attacker was put on
                    // your side of the door you'd just shut.
                    if (SiegePush.Active && cut && !WalledOff(now, closest) && !DoorInTheWay(now, closest))
                    {
                        // Nor when he can walk up to one side of anything of yours (a shutter down, sandbags, steel, a shut door):
                        // he's shut out, and that gets blown or shot down. He used to be put on the nearest floor that joined up
                        // with you, which is right across whatever cuts him off: one went through the wall beside a shutter still
                        // down, and killed the one behind it before it was blown.
                        string shutOut = ShutOutBy(now, stuckPath);
                        if (shutOut != null) NoteShutOut(bot, now, shutOut);
                        // Only stood on a scrap of floor that joins up with nothing: onto the floor beside it, this side of any wall.
                        else if (OntoTheFloor(now, closest, defenders, mask, out Vector3 spot) && !Occupied(spot, bot))
                            SiegeMoves.Unseen(bot, spot, $"going nowhere (no way to you at {closest.Position:F1})");
                    }
                    // A way through on the floor's map, and still going nowhere: jammed (in a doorway of Hideout Extensions', on the
                    // way in from the tunnel: one stood a minute and a half in the far room's doorway, 2026-12-13).
                    else if (!cut && !Waiting.Contains(bot)) Unjam(bot, now, closest.Position);
                }
            }
        }

        private readonly Dictionary<BotOwner, int> jams = new Dictionary<BotOwner, int>();

        /// <summary>
        /// Jammed with a way through on the map: a shut door right there that the map didn't count (blown, as CheckDoors would),
        /// otherwise a step on along his way to you, where nothing solid's between. Said with what's about, so the next one
        /// can be told apart.
        /// </summary>
        private void Unjam(BotOwner bot, Vector3 now, Vector3 target)
        {
            if (!NavMesh.SamplePosition(now, out var here, 1.5f, NavMesh.AllAreas) || !NavMesh.SamplePosition(target, out var there, 1.5f, NavMesh.AllAreas)) return;
            if (!NavMesh.CalculatePath(here.position, there.position, NavMesh.AllAreas, stuckPath) || stuckPath.corners.Length < 2) return;
            jams.TryGetValue(bot, out int times);
            jams[bot] = ++times;
            string role = bot.Profile?.Info?.Settings?.Role.ToString();
            string layer;
            try { layer = bot.Brain?.ActiveLayerName() ?? "none"; } catch (Exception) { layer = "?"; }
            // The nearest door of the hideout's, shut or not.
            EFT.Interactive.Door near = null;
            Vector3 nearCentre = default;
            float nearest = 3f * 3f;
            foreach (var (door, centre) in SiegeBreach.InnerDoors())
            {
                float d = Flat(centre - now).sqrMagnitude;
                if (d < nearest && Mathf.Abs(centre.y - now.y) < 2.5f) { nearest = d; near = door; nearCentre = centre; }
            }
            string about = near == null ? "no door within 3 m" : $"{near.transform.parent?.name ?? near.name} {near.DoorState} {Mathf.Sqrt(nearest):F1} m off";
            if (near != null && SiegeBreach.IsShut(near) && !breachInProgress && Time.time >= nextBreach)
            {
                Plugin.Log.LogInfo($"[siege] A {role} jammed at {now:F1} against {about}, which the map let him walk through: sending him to breach it.");
                var hammer = Hammer(attackers.Where(b => b != null && !b.IsDead && !Waiting.Contains(b) && !Breachers.Contains(b)).ToList(), nearCentre);
                if (hammer != null) { StartCoroutine(HammerDown(null, near, nearCentre, now, hammer)); return; }
                if (!HaveCharge) { StartCoroutine(ShootDown(null, near, nearCentre, now, bot)); return; }
                StartCoroutine(BreachInnerDoor(near, nearCentre, bot, now));
                return;
            }
            var corners = stuckPath.corners;
            int next = 1;
            while (next < corners.Length - 1 && Flat(corners[next] - now).sqrMagnitude < .3f * .3f) next++;
            Vector3 step = Vector3.MoveTowards(now, corners[next], 1.2f);
            step.y = corners[next].y + (now.y - here.position.y);
            bool moved = !Occupied(step, bot) && SiegeMoves.Step(bot, step, $"jammed, {about}");
            if (times % 3 == 1)
                Plugin.Log.LogInfo($"[siege] A {role} jammed at {now:F1} on his way to you ({about}, layer {layer}): {(moved ? $"walked on a step to {step:F1}" : "couldn't be stepped on")} ({times} so far).");
        }

        // Floor just outside the front door with nobody on it: straight out first, then to either side and further out. Every
        // one stuck on the stairs was put on the one spot, and two in one place shove each other apart, one through the wall.
        private bool ByTheDoor(BotOwner bot, out Vector3 spot)
        {
            Vector3 across = Vector3.Cross(Vector3.up, SiegeBreach.Outward).normalized;
            foreach (float outward in new[] { 2f, 3f })
                foreach (float side in new[] { 0f, -.9f, .9f })
                {
                    Vector3 at = SiegeBreach.Doorway + SiegeBreach.Outward * outward + across * side;
                    if (!NavMesh.SamplePosition(at, out var hit, side == 0f && outward == 2f ? 1.5f : .6f, NavMesh.AllAreas)) continue;
                    if (Vector3.Dot(hit.position - SiegeBreach.Doorway, SiegeBreach.Outward) < 1f || Occupied(hit.position, bot)) continue;
                    spot = hit.position;
                    return true;
                }
            spot = default;
            return false;
        }

        // Someone already stands there (an attacker, or one of you).
        private bool Occupied(Vector3 spot, BotOwner except)
        {
            const float Apart = .9f;
            foreach (var other in attackers)
                if (other != null && other != except && !other.IsDead && other.GetPlayer != null && (other.Position - spot).sqrMagnitude < Apart * Apart) return true;
            foreach (var defender in Defenders())
                if (defender != null && (defender.Position - spot).sqrMagnitude < Apart * Apart) return true;
            return false;
        }

        // A wave only ends when everyone in it is dead, so one that's gone off the map leaves it unwinnable. Reshala's guards
        // went through the floor during the assault (the floor past the cultist gate doesn't hold everywhere) and fell for
        // good. Well under the lowest floor anyone walks on, or off the floor's mesh with nowhere to stand for a few seconds:
        // put back where he last stood (where he waits, if he's waiting), or on the nearest floor; one that can't be, or keeps
        // going, is taken off the map so the wave can still be won. The host's count goes out to everyone as usual.
        private const float UnderTheFloor = 2.5f, OffTheMapFor = 3f, OnTheMapCheckEvery = .5f, StoodWithin = .6f;
        private const int MostPutBacks = 3;
        private readonly Dictionary<BotOwner, Vector3> lastStood = new Dictionary<BotOwner, Vector3>();
        private readonly Dictionary<BotOwner, float> offMapSince = new Dictionary<BotOwner, float>();
        private readonly Dictionary<BotOwner, int> putBack = new Dictionary<BotOwner, int>();
        private float lowestFloor = float.NaN, nextOnMapCheck;

        private void KeepOnTheMap()
        {
            if (Time.time < nextOnMapCheck || SiegeMap.Walkable.Count == 0) return;
            nextOnMapCheck = Time.time + OnTheMapCheckEvery;
            if (float.IsNaN(lowestFloor)) lowestFloor = SiegeMap.Walkable.Min(p => p.y);
            List<BotOwner> lost = null;
            foreach (var bot in attackers)
            {
                if (bot == null || bot.IsDead || bot.GetPlayer == null) continue;
                Vector3 at = bot.Position;
                bool under = at.y < lowestFloor - UnderTheFloor;
                if (!under && NavMesh.SamplePosition(at, out var floor, 2f, NavMesh.AllAreas))
                {
                    offMapSince.Remove(bot);
                    Vector3 off = floor.position - at;
                    if (off.x * off.x + off.z * off.z < StoodWithin * StoodWithin && Mathf.Abs(off.y) < 1f) lastStood[bot] = floor.position;
                    continue;
                }
                if (!under)
                {
                    if (!offMapSince.TryGetValue(bot, out float since)) { offMapSince[bot] = Time.time; continue; }
                    if (Time.time - since < OffTheMapFor) continue;
                }
                offMapSince.Remove(bot);
                putBack.TryGetValue(bot, out int times);
                putBack[bot] = ++times;
                string role = bot.Profile?.Info?.Settings?.Role.ToString();
                if (times <= MostPutBacks && BackOnTheFloor(bot, at, out Vector3 spot))
                {
                    SiegeMoves.Put(bot, spot + Vector3.up * .05f);
                    Plugin.Log.LogWarning($"[siege] A {role} was {(under ? "under the floor" : "off the floor")} at {at:F1}: put back at {spot:F1} ({times} so far).");
                    continue;
                }
                Plugin.Log.LogWarning($"[siege] A {role} at {at:F1} went off the map and couldn't be kept on it: taken off it, so the wave can end.");
                (lost ?? (lost = new List<BotOwner>())).Add(bot);
            }
            if (lost == null) return;
            foreach (var bot in lost)
            {
                DropAttacker(bot);
                Waiting.Remove(bot);
                Breachers.Remove(bot);
                SiegePush.Release(bot);
                try { bot.LeaveData.RemoveFromMap(); }
                catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't take one off the map: " + e.Message); }
            }
        }

        // Where he waits if he's waiting, then where he last stood, then the nearest floor that was walked.
        private bool BackOnTheFloor(BotOwner bot, Vector3 at, out Vector3 spot)
        {
            if (Waiting.Contains(bot) && waitingAt.TryGetValue(bot, out spot)) return true;
            if (lastStood.TryGetValue(bot, out spot)) return true;
            spot = default;
            float best = float.MaxValue;
            foreach (var cell in SiegeMap.Walkable)
            {
                float dx = cell.x - at.x, dz = cell.z - at.z, d = dx * dx + dz * dz;
                if (d < best) { best = d; spot = cell; }
            }
            if (best == float.MaxValue || !NavMesh.SamplePosition(spot, out var floor, 1f, NavMesh.AllAreas)) return false;
            spot = floor.position;
            return true;
        }

        // Cut off by your sandbags or steel: they're blown (CheckDefences), never got round by moving someone past them.
        private static bool WalledOff(Vector3 from, Player defender)
        {
            if (SiegeDecor.Standing().Count == 0) return false;
            if (!NavMesh.SamplePosition(from, out var here, 1.5f, NavMesh.AllAreas) || !NavMesh.SamplePosition(defender.Position, out var there, 1.5f, NavMesh.AllAreas)) return false;
            var path = new NavMeshPath();
            return NavMesh.CalculatePath(here.position, there.position, NavMesh.AllAreas, path) && path.corners.Length > 0 && SiegeDecor.Stopping(path.corners[path.corners.Length - 1]) != null;
        }

        // A door that's been shut between here and them (the one CheckDoors would send someone to blow).
        private bool DoorInTheWay(Vector3 from, Player defender)
        {
            var shut = SiegeBreach.InnerDoors().Where(d => SiegeBreach.IsShut(d.Door)).ToList();
            if (shut.Count == 0 || !NavMesh.SamplePosition(defender.Position, out var there, 1.5f, NavMesh.AllAreas)) return false;
            var path = new NavMeshPath();
            if (!NavMesh.CalculatePath(from, there.position, NavMesh.AllAreas, path) || path.corners.Length == 0) return false;
            return DoorTowards(from, there.position, shut, path) != null;
        }

        // No walk from here gets to them: only then is it worth moving. Holding still with a way through is its own AI's call.
        private static bool CutOff(Vector3 from, Player defender)
        {
            if (!NavMesh.SamplePosition(from, out var here, 1.5f, NavMesh.AllAreas) || !NavMesh.SamplePosition(defender.Position, out var there, 1.5f, NavMesh.AllAreas)) return true;
            var path = new NavMeshPath();
            return !NavMesh.CalculatePath(here.position, there.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete;
        }

        private readonly NavMeshPath stuckPath = new NavMeshPath();
        private const float ShutOutReach = 40f, FloorBesideReach = 4f;
        private float nextShutOutNote;

        /// <summary>
        /// What of yours shuts this place out, if anything: a shutter that's down, your sandbags or steel, a door you've shut,
        /// that it can walk up to on one side and not the other. Said as the log says it; null when nothing does.
        /// </summary>
        internal string ShutOutBy(Vector3 from, NavMeshPath path)
        {
            if (!NavMesh.SamplePosition(from, out var here, 1.5f, NavMesh.AllAreas)) return null;
            Vector3 start = here.position;
            foreach (var wall in SiegeDecor.Standing())
            {
                if (wall == null || Flat(wall.position - start).magnitude > ShutOutReach) continue;
                Vector3 across = Flat(wall.forward).normalized;
                if (across == Vector3.zero) continue;
                Vector3 a = OnTheFloor(wall.position + across * 1.1f, wall.position.y + 1.1f), b = OnTheFloor(wall.position - across * 1.1f, wall.position.y + 1.1f);
                if (Walk(start, a, path, out _) != Walk(start, b, path, out _)) return $"your {SiegeDecor.Kind(wall)} at {wall.position:F1}";
            }
            foreach (var (door, centre) in SiegeBreach.InnerDoors())
            {
                if (!SiegeBreach.IsShut(door) || Flat(centre - start).magnitude > ShutOutReach) continue;
                if (Sides(start, door, centre, path, out _, out _, out _, out _, out _)) return $"the door you've shut at {centre:F1}";
            }
            return null;
        }

        private void NoteShutOut(BotOwner bot, Vector3 at, string by)
        {
            if (Time.time < nextShutOutNote) return;
            nextShutOutNote = Time.time + 15f;
            Plugin.Log.LogInfo($"[siege] A {bot.Profile?.Info?.Settings?.Role} at {at:F1} is going nowhere, shut out by {by}: left to blow it or shoot it down, not moved past it.");
        }

        // Stood on a scrap of floor that joins up with nothing (squeezed in behind a station, say): the nearest walked floor
        // beside it with nothing solid between, that does join up, with you or with something of yours he'll then go for.
        // Out of everyone's sight. Never the far side of a wall: that's how one got past a shutter that was still down.
        private bool OntoTheFloor(Vector3 from, Player defender, List<Player> defenders, int mask, out Vector3 spot)
        {
            spot = default;
            bool toYou = NavMesh.SamplePosition(defender.Position, out var there, 1.5f, NavMesh.AllAreas);
            int tried = 0;
            foreach (var cell in SiegeMap.Walkable
                         .Where(c => { float d = Flat(c - from).sqrMagnitude; return d > .5f * .5f && d < FloorBesideReach * FloorBesideReach && Mathf.Abs(c.y - from.y) < .8f; })
                         .OrderBy(c => (c - from).sqrMagnitude))
            {
                if (tried >= 12) break;
                if (!SiegeMoves.Clear(from, cell) || !NavMesh.SamplePosition(cell, out var on, .3f, NavMesh.AllAreas)) continue;
                tried++;
                if (defenders.Any(d => !Physics.Linecast(on.position + Vector3.up * 1.4f, d.Position + Vector3.up * 1.4f, mask, QueryTriggerInteraction.Ignore))) continue;
                bool joins = toYou && NavMesh.CalculatePath(on.position, there.position, NavMesh.AllAreas, stuckPath) && stuckPath.status == NavMeshPathStatus.PathComplete;
                if (!joins && ShutOutBy(on.position, stuckPath) == null) continue;
                spot = on.position;
                return true;
            }
            return false;
        }

        // Someone's shut a door, and it's why an attacker can't get to them. One goes and blows it.
        private void CheckDoors()
        {
            SiegeBreach.UpdateDoorBlocks();
            if (breachInProgress || Time.time < nextBreach) return;
            var defenders = Defenders().ToList();
            if (defenders.Count == 0) return;
            var path = new NavMeshPath();
            var alive = attackers.Where(b => b != null && !b.IsDead && !Waiting.Contains(b) && !Breachers.Contains(b)).ToList();
            var shut = SiegeBreach.InnerDoors().Where(d => SiegeBreach.IsShut(d.Door)).ToList();
            if (shut.Count == 0) return;
            int looked = 0;
            // Those nearest one of you first, and only a couple a check: each costs a few paths worked out.
            foreach (var bot in alive.OrderBy(b => defenders.Min(d => (d.Position - b.Position).sqrMagnitude)))
            {
                if (looked >= 2) break;
                Player closest = defenders.OrderBy(d => (d.Position - bot.Position).sqrMagnitude).First();
                if (!NavMesh.SamplePosition(closest.Position, out var target, 1.5f, NavMesh.AllAreas)) continue;
                if (!NavMesh.CalculatePath(bot.Position, target.position, NavMesh.AllAreas, path) || path.status == NavMeshPathStatus.PathComplete || path.corners.Length == 0) continue;
                looked++;
                // Stopped by a shutter or a defence, not a door: that's the defence check's (CheckDefences). Left here, the
                // nearest shut door anywhere was blown instead, and the shutter in their way never gone for.
                Vector3 stop = path.corners[path.corners.Length - 1];
                if (!shut.Any(d => (d.Centre - stop).sqrMagnitude < 3f * 3f) && SiegeDecor.Stopping(stop) is Transform blocking)
                {
                    Vector3 toYou = Flat(closest.Position - stop), toIt = Flat(blocking.position - stop);
                    if (Vector3.Dot(toYou, toIt) > 0f && toIt.magnitude <= toYou.magnitude + .5f) continue;
                }
                var door = DoorTowards(bot.Position, target.position, shut, path);
                if (door == null)
                {
                    if (Time.time >= nextNoDoorNote)
                    {
                        nextNoDoorNote = Time.time + 20f;
                        Plugin.Log.LogInfo($"[siege] No way through to you from {bot.Position:F1}: " + string.Join("; ", shut.Select(d => DoorNote(bot.Position, target.position, d.Door, d.Centre, path))));
                    }
                    continue;
                }
                var (way, centre, side) = door.Value;
                // Tagilla, if he's about: his hammer, not a charge.
                var hammer = Hammer(alive, centre);
                if (hammer != null) { StartCoroutine(HammerDown(null, way, centre, side, hammer)); return; }
                var breacher = alive.Where(b => !SiegePush.Sees(b)).OrderBy(b => (b.Position - centre).sqrMagnitude).FirstOrDefault();
                if (breacher == null) return;
                // Out of charges: shot down instead.
                if (!HaveCharge) { StartCoroutine(ShootDown(null, way, centre, side, breacher)); return; }
                Plugin.Log.LogInfo($"[siege] {way.transform.parent?.name ?? way.name} is in the way: sending someone to breach it.");
                if (HideoutCopy.Unlocked(SiegeUnlocks.Detection)) SiegeMarkers.Breach(centre, Loc.K("marker.headingForDoor"));
                StartCoroutine(BreachInnerDoor(way, centre, breacher, side));
                return;
            }
        }

        private readonly Dictionary<EFT.Interactive.Door, Vector3> throughDoor = new Dictionary<EFT.Interactive.Door, Vector3>();
        private float nextNoDoorNote;

        private string DoorNote(Vector3 from, Vector3 target, EFT.Interactive.Door door, Vector3 centre, NavMeshPath path)
        {
            bool one = Sides(from, door, centre, path, out Vector3 a, out Vector3 b, out bool toA, out _, out _);
            return $"{door.name} at {centre:F1} {(one ? toA ? "near" : "far" : "neither/both")} {Flat(a - target).magnitude:F0}/{Flat(b - target).magnitude:F0}";
        }

        // The two sides of a door, and whether exactly one of them can be walked to from here. Across the door's thinnest way
        // first, then the other: the way through isn't always the thinnest way across a door's parts.
        private bool Sides(Vector3 from, EFT.Interactive.Door door, Vector3 centre, NavMeshPath path, out Vector3 a, out Vector3 b, out bool toA, out float viaA, out float viaB)
        {
            if (!throughDoor.TryGetValue(door, out Vector3 through)) throughDoor[door] = through = SiegeBreach.Across(door);
            a = b = centre;
            toA = false;
            viaA = viaB = 0f;
            foreach (var way in new[] { through, Vector3.Cross(Vector3.up, through) })
            {
                a = OnTheFloor(centre + way * 1.1f, centre.y);
                b = OnTheFloor(centre - way * 1.1f, centre.y);
                toA = Walk(from, a, path, out viaA);
                bool toB = Walk(from, b, path, out viaB);
                if (toA == toB) continue;
                if (way != through) throughDoor[door] = way;
                return true;
            }
            return false;
        }

        // Which shut door leads toward them. The walk to them stops wherever's nearest them in a straight line, which can be
        // the far wall of a room from its door; so of the shut doors this bot can walk up to (and not round), the one whose
        // other side is nearest them, and nearer than the bot is: the hideout's rooms open off one another, so that's the way.
        private (EFT.Interactive.Door, Vector3, Vector3)? DoorTowards(Vector3 from, Vector3 target, List<(EFT.Interactive.Door Door, Vector3 Centre)> shut, NavMeshPath path)
        {
            float here = Flat(from - target).magnitude;
            (EFT.Interactive.Door, Vector3, Vector3)? best = null, anyway = null;
            float bestScore = float.MaxValue, anywayScore = float.MaxValue;
            foreach (var (door, centre) in shut)
            {
                if (!Sides(from, door, centre, path, out Vector3 a, out Vector3 b, out bool toA, out float viaA, out float viaB)) continue;
                Vector3 far = toA ? b : a;
                float beyond = Flat(far - target).magnitude;
                float score = (toA ? viaA : viaB) + beyond;
                if (score < anywayScore) { anywayScore = score; anyway = (door, centre, toA ? a : b); }
                if (beyond >= here) continue;
                if (score < bestScore) { bestScore = score; best = (door, centre, toA ? a : b); }
            }
            return best ?? anyway;
        }

        private static Vector3 OnTheFloor(Vector3 p, float doorMiddle)
        {
            if (Physics.Raycast(new Vector3(p.x, doorMiddle + .3f, p.z), Vector3.down, out var hit, 2.5f, EFTHardSettings.Instance.MOVEMENT_MASK, QueryTriggerInteraction.Ignore))
                return hit.point;
            return new Vector3(p.x, doorMiddle - 1.1f, p.z);
        }

        private static bool Walk(Vector3 from, Vector3 to, NavMeshPath path, out float length)
        {
            length = 0f;
            // Floor right there, not somewhere the far side of a wall it found by looking further.
            if (!NavMesh.SamplePosition(to, out var hit, .8f, NavMesh.AllAreas) || Flat(hit.position - to).sqrMagnitude > .8f * .8f) return false;
            if (!NavMesh.CalculatePath(from, hit.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) return false;
            for (int i = 1; i < path.corners.Length; i++) length += Vector3.Distance(path.corners[i - 1], path.corners[i]);
            return true;
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        // Your sandbags and steel walled them off from you: no route gets past them, and it stops at one. One goes and blows it.
        private void CheckDefences()
        {
            if (breachInProgress || Time.time < nextBreach) return;
            var standing = SiegeDecor.Standing();
            if (standing.Count == 0) return;
            var defenders = Defenders().ToList();
            if (defenders.Count == 0) return;
            var path = new NavMeshPath();
            var alive = attackers.Where(b => b != null && !b.IsDead && !Waiting.Contains(b) && !Breachers.Contains(b)).ToList();
            int looked = 0;
            foreach (var bot in alive.OrderBy(b => defenders.Min(d => (d.Position - b.Position).sqrMagnitude)))
            {
                if (looked >= 2) break;
                Player closest = defenders.OrderBy(d => (d.Position - bot.Position).sqrMagnitude).First();
                if (!NavMesh.SamplePosition(closest.Position, out var target, 1.5f, NavMesh.AllAreas) || !NavMesh.SamplePosition(bot.Position, out var from, 1.5f, NavMesh.AllAreas)) continue;
                if (!NavMesh.CalculatePath(from.position, target.position, NavMesh.AllAreas, path) || path.status == NavMeshPathStatus.PathComplete || path.corners.Length == 0) continue;
                looked++;
                Vector3 end = path.corners[path.corners.Length - 1];
                // A shut door there is the door check's job.
                if (SiegeBreach.InnerDoors().Any(d => SiegeBreach.IsShut(d.Door) && (d.Centre - end).sqrMagnitude < 3f * 3f)) continue;
                var wall = SiegeDecor.Stopping(end);
                if (wall != null)
                {
                    // It's between where they're stopped and you, or it isn't what's stopping them.
                    Vector3 toYou = Flat(closest.Position - end), toWall = Flat(wall.position - end);
                    if (Vector3.Dot(toYou, toWall) <= 0f || toWall.magnitude > toYou.magnitude + .5f) wall = null;
                }
                // The walk stops wherever's nearest you in a straight line, often the far side of a wall from what's really
                // in the way: a shutter still down in a doorway whose door they've blown or shot through. Then, as for doors,
                // the one they can walk up to on one side only, whose other side is toward you.
                if (wall == null)
                {
                    if (Time.time < nextDefenceSearch) continue;
                    nextDefenceSearch = Time.time + 4f;
                    Vector3 stopped = end;
                    var found = DefenceTowards(from.position, target.position, standing, path);
                    if (found == null) continue;
                    (wall, end) = found.Value;
                    Plugin.Log.LogInfo($"[siege] Your {SiegeDecor.Kind(wall)} at {wall.position:F1} is in the way from {bot.Position:F1}, though the walk stops at {stopped:F1}.");
                }
                // The rest who can't get to you gather in front of it, a few metres back: not on the spot whoever's sent to blow
                // it has to stand.
                SiegePush.ShutOut(BackFrom(end, end - wall.position));
                // One who isn't busy with one of you: anyone in sight of you fights you instead.
                var hammer = Hammer(alive, wall.position);
                if (hammer != null) { StartCoroutine(HammerDown(wall, null, wall.position, end, hammer)); return; }
                var breacher = alive.Where(b => !SiegePush.Sees(b)).OrderBy(b => (b.Position - wall.position).sqrMagnitude).FirstOrDefault();
                if (breacher == null) return;
                // Out of charges: shot down instead.
                if (!HaveCharge) { StartCoroutine(ShootDown(wall, null, wall.position, end, breacher)); return; }
                Plugin.Log.LogInfo($"[siege] Your {SiegeDecor.Kind(wall)} at {wall.position:F1} has them shut out: sending someone to blow it.");
                if (HideoutCopy.Unlocked(SiegeUnlocks.Detection)) SiegeMarkers.Breach(wall.position, Loc.K("marker.headingForYour", Loc.K(SiegeDecor.KindKey(wall))));
                StartCoroutine(BreachDefence(wall, breacher, end));
                return;
            }
        }

        private float nextDefenceSearch;

        // Which of your standing defences leads toward them, as DoorTowards does it for doors: of those this bot can walk up to
        // on one side only (across its face), the one whose other side is nearest them, and nearer than the bot is. Returns it
        // and the side it's come at from. Only those within reach of the two of them: each costs two walks worked out.
        private (Transform, Vector3)? DefenceTowards(Vector3 from, Vector3 target, List<Transform> standing, NavMeshPath path)
        {
            float here = Flat(from - target).magnitude;
            (Transform, Vector3)? best = null, anyway = null;
            float bestScore = float.MaxValue, anywayScore = float.MaxValue;
            foreach (var wall in standing)
            {
                if (wall == null || Flat(wall.position - target).magnitude > here + 15f || Flat(wall.position - from).magnitude > 60f) continue;
                Vector3 across = Flat(wall.forward).normalized;
                if (across == Vector3.zero) continue;
                Vector3 a = OnTheFloor(wall.position + across * 1.1f, wall.position.y + 1.1f), b = OnTheFloor(wall.position - across * 1.1f, wall.position.y + 1.1f);
                bool toA = Walk(from, a, path, out float viaA), toB = Walk(from, b, path, out float viaB);
                if (toA == toB) continue;
                Vector3 near = toA ? a : b, far = toA ? b : a;
                float beyond = Flat(far - target).magnitude;
                float score = (toA ? viaA : viaB) + beyond;
                if (score < anywayScore) { anywayScore = score; anyway = (wall, near); }
                if (beyond >= here) continue;
                if (score < bestScore) { bestScore = score; best = (wall, near); }
            }
            return best ?? anyway;
        }

        // As a door: walks up to it on the side it's coming from, sets the charge, walks back, and it blows.
        private IEnumerator BreachDefence(Transform wall, BotOwner bot, Vector3 side)
        {
            breachInProgress = true;
            Breachers.Add(bot);
            var takingUp = StartCoroutine(TakeUpTheCharge(bot));
            var (stand, at, way) = SiegeDecor.ChargeOn(wall, side);
            past = wall;
            pastWay = way;
            stand = NavMesh.SamplePosition(stand, out var hit, 1.5f, NavMesh.AllAreas) ? hit.position : bot.Position;
            SiegePush.Order(bot, stand);
            // The rest gather back from it, not on the spot he has to stand on.
            SiegePush.Rally = BackFrom(stand, way);
            float giveUp = Time.time + WalkSeconds(bot, stand), nextOrder = 0f;
            var walk = new Approach(bot, stand);
            while (Time.time < giveUp && bot != null && !bot.IsDead && wall != null && wall.gameObject.activeInHierarchy && (bot.Position - stand).sqrMagnitude > .3f * .3f)
            {
                if (SawYouPast(bot)) { StopCoroutine(takingUp); JobOff(bot); yield break; }
                // Stopped short of it and getting no nearer (an open door's leaf, or one of them, in the way): near enough, on
                // its side, he sets it from there.
                if (walk.Stalled())
                {
                    if (NearEnough(bot, stand, wall.position, way)) break;
                    walk.Nudge();
                }
                if (Time.time >= nextOrder) { nextOrder = Time.time + 1f; SiegePush.Route(bot, stand); }
                bot.Mover.SetTargetMoveSpeed(1f);
                bot.Steering.LookToMovingDirection();
                yield return null;
            }
            if (wall == null || !wall.gameObject.activeInHierarchy) { StopCoroutine(takingUp); EndBreach(bot); yield break; }
            // Shot on the way: no charge, and nothing to tell you, as he never got there.
            if (!Setting(bot)) { StopCoroutine(takingUp); BreachStopped(bot, false); yield break; }
            // Didn't get there: the charge goes on by hand or not at all, never from across the room. If he's near it with a
            // shot at it, he shoots it down instead, keeping the charge, rather than the lot of them standing about.
            if (!Reached(bot, stand) && !NearEnough(bot, stand, wall.position, way))
            {
                StopCoroutine(takingUp);
                CouldntGetThere(bot, SiegeDecor.Kind(wall), stand);
                if (!finished && !SawYouPast(bot) && bot != null && !bot.IsDead && (bot.Position - at).sqrMagnitude < ShootFromAnywhere * ShootFromAnywhere && ClearShot(bot, at, wall, null))
                {
                    Plugin.Log.LogInfo($"[siege] He can't get to it to set a charge, but has a shot at it: shooting it down instead.");
                    StartCoroutine(ShootDown(wall, null, wall.position, side, bot));
                }
                yield break;
            }
            SiegePush.Order(bot, bot.Position);
            bot.Mover.Stop();
            Face(bot, -way);
            yield return takingUp;
            if (!Setting(bot)) { BreachStopped(bot, false); yield break; }
            if (SawYouPast(bot)) { JobOff(bot); yield break; }
            // Only now, with him at it and kneeling.
            SiegeState.Announce(Loc.K("banner.breachingDefences"), 3f);
            SiegeMarkers.Breach(at, Loc.K(SiegeDecor.KindKey(wall)));
            Kneel(bot);
            float setBy = Time.time + .3f + PlantSeconds;
            while (Time.time < setBy && Setting(bot) && !SawYouPast(bot)) yield return null;
            if (!Setting(bot)) { BreachStopped(bot, true); yield break; }
            if (SawYouPast(bot)) { JobOff(bot); yield break; }
            // The charge in his hand goes on the wall, its lamp blinking down to the blast: from here it goes off whatever happens to him.
            SiegeBreach.StopCarrying();
            Net.SendCarry("");
            float planted = Time.time;
            TakeCharge("your " + SiegeDecor.Kind(wall));
            var charge = SiegeCharge.OnItsOwn(at).PutOn(at, way, () => planted + FuseSeconds - Time.time, false);
            GunBack(bot);
            if (Setting(bot))
            {
                Vector3 away = NavMesh.SamplePosition(stand + way * 4f, out hit, 3f, NavMesh.AllAreas) ? hit.position : bot.Position;
                SiegePush.Order(bot, away);
                nextOrder = 0f;
                while (Time.time < planted + FuseSeconds && bot != null && !bot.IsDead)
                {
                    if (Time.time >= nextOrder) { nextOrder = Time.time + 1f; SiegePush.Route(bot, away); }
                    bot.Mover.SetTargetMoveSpeed(1f);
                    bot.Steering.LookToMovingDirection();
                    yield return null;
                }
            }
            while (Time.time < planted + FuseSeconds) yield return null;
            if (charge != null) Destroy(charge);
            bool holding = false;
            if (!finished)
            {
                SiegeBreach.Blast(at);
                Net.SendDoor(true, at);
                // A shutter that's still standing isn't lost yet: only the charge that brings it down counts.
                holding = wall != null && wall.gameObject.activeInHierarchy && SiegeShutters.IsShutter(wall);
                if (!holding)
                {
                    SiegeState.Set("defencesLost", (++defencesLost).ToString());
                    if (wall != null) Broke("defence", SiegeDecor.Kind(wall), wall.position, SiegeDecor.IdOf(wall));
                }
            }
            EndBreach(bot);
            // It held: the same one takes up another charge and goes again, if he's alive and none of you has seen him. If
            // he's not, someone's sent later (CheckDefences), and the shutter's count carries on.
            if (holding && !finished && bot != null && !bot.IsDead && !SawYouPast(bot) && !SiegeShutters.IsOpen(wall))
            {
                Plugin.Log.LogInfo($"[siege] Your shutter at {wall.position:F1} held: the same one goes again{(HaveCharge ? "" : ", out of charges, with his gun")}.");
                StartCoroutine(HaveCharge ? BreachDefence(wall, bot, side) : ShootDown(wall, null, wall.position, side, bot));
            }
        }

        // Walks up to it, sets the charge, walks back, and it blows. If someone opens the door first, the job's off.
        private IEnumerator BreachInnerDoor(EFT.Interactive.Door door, Vector3 centre, BotOwner bot, Vector3? side = null)
        {
            breachInProgress = true;
            Breachers.Add(bot);
            var takingUp = StartCoroutine(TakeUpTheCharge(bot));
            // The side it's breached from: the one they can get to.
            Vector3 toBot = (side ?? bot.Position) - centre;
            toBot.y = 0f;
            toBot = toBot.sqrMagnitude > .01f ? toBot.normalized : Vector3.forward;
            Vector3 stand = NavMesh.SamplePosition(centre + toBot * .8f, out var hit, 1.5f, NavMesh.AllAreas) ? hit.position : bot.Position;

            SiegePush.Order(bot, stand);
            SiegePush.Rally = BackFrom(stand, toBot);
            float giveUp = Time.time + WalkSeconds(bot, stand), nextOrder = 0f;
            var walk = new Approach(bot, stand);
            while (Time.time < giveUp && bot != null && !bot.IsDead && SiegeBreach.IsShut(door) && (bot.Position - stand).sqrMagnitude > .25f)
            {
                if (SawYou(bot)) { StopCoroutine(takingUp); JobOff(bot); yield break; }
                if (walk.Stalled())
                {
                    if (NearEnough(bot, stand, centre, toBot)) break;
                    walk.Nudge();
                }
                if (Time.time >= nextOrder) { nextOrder = Time.time + 1f; SiegePush.Route(bot, stand); }
                bot.Mover.SetTargetMoveSpeed(1f);
                bot.Steering.LookToMovingDirection();
                yield return null;
            }
            bool alive = bot != null && !bot.IsDead;
            // Stopped, not left running: a slow change of hands mustn't end with a second charge in them after this one's gone on.
            if (!SiegeBreach.IsShut(door)) { StopCoroutine(takingUp); EndBreach(bot); yield break; }
            Vector3 at = SiegeBreach.ChargeSpot(centre, centre + toBot);
            // Shot on the way: no charge, and nothing to tell you, as he never got there.
            if (!alive) { StopCoroutine(takingUp); BreachStopped(bot, false); yield break; }
            // Didn't get there: the charge goes on by hand or not at all, never from across the room.
            if (!Reached(bot, stand) && !NearEnough(bot, stand, centre, toBot)) { StopCoroutine(takingUp); CouldntGetThere(bot, door.name, stand); yield break; }
            SiegePush.Order(bot, bot.Position);
            bot.Mover.Stop();
            // Only when it's still running: waiting on one that's been stopped never ends. It finishes by itself if he dies.
            yield return takingUp;
            if (!SiegeBreach.IsShut(door)) { EndBreach(bot); yield break; }
            if (!Setting(bot)) { BreachStopped(bot, false); yield break; }
            if (SawYou(bot)) { JobOff(bot); yield break; }
            // Only now, with him at the door and kneeling.
            SiegeState.Announce(Loc.K("banner.breaching"), 3f);
            SiegeMarkers.Breach(at, Loc.K("place.door"));
            Kneel(bot);
            // Setting it takes a moment, and he can be stopped meanwhile: it's only on the door, fuse lit, once he's done.
            float setBy = Time.time + .3f + PlantSeconds;
            while (Time.time < setBy && Setting(bot) && !SawYou(bot)) yield return null;
            if (!Setting(bot)) { BreachStopped(bot, true); yield break; }
            if (SawYou(bot)) { JobOff(bot); yield break; }
            TakeCharge(door.name);
            PlantAt(at);
            GunBack(bot);
            // The charge's lamp counts down the whole of InnerFuse from when it went on.
            float blowsAt = Time.time + InnerFuse;
            if (Setting(bot))
            {
                Vector3 away = NavMesh.SamplePosition(centre + toBot * 5f, out hit, 3f, NavMesh.AllAreas) ? hit.position : bot.Position;
                SiegePush.Order(bot, away);
                nextOrder = 0f;
                while (Time.time < blowsAt && bot != null && !bot.IsDead)
                {
                    if (Time.time >= nextOrder) { nextOrder = Time.time + 1f; SiegePush.Route(bot, away); }
                    bot.Mover.SetTargetMoveSpeed(1f);
                    bot.Steering.LookToMovingDirection();
                    yield return null;
                }
            }
            while (Time.time < blowsAt) yield return null;
            // Reinforced locks hold the first charge: another goes on, and the door comes down with that one.
            if (HideoutCopy.Unlocked(SiegeUnlocks.Locks) && !finished && heldLocks.Add(door))
            {
                SiegeBreach.LockHeld(at);
                Net.SendDoor(true, at, true);
                SiegeState.Announce(Loc.K("banner.locksHeld"), 3f);
                Net.Broadcast();
                Plugin.Log.LogInfo($"[siege] {door.name}'s reinforced locks held: another charge.");
                yield return new WaitForSeconds(2f);
                if (finished || !SiegeBreach.IsShut(door)) { EndBreach(bot); yield break; }
                // None left for the second: they shoot the rest of the way through it.
                if (!HaveCharge)
                {
                    EndBreach(bot);
                    StartCoroutine(ShootDown(null, door, centre, centre + toBot * 1.5f, bot));
                    yield break;
                }
                TakeCharge(door.name + " (its locks held)");
                PlantAt(at);
                yield return new WaitForSeconds(InnerFuse);
                if (finished) { EndBreach(bot); yield break; }
            }
            SiegeBreach.Blast(at);
            Net.SendDoor(true, at);
            Plugin.Log.LogInfo($"[siege] {door.name} at {centre:F1} is blown.");
            FlashThrough(centre, SiegeState.Wave - 1);
            GasThrough(centre, SiegeState.Wave - 1);
            SiegeState.Set("doorsBlown", (++doorsBlown).ToString());
            EndBreach(bot);
        }

        // Still up to it: alive, there, and not the raid over.
        private bool Setting(BotOwner bot) => !finished && bot != null && !bot.IsDead && bot.GetPlayer != null;

        // Put down before the charge was on: no breach, and a few seconds before the next of them tries.
        private const float BreachAgainAfter = 6f;
        private float nextBreach;

        // On his way to breach, or setting it, and one of you's in sight: the job's off, and he fights you.
        private static bool SawYou(BotOwner bot) => bot != null && !bot.IsDead && SiegePush.Sees(bot);

        // The same, going for one of your defences: only a clear line to one of you counts. The game's own sight sees through
        // a shutter (and the other defences), so each one sent to blow a shutter saw you through it and fought you instead,
        // and it stood for minutes (a player's report).
        private static bool SawYouPast(BotOwner bot) => bot != null && !bot.IsDead && SiegePush.Sees(bot, false, past, pastWay);

        // The shutter (or other defence) the one going for it is to blow, and which way it faces: not seen through.
        private static Transform past;
        private static Vector3 pastWay;

        private void JobOff(BotOwner bot)
        {
            Plugin.Log.LogInfo($"[siege] The {bot?.Profile?.Info?.Settings?.Role} going to breach has one of you in sight: fighting instead.");
            nextBreach = Time.time + BreachAgainAfter;
            EndBreach(bot);
        }

        // Killed setting it (you were told he was at it) or on his way there (you weren't, so nothing's said now either).
        private void BreachStopped(BotOwner bot, bool atIt)
        {
            if (!finished)
            {
                if (atIt)
                {
                    SiegeState.Announce(Loc.K("banner.breachStopped"), 2.5f);
                    Net.Broadcast();
                }
                Plugin.Log.LogInfo($"[siege] The one with the charge went down {(atIt ? "setting it" : "on his way")}: no breach.");
            }
            nextBreach = Time.time + BreachAgainAfter;
            EndBreach(bot);
        }

        // Where he's meant to stand to set it, near enough to reach.
        private static bool Reached(BotOwner bot, Vector3 stand) => bot != null && Flat(bot.Position - stand).sqrMagnitude < 1f && Mathf.Abs(bot.Position.y - stand.y) < 1.2f;

        // Stopped short of his spot but close, on the side he's breaching from (not round the far side of it): he can still
        // reach it with the charge. A door's open leaf next to a shutter kept them 1.2 m off it, and the shutter was never blown.
        private const float NearEnoughReach = 2.2f;

        private static bool NearEnough(BotOwner bot, Vector3 stand, Vector3 target, Vector3 outward)
        {
            if (bot == null || bot.IsDead) return false;
            Vector3 at = bot.Position;
            if (Flat(at - stand).sqrMagnitude > NearEnoughReach * NearEnoughReach || Mathf.Abs(at.y - stand.y) > 1.2f) return false;
            return Vector3.Dot(Flat(at - target), Flat(outward).normalized) > .15f;
        }

        // A walk to a spot, and whether it's stopped getting any nearer (for StallSeconds).
        private const float StallSeconds = 2.5f;

        private sealed class Approach
        {
            private readonly BotOwner bot;
            private readonly Vector3 to;
            private float best = float.MaxValue, since;

            internal Approach(BotOwner bot, Vector3 to)
            {
                this.bot = bot;
                this.to = to;
                since = Time.time;
            }

            internal bool Stalled()
            {
                if (bot == null) return false;
                float left = Flat(bot.Position - to).magnitude;
                if (left < best - .15f) { best = left; since = Time.time; return false; }
                return Time.time - since > StallSeconds;
            }

            private float nextNudge;
            private int nudges;

            /// <summary>
            /// Jammed on his way (a wide doorway of Hideout Extensions', the lot of them in one spot): walked on by hand a
            /// step along his route, only where nothing solid's in between. Never further: moving him the whole way once he'd
            /// missed it twice put one in a room shut off by its door and shutters (2026-12-13).
            /// </summary>
            internal void Nudge()
            {
                if (bot == null || bot.IsDead || Time.time < nextNudge) return;
                nextNudge = Time.time + 1f;
                var path = new NavMeshPath();
                if (!NavMesh.SamplePosition(bot.Position, out var here, 1.5f, NavMesh.AllAreas) || !NavMesh.CalculatePath(here.position, to, NavMesh.AllAreas, path) || path.corners.Length < 2) return;
                // Past the corner he's at, if he's on it.
                int next = 1;
                while (next < path.corners.Length - 1 && Flat(path.corners[next] - bot.Position).sqrMagnitude < .3f * .3f) next++;
                Vector3 step = Vector3.MoveTowards(bot.Position, path.corners[next], 1.2f);
                step.y = path.corners[next].y + (bot.Position.y - here.position.y);
                if (SiegeMoves.Step(bot, step, "jammed on his way to breach") && ++nudges % 5 == 1)
                    Plugin.Log.LogInfo($"[siege] A breacher jammed at {bot.Position:F1} on his way to {to:F1}: walked on a step by hand ({nudges} so far).");
                since = Time.time - StallSeconds + 1f;
            }
        }

        // Where the rest wait while one's at a breach: back from his spot on their side, so they aren't stood where he has to be.
        private static Vector3 BackFrom(Vector3 spot, Vector3 outward, float by = 3f)
        {
            Vector3 way = Flat(outward);
            if (way.sqrMagnitude < .01f) return spot;
            Vector3 want = spot + way.normalized * by;
            if (NavMesh.SamplePosition(want, out var hit, 2f, NavMesh.AllAreas) && Mathf.Abs(hit.position.y - spot.y) < 1.5f && Flat(hit.position - spot).magnitude > 1.5f)
                return hit.position;
            return spot;
        }

        // Who didn't get to a breach, and how many times in a row: the same one was sent again and again, stuck at the same spot
        // each time, for a minute and a half (a player's report). The second time, he's moved there where none of you can see.
        private readonly Dictionary<BotOwner, int> missed = new Dictionary<BotOwner, int>();

        private void CouldntGetThere(BotOwner bot, string what, Vector3 stand)
        {
            Plugin.Log.LogInfo($"[siege] The {bot?.Profile?.Info?.Settings?.Role} going to breach {what} didn't get to {stand:F1} (he's at {bot?.Position:F1}): no charge, someone else tries.");
            if (bot != null && !bot.IsDead)
            {
                missed.TryGetValue(bot, out int times);
                missed[bot] = ++times;
            }
            nextBreach = Time.time + BreachAgainAfter;
            EndBreach(bot);
        }

        private void EndBreach(BotOwner bot)
        {
            breachInProgress = false;
            Breachers.Remove(bot);
            SiegePush.Release(bot);
            SiegePush.Rally = null;
            SiegeBreach.StopCarrying();
            Net.SendCarry("");
            GunBack(bot);
            Tell(bot);
        }

        // Tell attackers who they're here for, or they'd patrol until they happened to see someone. And knowing you're
        // somewhere isn't enough: out of sight, a bot still goes off on patrol. So those come looking.
        private void Retarget()
        {
            var defenders = Defenders().ToList();
            foreach (var bot in attackers)
            {
                Tell(bot);
                if (!Breachers.Contains(bot) && !Waiting.Contains(bot)) GunBack(bot);
                if (defenders.Count == 0 || bot == null || bot.IsDead || Breachers.Contains(bot) || Waiting.Contains(bot) || (bot.Memory?.GoalEnemy != null && bot.Memory.GoalEnemy.IsVisible)) continue;
                if (SiegePush.Active) continue;
                Player closest = defenders.OrderBy(d => (d.Position - bot.Position).sqrMagnitude).First();
                SiegePush.Route(bot, closest.Position);
            }
        }

        private static void Tell(BotOwner bot)
        {
            if (bot == null || bot.IsDead || bot.BotsGroup == null) return;
            foreach (var player in Defenders().Concat(Teammates()))
            {
                try { bot.BotsGroup.BotGroupHostility?.UpdatePlayerHostilityCollection(player, new HostilityEvaluationResult(BotHostilityStatus.Enemy, "hideoutsiege")); }
                catch (Exception e) { Plugin.Log.LogWarning("[siege] " + e.Message); }
            }
        }

        // Who's on each side, worked out once a frame. Every attacker's AI asks for the defenders each frame, as do the
        // director's walks, the sentries and the patches; each went through every player in the raid. The lists are the
        // same ones all frame: copy one (ToList) to keep it past this frame.
        private static readonly List<Player> defendersNow = new List<Player>(), teammatesNow = new List<Player>();
        private static int defendersFrame = -1, teammatesFrame = -1;

        private static List<Player> Sides(List<Player> into, ref int frame, bool teammates)
        {
            // Off Unity's thread there's no frame to go by (and Time can't be asked): worked out there and then.
            bool onMain = Plugin.OnMainThread;
            if (onMain && frame == Time.frameCount) return into;
            var list = onMain ? into : new List<Player>();
            list.Clear();
            if (onMain) frame = Time.frameCount;
            var world = Singleton<GameWorld>.Instance;
            if (world == null) return list;
            foreach (var p in world.AllAlivePlayersList)
            {
                if (p == null || p.IsAI != teammates || p.HealthController == null || !p.HealthController.IsAlive) continue;
                if (teammates && !SiegeCompat.PitFollower(p)) continue;
                list.Add(p);
            }
            return list;
        }

        /// <summary>AI on your side: PIT Fireteams' teammates. They're fought, but the siege is lost when all of you are down.</summary>
        internal static IReadOnlyList<Player> Teammates() => Sides(teammatesNow, ref teammatesFrame, true);

        /// <summary>The players defending, alive: the same list all frame.</summary>
        internal static IReadOnlyList<Player> Defenders() => Sides(defendersNow, ref defendersFrame, false);

        /// <summary>Whether any of you is within this many metres of there.</summary>
        internal static bool DefenderWithin(Vector3 at, float metres)
        {
            var defenders = Defenders();
            for (int i = 0; i < defenders.Count; i++)
                if ((defenders[i].Position - at).sqrMagnitude < metres * metres) return true;
            return false;
        }

        internal static bool HaveBlackDivision() => Enum.IsDefined(typeof(WildSpawnType), BlackDivisionRoles[0]);

        // Black Division cut the power before they come in (nobody else does), and it stays cut: the generator's switch
        // won't bring it back for the rest of the raid. Even if you'd already switched it off yourself.
        private void CutThePower()
        {
            if (SiegeGenerator.Cut) return;
            SiegeGenerator.CutForGood();
            GeneratorLost();
            SiegeState.Announce(Loc.K("banner.powerCut"), 3f);
            Net.Broadcast();
            Plugin.Log.LogInfo("[siege] They cut the power.");
        }

        private void Victory()
        {
            finished = true;
            SettleCarrier();
            SiegeState.Remaining = 0;
            // Before the others hear it's won: they leave when this runs out, and the last break's has long since.
            SiegeState.CountdownUntil = Time.time + SiegeRules.Loot;
            SetPhase(SiegePhase.Won);
            SiegeSounds.Play("victory");
            SiegeSounds.StopAlarm();
            // Endless is held as far as the last wave cleared: you leave in the break before the next.
            int held = endless ? SiegeState.Wave - 1 : SiegeState.Wave;
            // Held: the banner says how long you've got to loot them (practice keeps nothing, so just held).
            string loot = SiegeUi.Clock(SiegeRules.Loot);
            bool practice = SiegeLauncher.Mode == SiegeLauncher.Practice;
            SiegeState.Announce(endless ? (practice ? Loc.K("banner.wavesHeld", held) : Loc.K("banner.wavesHeldLoot", held, loot))
                : practice ? Loc.K("banner.held") : Loc.K("banner.heldLoot", loot), 8f);
            SiegeState.Notify(SiegeLauncher.Mode == SiegeLauncher.Practice ? Loc.K("notice.practiceOver")
                : Loc.K("notice.lootThem"), 10f);
            Net.Broadcast();
            SiegeBackend.Report(true, SiegeState.Tier, held, SiegeState.Kills);
            ReportDamage();
            StartCoroutine(LeaveAfterLooting());
        }

        private IEnumerator LeaveAfterLooting()
        {
            yield return new WaitUntil(new System.Func<bool>(() => Time.time >= SiegeState.CountdownUntil));
            SiegeExit.Leave(ExitStatus.Survived);
        }

        private IEnumerator LeaveDead()
        {
            yield return new WaitForSeconds(4f);
            SiegeExit.Leave(ExitStatus.Killed);
        }

        private void Defeat()
        {
            finished = true;
            SettleCarrier();
            SetPhase(SiegePhase.Lost);
            SiegeState.Announce(Loc.K("banner.overrun"), 4f);
            Net.Broadcast();
            SiegeBackend.Report(false, SiegeState.Tier, SiegeState.Wave, SiegeState.Kills);
            ReportDamage();
            StartCoroutine(LeaveDead());
        }
    }
}

namespace HideoutSiege
{
    // The game starts each bot's creation without waiting on it, so a failure in there would otherwise vanish silently.
    internal sealed class BotCreateWatchPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotCreatorClient), nameof(BotCreatorClient.CreateBot));

        [PatchPostfix]
        private static void Postfix(Il2CppSystem.Threading.Tasks.Task __result)
        {
            if (!SiegeLauncher.Selected || __result == null) return;
            __result.AsManaged().ContinueWith(t => Plugin.Log.LogError("[siege] A bot failed to spawn: " + t.Exception), System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted);
        }
    }
}

namespace HideoutSiege
{
    // Every bot in a siege is attacking you, whatever faction it's from, so they don't fight each other: whatever the game's
    // rules make of one of them (Black Division count scavs as enemies), the others' groups take him as one of their own.
    internal sealed class AttackersAreFriendsPatch : ModulePatch
    {
        [ThreadStatic] private static bool again;

        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotGroupHostility), nameof(BotGroupHostility.UpdatePlayerHostilityCollection));

        internal static bool BothAttackers(BotsGroup group, IPlayer player, HostilityEvaluationResult status)
        {
            if (player == null || !player.IsAI || !SiegeLauncher.Selected || status == null) return false;
            if (status.Hostility != BotHostilityStatus.Enemy && status.Hostility != BotHostilityStatus.Warn) return false;
            // PIT Fireteams' teammates and the attackers are each other's enemies.
            return !SiegeCompat.PitFollower(player) && !SiegeCompat.PitGroup(group);
        }

        [PatchPrefix]
        private static bool Prefix(BotGroupHostility __instance, IPlayer player, HostilityEvaluationResult status, ref bool __result)
        {
            if (again || !BothAttackers(__instance.OwnedGroup, player, status)) return true;
            again = true;
            try { __result = __instance.UpdatePlayerHostilityCollection(player, new HostilityEvaluationResult(BotHostilityStatus.Ally, "hideoutsiege")); }
            finally { again = false; }
            return false;
        }
    }

    // The same, where the game makes up its mind each frame. Changed only after it had, the game kept him as an enemy it had
    // filed with the allies, and looked for him with the enemies every frame (KeyNotFoundException, 31000 a siege).
    internal sealed class AttackersJudgedFriendsPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(BotHostilityService), nameof(BotHostilityService.EvaluateHostility), new[] { typeof(BotGroupInnerHostilityData), typeof(BotHostilityData) });

        [PatchPostfix]
        private static void Postfix(BotGroupInnerHostilityData botGroupInnerHostilityData, BotHostilityData botHostilityData, ref HostilityEvaluationResult __result)
        {
            if (AttackersAreFriendsPatch.BothAttackers(botGroupInnerHostilityData?.OwnedGroup?.TryCast<BotsGroup>(), botHostilityData?.Player, __result))
                __result = new HostilityEvaluationResult(BotHostilityStatus.Ally, "hideoutsiege");
        }
    }
}
