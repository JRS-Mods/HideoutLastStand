using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.Hideout;
using EFT.Interactive;
using System.Text.Json.Nodes;
using SPTushonka.Common.Http;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace HideoutSiege
{
    /// <summary>
    /// Your PIT Fireteams teammates about the hideout: with the Barracks built, the ones you've recruited live there, and get
    /// about the whole hideout from it: off to one of its areas or rooms, standing there a while looking at it, then on
    /// somewhere else or back to their bunk. A shut door in the way they open as you do (the game's own door, its swing and
    /// its sound), and shut again behind them once they're through, if nobody's in it. Each is the game's own character
    /// model, as the profile screen shows one, built from the teammate's profile as PIT gives it, in their own clothes and
    /// gear. Only something to look at. They start at the Barracks layout's spot marks (rooms\layouts.json).
    /// </summary>
    internal static class SiegeCrew
    {
        private const float SettleSeconds = 3f;
        private static GameWorld visited;
        private static float startAt;
        private static bool started;
        private static GameObject root;

        // Where they go: a place to stand and what to look at there. Their bunks, and the hideout's areas and rooms.
        private static readonly List<(Vector3 Stand, Vector3 Look)> bunks = new List<(Vector3, Vector3)>(), sights = new List<(Vector3, Vector3)>();
        private static readonly List<Mate> mates = new List<Mate>();
        // The hideout's doors, and the middle of each as it stands shut.
        private static readonly List<Door> doors = new List<Door>();
        private static readonly Dictionary<Door, Vector3> middles = new Dictionary<Door, Vector3>();
        private static float nextDoors;

        /// <summary>
        /// One of them: the game's loader (cleared, its bundles let go, when the hideout's gone), and, once dressed, about
        /// the hideout: walking as a player walks (the model's animator is the players' own) by the hideout's navmesh, which
        /// Hideout Extensions joins through its rooms' doorways. At home they've no gun in their hands: standing, the profile
        /// screen's hands-down idle and its looks about; walking, the game's slow walk, moved as far as the walk itself
        /// moves them (so their feet don't slide), with their arms held as they hang standing (every walk the game has is
        /// one with a gun up).
        /// </summary>
        private sealed class Mate : MonoBehaviour
        {
            public Mate(System.IntPtr pointer) : base(pointer) { }

            // The game's slowest standing walk (walk_aim_slow_0) covers 1.6 m a second: that, when the model isn't animated
            // (out of sight) and its walk can't be measured.
            private const float WalkSpeed = 1.6f, Turning = 300f, BlendSeconds = .25f, DoorWait = 3f, LookAhead = .45f, TurnFirst = 100f, BlendOutSeconds = .12f;
            internal EFT.UI.PlayerModelLoader Loader;
            internal bool Wanders;
            internal int Bunk;
            internal string Name;
            // PIT's account id for him: gone from its list (removed from the squad), he's gone from the hideout.
            internal string Aid;
            internal Vector3 Target;
            private readonly Queue<Vector3> path = new Queue<Vector3>();
            private float restUntil, nextDoorLook, nextWallLook, holdUntil, resting, blend, blockedFor, nextFidget, fidgetUntil, idleSince, rootSlowFor;
            private bool home = true, walking, noRoot;
            private Vector3? face;
            private Animator animator;
            private int gui = -1;
            // How far the walk moved the model since it was last moved by it, and when the animator last said.
            internal float RootStep, RootAt = -1f;
            // The arms as they hang in the hands-down idle.
            private readonly List<(Transform Bone, Quaternion Hang)> arms = new List<(Transform, Quaternion)>();
            private bool armsTaken;
            // A door it's waiting on to open, and one it opened to shut again behind it.
            private Door opening, shutBehind;

            internal bool Walking => walking;

            private void Start()
            {
                restUntil = Time.time + UnityEngine.Random.Range(4f, 20f);
                nextFidget = Time.time + UnityEngine.Random.Range(5f, 15f);
                idleSince = Time.time;
            }

            private void Update()
            {
                if (!Wanders) return;
                if (animator == null) Hook();
                if (shutBehind != null) ShutBehind();
                if (opening != null)
                {
                    Stand();
                    bool open = opening.DoorState == EDoorState.Open;
                    if (!open && Time.time < holdUntil) return;
                    var door = opening;
                    opening = null;
                    if (!open)
                    {
                        // It wouldn't open (locked from the other side, or jammed): somewhere else, not stood at it for ever.
                        Plugin.Log.LogInfo($"[crew] {Name} couldn't get a door open ({door.DoorState}): off somewhere else.");
                        path.Clear();
                        walking = false;
                        if (shutBehind != null && shutBehind.DoorState != EDoorState.Open) shutBehind = null;
                        restUntil = Time.time + 2f;
                        return;
                    }
                }
                if (path.Count == 0)
                {
                    if (walking)
                    {
                        // Got there: a while here, looking at what it came for.
                        walking = false;
                        restUntil = Time.time + resting;
                    }
                    Stand();
                    Idle();
                    if (face.HasValue)
                    {
                        Vector3 look = face.Value - transform.position;
                        look.y = 0f;
                        if (look.sqrMagnitude > .01f) transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(-look.normalized), 90f * Time.deltaTime);
                    }
                    if (Time.time < restUntil) return;
                    if (!Plan()) restUntil = Time.time + 4f;
                    return;
                }
                Vector3 to = path.Peek(), at = transform.position;
                Vector3 flat = new Vector3(to.x - at.x, 0f, to.z - at.z);
                if (flat.magnitude < .12f)
                {
                    transform.position = new Vector3(at.x, to.y, at.z);
                    path.Dequeue();
                    return;
                }
                Vector3 dir = flat.normalized;
                // Someone in the way (you, or one of them stood there or coming the other way): it waits, and if they don't
                // move, it goes somewhere else.
                if (InTheWay(at, dir))
                {
                    Stand();
                    blockedFor += Time.deltaTime;
                    if (blockedFor > 4f)
                    {
                        path.Clear();
                        walking = false;
                        blockedFor = 0f;
                        restUntil = Time.time + 1.5f;
                    }
                    return;
                }
                blockedFor = 0f;
                // Something solid just ahead that the route didn't know of (a wall or furniture the navmesh hasn't got, a
                // decoration put down since): stopped there and off somewhere else, never through it. Only as far ahead as
                // this leg goes: looking past the end of it, a bunk's spot by a box was "blocked" every time he got near it,
                // and he turned away and came back, over and over.
                if (Time.time >= nextWallLook)
                {
                    nextWallLook = Time.time + .15f;
                    if (Blocked(at, at + dir * Mathf.Min(LookAhead, flat.magnitude), out var wall, out string what))
                    {
                        Stand();
                        // Next to where it was going anyway: there.
                        if (path.Count == 1 && flat.magnitude < .6f)
                        {
                            path.Clear();
                            return;
                        }
                        path.Clear();
                        walking = false;
                        restUntil = Time.time + 1.5f;
                        walls++;
                        Plugin.Log.LogInfo($"[crew] {Name} stopped at {what} at {wall:F1} (heading for {Target:F1}): off somewhere else.");
                        return;
                    }
                }
                if (Time.time >= nextDoorLook)
                {
                    nextDoorLook = Time.time + .2f;
                    var door = DoorAhead(at, to);
                    if (door != null)
                    {
                        // As a player opens one: the game's own door script, its swing and its sound. It opens after a moment
                        // and swings for a second or so: waited for, rather than given up on halfway.
                        try { door.Interact(new InteractionResult(EInteractionType.Open)); }
                        catch (Exception e) { Plugin.Log.LogInfo($"[crew] {Name} couldn't open a door: {e.Message}"); }
                        opening = door;
                        if (shutBehind == null) shutBehind = door;
                        holdUntil = Time.time + DoorWait;
                        Stand();
                        return;
                    }
                }
                // Facing well away from the way it's going (setting off, a sharp corner, turned back): turned on the spot
                // first. Walked off at once, it slid backwards or sideways while it came round.
                // (Not over the last stretch once walking: there it's meant to be turning to what it came to see.)
                Vector3 facingNow = Flat(-transform.forward);
                bool easingRound = path.Count == 1 && face.HasValue && flat.magnitude < 1.2f && blend > .5f;
                if (!easingRound && facingNow.sqrMagnitude > .01f && Vector3.Angle(facingNow, dir) > TurnFirst)
                {
                    Stand();
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(-dir), Turning * Time.deltaTime);
                    return;
                }
                Animate(true);
                // Through a corner at a slower pace, still turning: stopped and turned on the spot at every one, they went
                // stop, slide round, lurch off again, which looked like rubber-banding on ice. Square on, full pace; 90
                // degrees off, a quarter of it.
                float off = facingNow.sqrMagnitude > .01f ? Vector3.Angle(facingNow, dir) : 0f;
                float corner = Mathf.Lerp(1f, .25f, Mathf.Clamp01(off / 90f));
                transform.position = Vector3.MoveTowards(at, to, Step() * corner);
                moving = true;
                // Over the last stretch, turning to what it came to see, so it isn't turned on the spot when it gets there.
                Vector3 facing = dir;
                if (path.Count == 1 && face.HasValue)
                {
                    float left = flat.magnitude;
                    Vector3 look = face.Value - to;
                    look.y = 0f;
                    if (left < 1.2f && look.sqrMagnitude > .01f) facing = Vector3.Slerp(dir, look.normalized, 1f - left / 1.2f);
                }
                // (The model faces back along its holder.)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(-facing), Turning * Time.deltaTime);
            }

            // How far to move this frame: at the walk's own pace, or its usual pace if it isn't being animated. The pace is
            // measured over a few frames and eased, and the model moved by it every frame: moved each frame by just what the
            // walk moved in it, they jerked along, stopping and lurching (the model's animator doesn't move it every frame,
            // and a stride's speed rises and falls), which looked like rubber-banding.
            private const float PaceWindow = .2f, PaceEase = .15f;
            private float pace, rootDist, rootTime, measured = WalkSpeed;

            private float Step()
            {
                float dt = Time.deltaTime;
                float want = WalkSpeed * blend;
                if (noRoot || Time.time - RootAt > .25f) { RootStep = 0f; rootDist = rootTime = 0f; }
                else
                {
                    rootDist += RootStep;
                    rootTime += dt;
                    RootStep = 0f;
                    if (rootTime >= PaceWindow)
                    {
                        float now = rootDist / rootTime;
                        // A walk that doesn't move the model (no root motion in it): its usual pace from then on.
                        if (blend > .9f && now < .3f) rootSlowFor += rootTime;
                        else rootSlowFor = 0f;
                        if (rootSlowFor > 1f)
                        {
                            noRoot = true;
                            Plugin.Log.LogInfo($"[crew] {Name}'s walk doesn't move him: walked at {WalkSpeed} m a second instead.");
                        }
                        else if (blend > .9f) measured = Mathf.Clamp(now, .5f, WalkSpeed * 1.6f);
                        rootDist = rootTime = 0f;
                    }
                    if (!noRoot) want = measured * blend;
                }
                pace = Mathf.Lerp(pace, want, 1f - Mathf.Exp(-dt / PaceEase));
                return pace * dt;
            }

            private void Stand()
            {
                Animate(false);
                RootStep = 0f;
                pace = 0f;
                rootDist = rootTime = 0f;
                moving = false;
            }

            // Whether it moved this frame (not just on its way somewhere: one waiting for another is stood still).
            private bool moving;

            // You, or one of them standing still or with the right of way (the lower bunk), close in front. One that's on its
            // way but stopped (waiting on another, at a door, turning) is stood still: the one with the right of way walked
            // straight through it.
            private bool InTheWay(Vector3 at, Vector3 dir)
            {
                var me = Singleton<GameWorld>.Instance?.MainPlayer;
                if (me != null && Ahead(me.Position - at, dir, 1.1f)) return true;
                foreach (var m in mates)
                    if (m != null && m != this && (!m.moving || m.Bunk < Bunk) && Ahead(m.transform.position - at, dir, .9f)) return true;
                return false;
            }

            // On its line ahead, near enough to walk into: not just somewhere in front (the next bunk's teammate, stood 0.8 m
            // to one side of his own, stopped him every time).
            private static bool Ahead(Vector3 off, Vector3 dir, float within)
            {
                off.y = 0f;
                float along = Vector3.Dot(off, dir);
                if (along <= .05f || along > within) return false;
                return (off - dir * along).magnitude < Passing;
            }

            // Two bodies side by side pass this far apart, centre to centre.
            private const float Passing = .55f;

            // A shut door just ahead, that the way it's going goes through.
            private Door DoorAhead(Vector3 at, Vector3 to)
            {
                Vector3 way = new Vector3(to.x - at.x, 0f, to.z - at.z);
                if (way.sqrMagnitude < .0001f) return null;
                foreach (var door in doors)
                {
                    if (door == null || door.DoorState != EDoorState.Shut || !middles.TryGetValue(door, out var middle)) continue;
                    Vector3 off = new Vector3(middle.x - at.x, 0f, middle.z - at.z);
                    if (off.sqrMagnitude > 1.5f * 1.5f || Vector3.Dot(off, way) <= 0f) continue;
                    if (Across(middle, at, to) < .8f) return door;
                }
                return null;
            }

            // Once through and on a way from it: the door it opened shut again, unless someone's in it.
            private void ShutBehind()
            {
                var door = shutBehind;
                if (door == null || door.DoorState == EDoorState.Shut || door.DoorState == EDoorState.Locked || !middles.TryGetValue(door, out var middle)) { shutBehind = null; return; }
                float away = Flat(transform.position - middle).magnitude;
                if (away > 8f) { shutBehind = null; return; }
                if (away < 1.8f || door.DoorState != EDoorState.Open) return;
                var me = Singleton<GameWorld>.Instance?.MainPlayer;
                if (me != null && Flat(me.Position - middle).sqrMagnitude < 3f * 3f) return;
                foreach (var m in mates)
                    if (m != null && m != this && Flat(m.transform.position - middle).sqrMagnitude < 2.5f * 2.5f) return;
                try { door.Interact(new InteractionResult(EInteractionType.Close)); }
                catch (Exception) { }
                shutBehind = null;
            }

            // Somewhere to go: back to its bunk now and then, otherwise somewhere about the hideout nobody else is going.
            private bool Plan()
            {
                if (!NavMesh.SamplePosition(transform.position, out var from, 1.5f, NavMesh.AllAreas)) return false;
                bool toBunk = bunks.Count > 0 && (sights.Count == 0 || UnityEngine.Random.value < (home ? .12f : .4f));
                for (int tries = 0; tries < 8; tries++)
                {
                    (Vector3 Stand, Vector3 Look) place;
                    if (toBunk) place = bunks[Bunk % bunks.Count];
                    else
                    {
                        place = sights[UnityEngine.Random.Range(0, sights.Count)];
                        if (Flat(place.Stand - transform.position).sqrMagnitude < 4f * 4f) continue;
                        if (mates.Any(m => m != null && m != this && Flat(m.Target - place.Stand).sqrMagnitude < 2f * 2f)) continue;
                        // Not on the same spot as everyone else who's looked at it: a little to one side.
                        var r = UnityEngine.Random.insideUnitCircle * 1.2f;
                        place.Stand += new Vector3(r.x, 0f, r.y);
                    }
                    if (!NavMesh.SamplePosition(place.Stand, out var hit, 1.5f, NavMesh.AllAreas)) continue;
                    // Somewhere to stand with room round it, not inside (or against) a station or a piece of furniture.
                    var roomy = Roomy(hit.position);
                    if (roomy == null)
                    {
                        Inside(hit.position, out string standIn, Room);
                        SiegeTrace.Note("crew", $"{Name}: not to {hit.position:F1}, there's no room by {standIn}.");
                        continue;
                    }
                    Vector3 goal = roomy.Value;
                    if ((goal - from.position).sqrMagnitude < .5f) continue;
                    var route = new NavMeshPath();
                    if (!NavMesh.CalculatePath(from.position, goal, NavMesh.AllAreas, route) || route.status != NavMeshPathStatus.PathComplete) continue;
                    float length = 0f;
                    for (int i = 1; i < route.corners.Length; i++) length += Vector3.Distance(route.corners[i - 1], route.corners[i]);
                    if (length > 150f || ThroughLocked(route.corners)) continue;
                    // The navmesh's way, checked against what's really there: a leg through a wall goes round it, if it can.
                    var legs = new List<Vector3> { transform.position };
                    for (int i = 1; i < route.corners.Length; i++) legs.Add(route.corners[i]);
                    var walked = Checked(legs, out string why);
                    if (walked == null)
                    {
                        refused++;
                        SiegeTrace.Note("crew", $"{Name}: no way to {goal:F1} that doesn't go through something ({why}).");
                        continue;
                    }
                    path.Clear();
                    for (int i = 1; i < walked.Count; i++) path.Enqueue(walked[i]);
                    if (path.Count == 0) continue;
                    SiegeTrace.Note("crew", $"{Name}: off to {(toBunk ? "his bunk" : "look at something")} at {goal:F1}, {length:F1} m, {path.Count} legs{(walked.Count != legs.Count ? " (round something the navmesh went through)" : "")}.");
                    Target = goal;
                    face = place.Look;
                    // Not stood with its nose to a wall: a look that'd be straight into one is turned round, into the room.
                    Vector3 eye = goal + Vector3.up * 1.6f, gaze = Flat(place.Look - goal);
                    // (A station it came to look at is what it's meant to face: only a wall that's no area's.)
                    if (!toBunk && gaze.sqrMagnitude > .01f && Physics.Raycast(eye, gaze.normalized, out var nose, 1.5f, Solid, QueryTriggerInteraction.Ignore)
                        && nose.collider.GetComponentInParent<HideoutArea>() == null)
                        face = goal - gaze;
                    home = toBunk;
                    walking = true;
                    resting = toBunk ? UnityEngine.Random.Range(30f, 90f) : UnityEngine.Random.Range(12f, 40f);
                    return true;
                }
                return false;
            }

            // The model's animator (the players' own, with the profile screen's layer on top), moved by what it walks.
            private void Hook()
            {
                var poser = Loader?.ModelPlayerPoser;
                animator = poser != null ? poser.GetComponent<Animator>() : GetComponentInChildren<Animator>();
                if (animator == null) return;
                gui = animator.GetLayerIndex("GUI");
                try
                {
                    animator.applyRootMotion = true;
                    var root = animator.GetComponent<RootMotion>();
                    if (root == null) root = animator.gameObject.AddComponent<RootMotion>();
                    root.Mate = this;
                }
                catch (Exception e) { noRoot = true; Plugin.Log.LogInfo($"[crew] {Name}'s walk can't move him: {e.Message}"); }
            }

            // Walking or standing, eased. The players' animator walks once it's told they're moving ("Inert") with a
            // direction (forward is Direct_Y), at a pace (Speed 0, standing: Level 1, is the slow walk); the profile
            // screen's layer, which stands them hands down, is faded out for it.
            private void Animate(bool moving)
            {
                // Off quicker than on: legs still walking for a quarter of a second after he'd stopped looked like sliding.
                blend = Mathf.MoveTowards(blend, moving ? 1f : 0f, Time.deltaTime / (moving ? BlendSeconds : BlendOutSeconds));
                if (animator == null) return;
                try
                {
                    animator.SetBool(Inert, moving);
                    animator.SetFloat(Level, 1f);
                    animator.SetFloat(Speed, 0f);
                    animator.SetFloat(DirectX, 0f);
                    animator.SetFloat(DirectY, moving ? 1f : 0f);
                    if (gui >= 0) animator.SetLayerWeight(gui, 1f - blend);
                }
                catch (Exception) { }
                if (blend > 0f) idleSince = Time.time;
            }

            // Standing about: once settled, how its arms hang is taken (to hold them so walking); and now and then a look
            // about, the profile screen's own (a look round, a glance, an alert look), which it only does by itself for
            // someone holding a gun.
            private void Idle()
            {
                if (animator == null || gui < 0 || blend > 0f) return;
                if (!armsTaken && Time.time - idleSince > 1.5f && Plain()) TakeArms();
                if (fidgetUntil > 0f)
                {
                    // Back to none once it's started (or it'd play over and over), or given up on.
                    if (!Plain() || Time.time > fidgetUntil)
                    {
                        animator.SetInteger(Fidget, 0);
                        fidgetUntil = 0f;
                        nextFidget = Time.time + UnityEngine.Random.Range(8f, 20f);
                    }
                    return;
                }
                if (!armsTaken || Time.time < nextFidget) return;
                animator.SetInteger(Fidget, UnityEngine.Random.Range(1, 4));
                fidgetUntil = Time.time + 8f;
            }

            private bool Plain()
            {
                try { return animator.GetCurrentAnimatorStateInfo(gui).IsName("GUI_IDLE") && !animator.IsInTransition(gui); }
                catch (Exception) { return false; }
            }

            private void TakeArms()
            {
                armsTaken = true;
                var roots = Loader?.ModelPlayerPoser?.PBones?.Shoulders?.Where(t => t != null).ToList() ?? new List<Transform>();
                if (roots.Count == 0) roots = GetComponentsInChildren<Transform>(true).Where(t => t.name.IndexOf("Collarbone", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                foreach (var root in roots)
                    foreach (var bone in root.GetComponentsInChildren<Transform>(true)) arms.Add((bone, bone.localRotation));
                if (arms.Count == 0) Plugin.Log.LogInfo($"[crew] {Name}'s arms weren't found: he walks with them as the walk has them.");
            }

            // After the animator's posed it: walking, the arms as they hang standing.
            private void LateUpdate()
            {
                if (blend <= 0f || arms.Count == 0) return;
                foreach (var (bone, hang) in arms)
                    if (bone != null) bone.localRotation = Quaternion.Slerp(bone.localRotation, hang, blend);
            }

            private void OnDestroy()
            {
                mates.Remove(this);
                try { Loader?.Clear(); }
                catch (Exception) { }
                Loader = null;
            }
        }

        // ---- keeping them out of walls ----

        // What a body can't walk through: what the player's own movement collides with (walls, stations, furniture, decorations).
        // Doors aren't counted: they open them.
        // Body is the width checked walking (the model's shoulders and swinging arms are a little wider than 0.2, and went
        // into walls); Room, about a standing spot, so it isn't stood with an arm in a wall or a box.
        private const float Body = .25f, Room = .32f, Knee = .5f, Head = 1.55f;
        private static readonly Il2CppStructArray<RaycastHit> castHits = new Il2CppStructArray<RaycastHit>(24);
        private static readonly Il2CppReferenceArray<Collider> overlaps = new Il2CppReferenceArray<Collider>(24);
        private static readonly Dictionary<Collider, bool> passable = new Dictionary<Collider, bool>();
        private static int walls, refused, detours;

        private static int Solid => EFTHardSettings.Instance.MOVEMENT_MASK;

        private static bool Passable(Collider c)
        {
            if (c == null || c.isTrigger) return true;
            if (passable.TryGetValue(c, out bool known)) return known;
            bool pass = c.GetComponentInParent<Door>() != null || c.GetComponentInParent<Player>() != null || c.GetComponentInParent<Mate>() != null;
            for (var t = c.transform; !pass && t != null; t = t.parent)
                if (t.name == "Extension door" || t.name.StartsWith("Hideout Siege crew", StringComparison.Ordinal)) pass = true;
            passable[c] = pass;
            return pass;
        }

        private static string Called(Collider c)
        {
            var t = c.transform;
            string name = t.name;
            for (int i = 0; i < 2 && t.parent != null; i++) { t = t.parent; name = t.name + "/" + name; }
            return name;
        }

        /// <summary>Whether walking from a to b goes into something solid (a body's width, from the knee up).</summary>
        private static bool Blocked(Vector3 a, Vector3 b, out Vector3 at, out string what)
        {
            at = default;
            what = null;
            Vector3 way = b - a;
            float length = way.magnitude;
            if (length < .02f) return false;
            // Both ways, and with the backs of faces counted: the hideout's walls are mostly one-sided meshes, and from the
            // side they don't face (a room of Hideout Extensions' behind one) a cast went straight through. Teammates in the
            // West hall walked out through its wall to the stash.
            bool backs = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            try
            {
                Cast(a, way / length, length, ref at, ref what, false);
                // What he's already against where he starts (a bunk's box) he's walking away from, not into.
                startedIn.Clear();
                int k = Physics.OverlapCapsuleNonAlloc(a + Vector3.up * Knee, a + Vector3.up * Head, Body, overlaps, Solid, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < k; i++) startedIn.Add(overlaps[i]);
                Cast(b, -way / length, length, ref at, ref what, true);
            }
            finally { Physics.queriesHitBackfaces = backs; }
            return what != null;
        }

        private static readonly HashSet<Collider> startedIn = new HashSet<Collider>();

        private static void Cast(Vector3 from, Vector3 dir, float length, ref Vector3 at, ref string what, bool back)
        {
            int n = Physics.CapsuleCastNonAlloc(from + Vector3.up * Knee, from + Vector3.up * Head, Body, dir, castHits, length, Solid, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var h = castHits[i];
                // One it starts inside (stood against a wall, or by a bunk) isn't in the way: it can walk out of it. Cast
                // back from the far end, nor is one it ends in (a goal by a box is checked for room on its own).
                if (h.collider == null || h.distance <= 0f || Passable(h.collider) || h.distance >= nearest) continue;
                if (back && (h.distance > length - .05f || startedIn.Contains(h.collider))) continue;
                nearest = h.distance;
                if (what != null && back) continue;
                at = h.point;
                what = Called(h.collider);
            }
        }

        /// <summary>Whether a body standing here would be inside something solid.</summary>
        private static bool Inside(Vector3 feet, out string what, float width = Body)
        {
            what = null;
            int n = Physics.OverlapCapsuleNonAlloc(feet + Vector3.up * Knee, feet + Vector3.up * Head, width, overlaps, Solid, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (!Passable(overlaps[i])) { what = Called(overlaps[i]); return true; }
            return false;
        }

        /// <summary>
        /// A spot to stand with room round it: this one, or the nearest close by on the floor that has (a look-at spot was
        /// often a hand's width from a wall, and a bunk's by its box). Null if there's none within 0.75 m.
        /// </summary>
        private static Vector3? Roomy(Vector3 feet)
        {
            if (!Inside(feet, out _, Room)) return feet;
            for (float r = .25f; r <= .76f; r += .25f)
                for (int k = 0; k < 8; k++)
                {
                    float a = k * Mathf.PI / 4f;
                    Vector3 p = feet + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r;
                    if (!NavMesh.SamplePosition(p, out var hit, .3f, NavMesh.AllAreas) || Mathf.Abs(hit.position.y - feet.y) > .4f) continue;
                    if (!Inside(hit.position, out _, Room)) return hit.position;
                }
            return null;
        }

        /// <summary>
        /// A navmesh route made safe: each leg that would go into something goes round it on a grid of the floor instead
        /// (only where the route's on one level); null if one can't.
        /// </summary>
        private static List<Vector3> Checked(List<Vector3> legs, out string why)
        {
            why = null;
            var safe = new List<Vector3> { legs[0] };
            for (int i = 1; i < legs.Count; i++)
            {
                Vector3 a = safe[safe.Count - 1], b = legs[i];
                if (!Blocked(a, b, out var at, out string what)) { safe.Add(b); continue; }
                var round = Mathf.Abs(a.y - b.y) < .35f ? Round(a, b) : null;
                if (round == null) { why = $"{what} at {at:F1}"; return null; }
                detours++;
                safe.AddRange(round.Skip(1));
            }
            return safe;
        }

        // A* on a 0.35 m grid of the floor around the leg, then the corners pulled tight (each leg checked again).
        private static List<Vector3> Round(Vector3 a, Vector3 b)
        {
            const float Cell = .35f;
            const int MostLooks = 2500;
            float y = a.y;
            Vector3 lo = Vector3.Min(a, b) - new Vector3(6f, 0f, 6f), hi = Vector3.Max(a, b) + new Vector3(6f, 0f, 6f);
            int w = Mathf.CeilToInt((hi.x - lo.x) / Cell) + 1, d = Mathf.CeilToInt((hi.z - lo.z) / Cell) + 1;
            Vector3 Point(int x, int z) => new Vector3(lo.x + x * Cell, y, lo.z + z * Cell);
            var free = new Dictionary<int, bool>();
            bool Free(int x, int z)
            {
                if (x < 0 || z < 0 || x >= w || z >= d) return false;
                int key = x * d + z;
                if (free.TryGetValue(key, out bool f)) return f;
                var p = Point(x, z);
                f = Physics.Raycast(p + Vector3.up * .45f, Vector3.down, .9f, Solid, QueryTriggerInteraction.Ignore) && !Inside(p, out _);
                free[key] = f;
                return f;
            }
            (int, int) CellOf(Vector3 p) => (Mathf.Clamp(Mathf.RoundToInt((p.x - lo.x) / Cell), 0, w - 1), Mathf.Clamp(Mathf.RoundToInt((p.z - lo.z) / Cell), 0, d - 1));
            var (sx, sz) = CellOf(a);
            var (gx, gz) = CellOf(b);
            var open = new SortedSet<(float F, int Key)>();
            var cost = new Dictionary<int, float> { [sx * d + sz] = 0f };
            var from = new Dictionary<int, int>();
            float H(int x, int z) => Mathf.Sqrt((x - gx) * (x - gx) + (z - gz) * (z - gz));
            open.Add((H(sx, sz), sx * d + sz));
            int looks = 0, goal = gx * d + gz;
            bool found = false;
            while (open.Count > 0 && looks++ < MostLooks)
            {
                var best = open.Min;
                open.Remove(best);
                int cx = best.Key / d, cz = best.Key % d;
                if (best.Key == goal) { found = true; break; }
                float here = cost[best.Key];
                for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        int nx = cx + dx, nz = cz + dz, key = nx * d + nz;
                        if (key != goal && !Free(nx, nz)) continue;
                        // Not across a corner: both cells beside a diagonal step are free too.
                        if (dx != 0 && dz != 0 && (!Free(cx + dx, cz) || !Free(cx, cz + dz))) continue;
                        float c = here + (dx != 0 && dz != 0 ? 1.414f : 1f);
                        if (cost.TryGetValue(key, out float had) && had <= c) continue;
                        if (had > 0f) open.Remove((had + H(nx, nz), key));
                        cost[key] = c;
                        from[key] = best.Key;
                        open.Add((c + H(nx, nz), key));
                    }
            }
            if (!found) return null;
            var cells = new List<Vector3>();
            for (int k = goal; ; k = from[k])
            {
                cells.Add(k == goal ? b : Point(k / d, k % d));
                if (!from.ContainsKey(k)) break;
            }
            cells[cells.Count - 1] = a;
            cells.Reverse();
            // Pulled tight: from each corner, straight to the furthest one it can walk to.
            var tight = new List<Vector3> { a };
            int at = 0;
            while (at < cells.Count - 1)
            {
                int next = at + 1;
                for (int j = cells.Count - 1; j > at + 1; j--)
                    if (!Blocked(cells[at], cells[j], out _, out _)) { next = j; break; }
                tight.Add(cells[next]);
                at = next;
            }
            return tight;
        }

        /// <summary>For the trace's status line.</summary>
        internal static string Gauge()
        {
            if (mates.Count == 0 && walls == 0) return null;
            int going = 0;
            foreach (var m in mates) if (m != null && m.Walking) going++;
            return $"{mates.Count} in the hideout, {going} walking; {walls} stopped at a wall, {refused} ways refused, {detours} detours";
        }

        // On the model's animator: how far its walk moves it each frame, for its holder to be moved by (it isn't moved itself).
        private sealed class RootMotion : MonoBehaviour
        {
            public RootMotion(System.IntPtr pointer) : base(pointer) { }

            internal Mate Mate;
            private Animator animator;

            private void OnAnimatorMove()
            {
                if (Mate == null) return;
                if (animator == null) animator = GetComponent<Animator>();
                Vector3 d = animator.deltaPosition;
                Mate.RootStep += new Vector2(d.x, d.z).magnitude;
                Mate.RootAt = Time.time;
            }
        }

        private static readonly int Speed = Animator.StringToHash("Speed"), DirectX = Animator.StringToHash("Direct_X"), DirectY = Animator.StringToHash("Direct_Y"),
            Level = Animator.StringToHash("Level"), Inert = Animator.StringToHash("Inert"), Fidget = Animator.StringToHash("UI_RandomTransition");

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        // How far a point is from the way between two others, along the floor.
        private static float Across(Vector3 point, Vector3 a, Vector3 b)
        {
            Vector2 p = new Vector2(point.x, point.z), from = new Vector2(a.x, a.z), to = new Vector2(b.x, b.z);
            Vector2 along = to - from;
            float t = along.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - from, along) / along.sqrMagnitude);
            return Vector2.Distance(p, from + along * t);
        }

        // Whether a way goes through a locked door (which they'd walk through, or stand at).
        private static bool ThroughLocked(Vector3[] corners)
        {
            foreach (var door in doors)
            {
                if (door == null || door.DoorState != EDoorState.Locked || !middles.TryGetValue(door, out var middle)) continue;
                for (int i = 1; i < corners.Length; i++)
                    if (Across(middle, corners[i - 1], corners[i]) < .7f) return true;
            }
            return false;
        }

        /// <summary>Every frame: once a visit to the hideout, a few seconds in, your teammates are put in the Barracks.</summary>
        internal static void Update()
        {
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (!Interop.IsHideout(world) || world.MainPlayer == null) { visited = null; return; }
            if (world != visited)
            {
                visited = world;
                started = false;
                startAt = Time.unscaledTime + SettleSeconds;
            }
            // The doors now and then: a room built while you're here brings its own.
            if (started && root != null && Time.unscaledTime >= nextDoors) FindDoors();
            if (started && !mustering && SiegeCompat.PitInstalled && Time.unscaledTime >= nextRoll && rolling == null) { nextRoll = Time.unscaledTime + RollEvery; rolling = Task.Run(() => RequestHandler.GetJson("/singleplayer/pitfireteam/teammates")); }
            if (rolling != null && rolling.IsCompleted) { var got = rolling; rolling = null; Dismiss(got); }
            if (started || Time.unscaledTime < startAt) return;
            started = true;
            Plugin.Instance.StartCoroutine(Mustering());
        }

        // Whether a muster's under way, and the teammates the last one was given (or the roll last saw): one hired since
        // (PIT's recruiting is in the hideout too) has them all mustered again.
        private static bool mustering, listed;
        private static HashSet<string> asked = new HashSet<string>();

        private static IEnumerator Mustering()
        {
            mustering = true;
            try { yield return Muster(); }
            finally { mustering = false; }
        }

        // PIT's list asked for again now and then (off the main thread): anyone removed from the squad since you came in is
        // taken out of the hideout. They stayed until you'd been out of the hideout and back.
        private const float RollEvery = 4f;
        private static float nextRoll;
        private static Task<string> rolling;

        private static void Dismiss(Task<string> got)
        {
            if (!SiegeCompat.PitAnswered(got)) return;
            HashSet<string> still;
            try { still = new HashSet<string>(Teammates(got.Result).Select(t => t.Aid)); }
            catch (Exception) { return; }
            // Someone hired while you're here: everyone mustered again (they weren't till you'd left the hideout and come back,
            // or not at all in the shared hideout: a player's report).
            // (Only once a muster's had the list this visit: without a Barracks there's none, and everyone looked newly hired.)
            if (listed && still.Any(a => !asked.Contains(a)))
            {
                Plugin.Log.LogInfo($"[crew] {still.Count(a => !asked.Contains(a))} teammates hired since you came in: they come to the Barracks.");
                asked = still;
                if (!mustering) Plugin.Instance.StartCoroutine(Mustering());
                return;
            }
            asked = still;
            if (root == null) return;
            foreach (var m in mates.ToList())
            {
                if (m == null || string.IsNullOrEmpty(m.Aid) || still.Contains(m.Aid)) continue;
                Plugin.Log.LogInfo($"[crew] {m.Name} isn't one of your teammates any more: gone from the hideout.");
                mates.Remove(m);
                Object.Destroy(m.gameObject);
            }
        }

        private static void FindDoors()
        {
            // A whole-scene search (50-75 ms): seldom. A room built while you're here is rare, and brings its doorway open.
            nextDoors = Time.unscaledTime + 120f;
            doors.Clear();
            foreach (var door in Object.FindObjectsOfType<Door>())
            {
                if (door == null || !door.gameObject.activeInHierarchy) continue;
                if (!middles.ContainsKey(door))
                {
                    if (door.DoorState != EDoorState.Shut && door.DoorState != EDoorState.Locked) continue;
                    middles[door] = SiegeBreach.CentreOf(door);
                }
                // Not the way out of the hideout.
                if (Flat(middles[door] - SiegeBreach.Doorway).sqrMagnitude < 2.5f * 2.5f) continue;
                doors.Add(door);
            }
            foreach (var gone in middles.Keys.Where(d => d == null).ToList()) middles.Remove(gone);
        }

        // Where there is to go: in front of each area that's built (looking at it), and the middle of each room.
        private static void FindSights()
        {
            sights.Clear();
            var levels = HideoutCopy.OwnLevels();
            foreach (var area in Object.FindObjectsOfType<HideoutArea>())
            {
                var type = area?.AreaTemplate?.Type;
                if (type == null || type == SiegeAreas.Barracks) continue;
                if (!levels.TryGetValue(type.Value, out int level) || level < 1) continue;
                Vector3 middle = Middle(area);
                if (!NavMesh.SamplePosition(middle, out var stand, 3f, NavMesh.AllAreas)) continue;
                if (Flat(stand.position - SiegeBreach.Doorway).sqrMagnitude < 3f * 3f) continue;
                sights.Add((stand.position, middle));
            }
            foreach (var room in SiegeRooms.Shapes())
            {
                if (room.Name != null && room.Name.IndexOf("tunnel", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                var m = (room.Min + room.Max) / 2f;
                var middle = new Vector3(m.x, room.Floor, m.y);
                if (!NavMesh.SamplePosition(middle, out var stand, 3f, NavMesh.AllAreas)) continue;
                var r = UnityEngine.Random.insideUnitCircle.normalized * 3f;
                sights.Add((stand.position, stand.position + new Vector3(r.x, 0f, r.y)));
            }
        }

        // The middle of what an area shows, or where it stands if it shows nothing.
        private static Vector3 Middle(HideoutArea area)
        {
            Bounds? all = null;
            foreach (var r in area.GetComponentsInChildren<Renderer>())
            {
                if (r == null || !r.enabled || r.bounds.size.x > 14f || r.bounds.size.z > 14f) continue;
                if (all.HasValue) { var b = all.Value; b.Encapsulate(r.bounds); all = b; }
                else all = r.bounds;
            }
            return all.HasValue && all.Value.size.x < 20f && all.Value.size.z < 20f ? all.Value.center : area.transform.position;
        }

        // Which muster is the current one: one still dressing teammates from a visit before gives up.
        private static int musters;

        private static IEnumerator Muster()
        {
            int mine = ++musters;
            listed = false;
            if (root != null) Object.Destroy(root);
            mates.Clear();
            passable.Clear();
            walls = refused = detours = 0;
            HideoutCopy.OwnLevels().TryGetValue(SiegeAreas.Barracks, out int level);
            var room = level >= 1 ? SiegeAreas.ShapeHere(SiegeAreas.Barracks) : null;
            if (room == null) yield break;
            var spots = SiegeFurnish.Spots(SiegeAreas.Barracks, room);
            if (spots.Count == 0 || !SiegeCompat.PitInstalled) yield break;
            List<(string Aid, string Name)> list;
            // PIT's answers fetched off the main thread (each was a stall of tens of milliseconds as the hideout opened).
            var asking = Task.Run(() => RequestHandler.GetJson("/singleplayer/pitfireteam/teammates"));
            while (!asking.IsCompleted) yield return null;
            if (mine != musters || !SiegeCompat.PitAnswered(asking)) yield break;
            try { list = Teammates(asking.Result); }
            catch (Exception e) { Plugin.Log.LogInfo("[crew] No PIT Fireteams teammates to put in the Barracks: " + (e.GetBaseException().Message)); yield break; }
            asked = new HashSet<string>(list.Select(t => t.Aid));
            listed = true;
            if (list.Count == 0) yield break;
            bunks.Clear();
            foreach (var (at, facing) in spots) bunks.Add((at, at + facing * 2f));
            try { FindSights(); FindDoors(); }
            catch (Exception e) { Plugin.Log.LogWarning("[crew] Couldn't find the hideout's places and doors: " + e.Message); }
            root = new GameObject("Hideout Siege crew");
            // In the hideout's scene, so it goes when the hideout does.
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, room.Root.gameObject.scene);
            int shown = 0;
            for (int i = 0; i < list.Count && i < spots.Count; i++)
            {
                if (root == null || mine != musters) yield break;
                PlayerVisualRepresentation look;
                string aid = list[i].Aid;
                var profile = Task.Run(() => RequestHandler.PostJson("/singleplayer/pitfireteam/teammate/profile", new JsonObject { ["accountId"] = aid }.ToJsonString()));
                while (!profile.IsCompleted) yield return null;
                if (root == null || mine != musters) yield break;
                try { look = Look(profile.Result); }
                catch (Exception e) { Plugin.Log.LogWarning($"[crew] Couldn't get {list[i].Name}'s profile from PIT Fireteams: {e.Message}"); continue; }
                if (look == null || look.IsEmpty()) continue;
                var (at, facing) = spots[i];
                var holder = new GameObject("Hideout Siege teammate " + list[i].Name);
                holder.transform.SetParent(root.transform, false);
                // The game's model faces back along its holder (as it faces the camera on the profile screen).
                holder.transform.SetPositionAndRotation(at, Quaternion.LookRotation(-facing));
                var mate = holder.AddComponent<Mate>();
                mate.Name = list[i].Name;
                mate.Aid = aid;
                mate.Bunk = i;
                mate.Target = at;
                mate.Loader = new EFT.UI.PlayerModelLoader();
                Task loading;
                try
                {
                    loading = mate.Loader.Load(look, null, 0f, ThirdPersonCustomizationFilter.Default, null, Il2CppSystem.Threading.CancellationToken.None, Vector3.zero, holder.transform, 0, true).AsManaged();
                }
                catch (Exception e) { Plugin.Log.LogWarning($"[crew] Couldn't dress {list[i].Name}: {e.Message}"); Object.Destroy(holder); continue; }
                float giveUp = Time.unscaledTime + 30f;
                while (!loading.IsCompleted && Time.unscaledTime < giveUp) yield return null;
                if (mine != musters) { if (holder != null) Object.Destroy(holder); yield break; }
                if (loading.IsFaulted || !loading.IsCompleted || holder == null)
                {
                    Plugin.Log.LogWarning($"[crew] Couldn't dress {list[i].Name}: {loading.Exception?.GetBaseException().Message ?? "it took too long"}");
                    if (holder != null) Object.Destroy(holder);
                    continue;
                }
                mates.Add(mate);
                mate.Wanders = true;
                shown++;
            }
            Plugin.Log.LogInfo($"[crew] {shown} of your {list.Count} PIT Fireteams teammates live in the Barracks in the {room.Name}" + (list.Count > spots.Count ? $" (there's room for {spots.Count})" : "")
                + $", and get about {sights.Count} places in the hideout through {doors.Count} doors.");
        }

        // The teammates you've recruited, as PIT Fireteams lists them: their account ids and names.
        private static List<(string Aid, string Name)> Teammates(string answer)
        {
            var json = Json.Parse(answer ?? "[]");
            var list = json as JsonArray ?? (json as JsonObject)?["data"] as JsonArray;
            var found = new List<(string, string)>();
            foreach (var t in list ?? new JsonArray())
            {
                if (!(t is JsonObject)) continue;
                string aid = t["Aid"]?.ToString();
                string name = t["Info"]?["Nickname"]?.ToString() ?? "teammate";
                if (!string.IsNullOrEmpty(aid)) found.Add((aid, name));
            }
            return found;
        }

        // How one looks: PIT gives the teammate's profile as the game's "view another player" profile; only the parts a
        // body needs are made from it (its name and side, its clothes, its gear).
        private static PlayerVisualRepresentation Look(string got)
        {
            var answer = Json.Parse(got ?? "{}");
            var data = answer is JsonObject && answer["data"] != null ? answer["data"] : answer;
            if (!(data is JsonObject)) throw new Exception((answer as JsonObject)?["errmsg"]?.ToString() ?? "no profile");
            var profile = data.ToString().ParseJsonTo<OtherPlayerProfileDescriptor>();
            if (profile?.Info == null || profile.Customization == null || profile.Equipment == null) return null;
            var info = new JsonType.PlayerInfo { Nickname = profile.Info.Nickname, Side = profile.Info.Side };
            var equipment = profile.Equipment.ToEquipment();
            // At home their guns are put away: nothing in their hands, so they stand as the profile screen shows someone with
            // none (hands down), not holding a gun up wherever they go.
            foreach (var slot in new[] { EFT.InventoryLogic.EquipmentSlot.FirstPrimaryWeapon, EFT.InventoryLogic.EquipmentSlot.SecondPrimaryWeapon, EFT.InventoryLogic.EquipmentSlot.Holster, EFT.InventoryLogic.EquipmentSlot.Scabbard })
                try { equipment.GetSlot(slot)?.RemoveItemWithoutRestrictions(); }
                catch (Exception) { }
            return new PlayerVisualRepresentation(info, new BodyCustomization(profile.Customization), equipment);
        }
    }
}
