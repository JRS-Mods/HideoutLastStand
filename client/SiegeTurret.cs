using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>
    /// An automated sentry minds its corner by itself while nobody's on it. It swings to the nearest attacker it can see inside
    /// its arc (the way it faces, as far each side as its tripod turns), takes a moment to settle, and fires short bursts of
    /// the 7.62x54R rounds in the box in its case, with no more once they're gone; it won't fire with a defender in the way.
    /// Nobody takes it over by hand (no Operate in a siege). The host's guns do the shooting; everyone else hears the bursts and sees the
    /// flashes and tracers. There can be several, each numbered in the order they were placed.
    /// </summary>
    internal sealed class SiegeTurret : MonoBehaviour
    {
        public SiegeTurret(System.IntPtr pointer) : base(pointer) { }

        // Left to itself it's a deterrent, not a wave-clearer: slow to swing and settle, short bursts that scatter, and a case
        // that runs dry. Someone on it does far better.
        private const float TurnSpeed = 55f, AimedWithin = 2.5f, Spread = 1.8f, ShotGap = .1f, BurstPause = 1.3f;
        // The Security station's overhaul: further, and quicker to settle on a target.
        private static bool Overhauled => HideoutCopy.Unlocked(SiegeUnlocks.GunOverhaul);
        private static float Range => SiegeGun.Range(Overhauled);
        private static float Settle => Overhauled ? .5f : 1f;
        // It keeps on one attacker while it can see any of them, or saw them less than Memory ago (someone ducking behind cover
        // for a moment), so the nearest changing hands or a peek doesn't start the settling over.
        private const float LookEvery = .2f, ReturnAfter = 2.5f, Memory = 1.2f, SayEvery = 8f;
        // How far up or down it can point, from level.
        internal const float MostPitch = 25f;
        private const int Burst = 4;

        private static readonly List<SiegeTurret> all = new List<SiegeTurret>();
        private StationaryWeapon gun;
        private int index;
        private Transform muzzle, weapon;
        private Quaternion restRotation;
        private Vector3 restPosition, pivot, restAim, aim;
        private float yawLimit;
        // What's in its case, by round, in the order they'll be used; and what it's fired.
        private readonly List<string> order = new List<string>();
        private readonly Dictionary<string, int> stock = new Dictionary<string, int>(), used = new Dictionary<string, int>();
        private readonly Dictionary<string, Ammo> rounds = new Dictionary<string, Ammo>();
        private BotOwner target;
        private Transform aimBone;
        private Vector3 lastPoint;
        private bool inSight, firedYet;
        private float seenSince, nextShot, nextLook, lastSeen, nextSay, lastFired = -100f;
        // Whose it is: the player who put it down. Its shots are theirs (as their Player if they're in the raid) and so are its kills.
        private string placer;
        private readonly Il2CppStructArray<RaycastHit> hits = new Il2CppStructArray<RaycastHit>(16);
        private int burstLeft = Burst;
        // Why the last look found nobody, for the log.
        private int seen, tooFar, outOfArc, blocked, covered;
        private AudioSource sound;
        private Light flash;
        private float flashUntil, nextShown;

        // Rounds left in its case, kept as it fires: asked every frame it has someone in its sights.
        private int left;
        private int Left => left;

        /// <summary>What each gun (by number) has fired so far, by round.</summary>
        internal static Dictionary<int, Dictionary<string, int>> Fired() =>
            all.Where(t => t.used.Count > 0).ToDictionary(t => t.index, t => new Dictionary<string, int>(t.used));

        /// <summary>How many rounds the gun with this number has in its case now.</summary>
        internal static int LeftIn(int number) => all.FirstOrDefault(t => t.index == number)?.Left ?? 0;

        /// <summary>
        /// <paramref name="number"/> counts from 0 in the order the guns were placed. <paramref name="loaded"/> is what's in its
        /// case, by round (nothing on another player's game: only the host's gun shoots).
        /// </summary>
        internal static void Attach(int number, GameObject spawned, StationaryWeapon gun, Vector3 aimAt, Dictionary<string, int> loaded, string placedBy = null)
        {
            var turret = spawned.AddComponent<SiegeTurret>();
            turret.index = number;
            turret.placer = placedBy;
            foreach (var pair in loaded ?? new Dictionary<string, int>())
                if (pair.Value > 0) { turret.order.Add(pair.Key); turret.stock[pair.Key] = pair.Value; turret.left += pair.Value; }
            turret.gun = gun;
            turret.weapon = gun.WeaponTransform;
            // Level first: unmanned, the gun rests with its barrel up, and everything after is measured from here.
            SiegeGun.Level(turret.weapon, gun.Hinge != null ? gun.Hinge.position : turret.weapon.position, aimAt - turret.weapon.position, $"Sentry {number + 1}");
            turret.muzzle = Muzzle(spawned.transform, turret.weapon, aimAt);
            turret.restRotation = turret.weapon.rotation;
            turret.restPosition = turret.weapon.position;
            turret.pivot = gun.Hinge != null ? gun.Hinge.position : turret.weapon.position;
            // Level, the way it faces: its arc and its up and down are measured from this.
            Vector3 flat = aimAt - turret.muzzle.position;
            flat.y = 0f;
            turret.restAim = turret.aim = flat.sqrMagnitude > .001f ? flat.normalized : turret.weapon.forward;
            turret.yawLimit = SiegeGun.YawLimit(gun);
            all.Add(turret);
            Plugin.Log.LogInfo($"[siege] Sentry {number + 1} minds its corner by itself: muzzle {turret.muzzle.name}, facing {turret.restAim:F2}, turns {turret.yawLimit:F0} degrees each way, up and down {MostPitch:F0}, {turret.Left} rounds, {(placedBy == null ? "no placer known" : "placed by " + placedBy)}.");
        }

        // The barrel's end: the model's fireport if it has one, otherwise the front of the gun's own meshes along where it points.
        private static Transform Muzzle(Transform root, Transform weapon, Vector3 aimAt)
        {
            var named = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name.ToLowerInvariant().Contains("fireport"));
            if (named != null) return named;
            Vector3 way = aimAt - weapon.position;
            way.y = 0f;
            way = way.sqrMagnitude > .001f ? way.normalized : weapon.forward;
            float reach = .6f, height = 0f;
            foreach (var r in weapon.GetComponentsInChildren<Renderer>(true))
            {
                var b = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3(i % 2 * 2 - 1, i / 2 % 2 * 2 - 1, i / 4 * 2 - 1));
                    float along = Vector3.Dot(corner - weapon.position, way);
                    if (along > reach) { reach = along; height = b.center.y - weapon.position.y; }
                }
            }
            var end = new GameObject("siege muzzle").transform;
            end.SetParent(weapon, false);
            end.position = weapon.position + way * Mathf.Min(reach, 2.2f) + Vector3.up * Mathf.Clamp(height, -.2f, .3f);
            return end;
        }

        private void Awake()
        {
            sound = gameObject.AddComponent<AudioSource>();
            sound.spatialBlend = 1f;
            sound.rolloffMode = AudioRolloffMode.Logarithmic;
            sound.minDistance = 4f;
            sound.maxDistance = 90f;
            sound.dopplerLevel = 0f;
            if (Singleton<BetterAudio>.Instantiated) sound.outputAudioMixerGroup = Singleton<BetterAudio>.Instance.VeryStandartMixerGroup;
            flash = new GameObject(SiegeLights.OwnLight + " muzzle flash").AddComponent<Light>();
            flash.transform.SetParent(transform, false);
            flash.type = LightType.Point;
            flash.range = 9f;
            flash.intensity = 5f;
            flash.color = new Color(1f, .78f, .45f);
            flash.shadows = LightShadows.None;
            flash.enabled = false;
        }

        private void OnDestroy()
        {
            all.Remove(this);
        }

        private void Update()
        {
            if (flash.enabled && Time.time >= flashUntil) flash.enabled = false;
            if (Time.time >= nextShown) { nextShown = Time.time + 1f; KeepShown(); }
            if (Net.IsClient || gun == null) return;
            // It runs on the hideout's power: with that cut, it's only a gun someone has to work.
            if (gun.Locked || SiegeState.Phase != SiegePhase.Fighting || SiegeCinematic.Active || !SiegePower.Has(SiegePower.Gun))
            {
                target = null;
                inSight = false;
                return;
            }
            if (Time.time >= nextLook)
            {
                nextLook = Time.time + LookEvery;
                Look();
            }
            Vector3 point = target != null && aimBone != null && inSight ? aimBone.position : lastPoint;
            // Never past the ends of its arc, or its up and down: what it points along and what it fires along are the same.
            Vector3 wanted = Limit(target != null ? (point - muzzle.position).normalized : Time.time - lastSeen > ReturnAfter ? restAim : aim);
            aim = Vector3.RotateTowards(aim, wanted, TurnSpeed * Mathf.Deg2Rad * Time.deltaTime, 0f);
            Pose();
            if (target == null || !inSight || Left <= 0 || Time.time < nextShot) return;
            if (Vector3.Angle(aim, wanted) > AimedWithin || Time.time - seenSince < Settle) return;
            if (burstLeft == Burst) Net.SendTurret(index, muzzle.position, aim, Burst);
            Fire(aim);
            if (Left == 0)
            {
                Plugin.Log.LogInfo($"[siege] Sentry {index + 1} is out of rounds.");
                SiegeState.Notify(Loc.T("sentry.dry", index + 1), 4f);
            }
            if (--burstLeft > 0) nextShot = Time.time + ShotGap;
            else { burstLeft = Burst; nextShot = Time.time + BurstPause; }
        }

        // The game hides the emplacement's meshes while someone's on it; nobody is now, so whatever hid them, they come back.
        private void KeepShown()
        {
            if (gun == null || gun.Locked || gun._gameObjectsWithRenderers == null) return;
            foreach (var part in gun._gameObjectsWithRenderers)
                if (part != null && !part.activeSelf)
                {
                    Plugin.Log.LogWarning($"[siege] Sentry {index + 1} had been hidden ({part.name} off): shown again.");
                    try { gun.Show(); } catch (System.Exception e) { Plugin.Log.LogWarning($"[siege] Sentry {index + 1} couldn't be shown: " + e.Message); }
                    return;
                }
        }

        // The direction as near to this as its arc and its up and down allow.
        private Vector3 Limit(Vector3 direction)
        {
            Vector3 flat = new Vector3(direction.x, 0f, direction.z);
            if (flat.sqrMagnitude < .0001f) return restAim;
            float yaw = Mathf.Clamp(Vector3.SignedAngle(restAim, flat.normalized, Vector3.up), -yawLimit, yawLimit);
            float pitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(direction.normalized.y, -1f, 1f)) * Mathf.Rad2Deg, -MostPitch, MostPitch);
            return Quaternion.AngleAxis(yaw, Vector3.up) * Quaternion.AngleAxis(-pitch, Vector3.Cross(Vector3.up, restAim)) * restAim;
        }

        // Keeps on who it's got while it can, otherwise takes the nearest it can see.
        private void Look()
        {
            if (target != null && Usable(target))
            {
                if (Sight(target, out var bone))
                {
                    aimBone = bone;
                    lastPoint = bone.position;
                    lastSeen = Time.time;
                    inSight = true;
                    return;
                }
                inSight = false;
                if (Time.time - lastSeen < Memory) return;
            }
            var found = Choose(out var foundBone);
            if (found == null)
            {
                target = null;
                inSight = false;
                // Said now and then when attackers are about and it can't use any of them: why.
                if (seen > 0 && Time.time >= nextSay)
                {
                    nextSay = Time.time + SayEvery;
                    Plugin.Log.LogInfo($"[siege] Sentry {index + 1} has no target: of {seen} attackers, {tooFar} too far or too close, {outOfArc} outside its arc, {blocked} behind something, {covered} with a defender in the way.");
                }
                return;
            }
            if (found != target)
            {
                seenSince = Time.time;
                burstLeft = Burst;
                Plugin.Log.LogInfo($"[siege] Sentry {index + 1} has a {found.Profile.Info.Settings.Role} {Vector3.Distance(found.Position, muzzle.position):F0} m away ({Left} rounds).");
            }
            target = found;
            aimBone = foundBone;
            lastPoint = foundBone.position;
            lastSeen = Time.time;
            inSight = true;
        }

        // Only the director's own attackers: never PIT teammates or any other bot that happens to be about.
        private static bool Usable(BotOwner bot) => bot != null && !bot.IsDead && bot.GetPlayer != null && !SiegeDirector.Waiting.Contains(bot)
            && !SiegeCompat.PitFollower(bot.GetPlayer) && SiegeDirector.Instance != null && SiegeDirector.Instance.IsAttacker(bot);

        // Everyone on our side who must not be shot: the players and the teammates. One list for every look by every sentry
        // (each uses it and is done with it before the next).
        private static readonly List<Player> friends = new List<Player>();

        private static List<Player> Friends()
        {
            friends.Clear();
            friends.AddRange(SiegeDirector.Defenders());
            friends.AddRange(SiegeDirector.Teammates());
            return friends;
        }

        // The nearest attacker in front of the gun that it can see some of, with no defender in the line of fire.
        private BotOwner Choose(out Transform bone)
        {
            bone = null;
            seen = tooFar = outOfArc = blocked = covered = 0;
            if (!Singleton<IBotGame>.Instantiated) return null;
            var bots = Singleton<IBotGame>.Instance.BotsController?.Bots?.BotOwners;
            if (bots == null) return null;
            BotOwner best = null;
            float bestDistance = float.MaxValue;
            var defenders = Friends();
            foreach (var bot in bots)
            {
                if (!Usable(bot)) continue;
                seen++;
                float distance = Vector3.Distance(bot.Position, muzzle.position);
                if (distance > Range || distance < 1f) { tooFar++; continue; }
                if (distance > bestDistance) continue;
                if (!Sight(bot, defenders, out var seenBone)) continue;
                best = bot;
                bone = seenBone;
                bestDistance = distance;
            }
            return best;
        }

        private bool Sight(BotOwner bot, out Transform bone) => Sight(bot, Friends(), out bone);

        // Which of their chest, head or hips it has a clear shot at, if any.
        private bool Sight(BotOwner bot, List<Player> defenders, out Transform bone)
        {
            bone = null;
            var bones = bot.GetPlayer.PlayerBones;
            if (bones == null) return false;
            Vector3 from = muzzle.position;
            bool arc = false, clear = false, cover = false;
            foreach (var part in new[] { bones.Spine3, bones.Head, bones.Pelvis })
            {
                if (part == null) continue;
                Vector3 to = part.position, way = to - from;
                float distance = way.magnitude;
                if (distance > Range || distance < .5f) continue;
                Vector3 flat = new Vector3(way.x, 0f, way.z);
                if (Vector3.Angle(flat, restAim) > yawLimit) { arc = true; continue; }
                if (Mathf.Abs(Mathf.Asin(Mathf.Clamp(way.y / distance, -1f, 1f)) * Mathf.Rad2Deg) > MostPitch) { arc = true; continue; }
                if (Blocked(from, way / distance, distance)) { clear = true; continue; }
                if (defenders.Any(d => InTheWay(d, from, to, distance))) { cover = true; continue; }
                bone = part.Original;
                return true;
            }
            if (cover) covered++;
            else if (clear) blocked++;
            else if (arc) outOfArc++;
            return false;
        }

        // Anything solid between, apart from the gun itself.
        private bool Blocked(Vector3 from, Vector3 way, float distance)
        {
            int count = Physics.RaycastNonAlloc(from, way, hits, distance - .3f, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (hits[i].collider is Collider c && !c.transform.IsChildOf(transform)) return true;
            return false;
        }

        private static bool InTheWay(Player defender, Vector3 from, Vector3 to, float distance)
        {
            Vector3 at = defender.Position + Vector3.up * 1.2f;
            float along = Vector3.Dot(at - from, (to - from) / distance);
            if (along < 0f || along > distance) return false;
            return (from + (to - from) / distance * along - at).sqrMagnitude < 1.2f * 1.2f;
        }

        // The gun swung about its hinge: left and right as far as its arc, and up and down from level.
        private void Pose()
        {
            Vector3 flatAim = new Vector3(aim.x, 0f, aim.z);
            if (flatAim.sqrMagnitude < .001f) return;
            float yaw = Vector3.SignedAngle(restAim, flatAim.normalized, Vector3.up);
            float pitch = Mathf.Asin(Mathf.Clamp(aim.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
            Vector3 right = Vector3.Cross(Vector3.up, restAim);
            Quaternion turn = Quaternion.AngleAxis(yaw, Vector3.up) * Quaternion.AngleAxis(-pitch, right);
            // Each round kicks it back a little, and it settles again at once: you see it fire.
            float kick = Mathf.Clamp01(1f - (Time.time - lastKick) / KickFor) * KickBack;
            try { gun.ManualUpdate(pivot + turn * (restPosition - pivot) - aim.normalized * kick, turn * restRotation); }
            catch (System.Exception e) { Plugin.Log.LogWarning($"[siege] Sentry {index + 1} couldn't turn: " + e.Message); enabled = false; }
        }

        // The next round it has, the kind that's been in its case longest.
        private string NextRound()
        {
            foreach (string template in order)
                if (stock.TryGetValue(template, out int n) && n > 0) return template;
            return null;
        }

        // One round, through the game's own ballistics: it hits, wounds and kills as the gun would in anyone's hands.
        private void Fire(Vector3 way)
        {
            var world = Singleton<GameWorld>.Instance;
            string template = NextRound();
            if (world == null || template == null) return;
            if (!rounds.TryGetValue(template, out var round) || round == null)
                rounds[template] = round = Singleton<ItemFactory>.Instance.CreateItem(MongoID.Generate(), template, null) as Ammo;
            // Spent whether or not it comes out right: the gun's trying to fire it.
            stock[template]--;
            left--;
            used.TryGetValue(template, out int fired);
            used[template] = fired + 1;
            Vector3 shot = Quaternion.Euler(Random.Range(-Spread, Spread), Random.Range(-Spread, Spread), 0f) * way;
            lastFired = Time.time;
            var by = Shooter(world);
            try
            {
                // The fourth is where it leaves the barrel (the fireport, for a player's gun): the same place, for a sentry.
                if (round != null) world.SharedBallisticsCalculator.Shoot(round, muzzle.position, shot, muzzle.position, by?.RaidId ?? 0, gun.Item, 1f, 0);
                else Plugin.Log.LogWarning($"[siege] Sentry {index + 1} couldn't make a round from {template}.");
            }
            catch (System.Exception e) { Plugin.Log.LogWarning($"[siege] Sentry {index + 1} misfired: " + e.Message); }
            if (!firedYet)
            {
                firedYet = true;
                Plugin.Log.LogInfo($"[siege] Sentry {index + 1} fired its first round, {template}, along {shot:F2} from {muzzle.position:F2}, as {(by == null ? "nobody (no player to fire as)" : by.Profile?.Nickname + " " + by.ProfileId)}.");
            }
            Show(muzzle.position, shot);
        }

        // Whose hand the rounds come from: the placer's, if they're in the raid; otherwise the host's player, otherwise any human player in
        // it (a headless has no player of its own). The kills are the placer's whoever this is: see SiegeTally.
        private Player Shooter(GameWorld world)
        {
            var all = world.AllAlivePlayersList;
            Player by = null;
            if (!string.IsNullOrEmpty(placer) && all != null) by = all.FirstOrDefault(p => p != null && p.ProfileId == placer);
            if (by == null) by = world.MainPlayer;
            if (by == null && all != null) by = all.FirstOrDefault(p => p != null && !p.IsAI);
            return by;
        }

        /// <summary>
        /// If this weapon is one of the sentries and it fired by itself a moment ago: the profile id of whoever placed it (empty if that's
        /// not known). Null for any other weapon, or a sentry someone's working by hand.
        /// </summary>
        internal static string FiredBy(Item weapon)
        {
            if (weapon == null) return null;
            foreach (var t in all)
                if (t.gun != null && t.gun.Item != null && t.gun.Item.Id == weapon.Id && Time.time - t.lastFired < 2f) return t.placer ?? "";
            return null;
        }

        private const float KickBack = .035f, KickFor = .07f;
        private float lastKick = -100f;

        // What everyone sees and hears of a round: the bang, the flash at the barrel, the kick, and a tracer to where it hit.
        // The tracer was a hair-thin line for 70 ms, and nothing showed at the barrel but a light: players heard it fire
        // and saw nothing (2026-12-13).
        private void Show(Vector3 from, Vector3 way)
        {
            var clip = SiegeSounds.Clip("turret");
            if (clip != null) sound.PlayOneShot(clip, Plugin.Volume.Value);
            flash.transform.position = from + way * .2f;
            flash.enabled = true;
            flashUntil = Time.time + .05f;
            lastKick = Time.time;
            int mask = LayersMaskController.HighPolyWithTerrainMask;
            Vector3 end = Physics.Raycast(from, way, out var hit, Range * 1.5f, mask, QueryTriggerInteraction.Ignore) ? hit.point : from + way * Range;
            StartCoroutine(Streak(from + way * .05f, end, .045f, .006f, .12f, new Color(1f, .8f, .45f)));
            StartCoroutine(Streak(from, from + way * Random.Range(.3f, .45f), Random.Range(.14f, .2f), .02f, .045f, new Color(1f, .7f, .35f)));
        }

        private static Material tracerLook;

        // A glowing line that fades: the tracer, or (short and wide) the flame at the barrel.
        private static IEnumerator Streak(Vector3 from, Vector3 to, float startWidth, float endWidth, float lasts, Color colour)
        {
            var go = new GameObject(SiegeLights.OwnLight + " tracer");
            var line = go.AddComponent<LineRenderer>();
            if (tracerLook == null)
                tracerLook = new Material(Shader.Find("Legacy Shaders/Particles/Additive") ?? Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color")) { name = "Hideout Siege tracer" };
            line.sharedMaterial = tracerLook;
            line.positionCount = 2;
            line.SetPosition(0, from);
            line.SetPosition(1, to);
            line.startWidth = startWidth;
            line.endWidth = endWidth;
            line.numCapVertices = 2;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            for (float t = 0f; t < lasts && go != null; t += Time.deltaTime)
            {
                var c = colour;
                c.a = 1f - t / lasts;
                line.startColor = c;
                c.a *= .6f;
                line.endColor = c;
                yield return null;
            }
            if (go != null) Destroy(go);
        }

        /// <summary>On another player's game: the host's gun with this number fired a burst along this line.</summary>
        internal static void Heard(int number, Vector3 from, Vector3 way, int shots)
        {
            var turret = all.FirstOrDefault(t => t.index == number);
            if (turret != null) turret.StartCoroutine(turret.Echo(from, way, shots));
        }

        private IEnumerator Echo(Vector3 from, Vector3 way, int shots)
        {
            for (int i = 0; i < shots; i++)
            {
                Show(from, Quaternion.Euler(Random.Range(-Spread, Spread), Random.Range(-Spread, Spread), 0f) * way);
                yield return new WaitForSeconds(ShotGap);
            }
        }
    }
}
