using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace HideoutSiege
{
    /// <summary>The Performance settings all at once: as measured (Balanced), more for slower machines (Fast), none of it
    /// (Off), or as you've set them yourself (Custom).</summary>
    public enum SiegeLeanPreset { Balanced, Fast, Off, Custom }

    /// <summary>
    /// Drawing less in a siege, where it can't be seen. Measured 2026-12-05 at 2560x1440 (dev/Bench.cs): the frame was
    /// almost all the game drawing the hideout (7,000 to 9,300 batches, 6,000 to 7,700 shadow casters, 8 to 10 million
    /// triangles: 17 to 21 ms, against 6 ms with the world's camera off), the mod itself 0.1 ms and the AI 0.3. The game's
    /// own culling doesn't know the rooms and things added since its hideout was made (Hideout Extensions' rooms, Hideout
    /// Interiors' decorations, the siege's furniture), so everything in them is drawn through the walls, and every little
    /// thing casts a shadow from every light near it. So, in a siege only and in each game for itself:
    ///  - Small things (under a metre across) cast no shadow: a can's or a bottle's shadow is never noticed in a fight.
    ///  - Only the lights nearest you cast shadows, those whose light is in view first. Each light's shadow draws everything
    ///    near it again (a point light six times over): with the power cut by a saboteur the same siege ran at 100 to 109
    ///    fps instead of 50. This alone took the five spots measured from 41-71 fps to 76-94. Lights that come later (an
    ///    attacker's torch) are found every two seconds and kept to the same rule.
    ///  - Small things far from you aren't drawn: the smaller, the nearer they stop (a cup at 15 m, a box at 25, with the
    ///    default 25 m).
    ///  - The dead and what's dropped (each body is about 160 more batches, and they pile up wave by wave) cast no shadow,
    ///    and what you can't see (round a corner, in another room) and isn't close isn't drawn.
    ///  - Props out of sight (fans, the generator, machines) don't move their parts.
    ///  - A reflection the game draws again every frame is drawn once, and again in each break.
    ///  - Optionally, less detail at a distance (the game's LOD bias capped).
    /// What isn't drawn for your view still is for the other cameras: the monitors, the camera view, the camera being
    /// placed, the stills. Each is a setting under Performance (with presets), and all of it goes back as it was when the
    /// siege ends or a setting's turned off. Finding everything is spread over several frames, and done again only in a
    /// calm moment (preparing, a break): never as a fight starts.
    /// </summary>
    internal static class SiegeLean
    {
        // A thing this small across (its bounds' diagonal) casts no shadow; this small is drawn only so far away.
        private const float NoShadowUnder = 1f, CullUnder = 1.2f;
        // While preparing or in a break, everything's looked for again this often (defences rebuilt, things moved).
        private const float CalmRescan = 15f;
        // Each frame of a look round: at most this many new renderers sorted, this many looked at.
        private const int NewEachFrame = 600, LookEachFrame = 6000;

        private static GameWorld world;
        private static float nextLook, nextScan, nextLights;
        private static SiegePhase lastPhase = SiegePhase.None;
        private static bool scannedOnce;
        /// <summary>For the benchmark: everything as the game had it, whatever the settings say.</summary>
        internal static bool TestOff;

        private static readonly Dictionary<Renderer, ShadowCastingMode> shadowsOff = new Dictionary<Renderer, ShadowCastingMode>();
        private static readonly HashSet<Renderer> seen = new HashSet<Renderer>();

        internal static void Update()
        {
            // A camera of ours whose drawing didn't finish: everything hidden again.
            if (showingAll) ShowHidden(false);
            bool inSiege = SiegeLauncher.InSiege;
            var now = inSiege ? Singleton<GameWorld>.Instance : null;
            if (now != world)
            {
                Reset();
                world = now;
            }
            if (world == null) return;
            BodySight();
            ScanStep();
            if (Time.unscaledTime < nextLook) return;
            nextLook = Time.unscaledTime + .25f;
            bool off = TestOff;
            var phase = SiegeState.Phase;
            bool entered = phase != lastPhase;
            lastPhase = phase;
            if (phase != SiegePhase.None && phase != SiegePhase.Cinematic)
            {
                // The first look as soon as there's something to see; after that only while preparing or in a break, as it
                // starts and now and then: finding everything costs a few milliseconds' frame, never as a fight starts.
                bool calm = phase == SiegePhase.Prep || phase == SiegePhase.Intermission;
                if (!scannedOnce || (calm && (entered || Time.unscaledTime >= nextScan)))
                {
                    scannedOnce = true;
                    nextScan = Time.unscaledTime + CalmRescan;
                    StartScan();
                }
            }
            if (Time.unscaledTime >= nextLights)
            {
                nextLights = Time.unscaledTime + 2f;
                FindLights();
            }
            Shadows(!off && Plugin.LeanShadows.Value);
            Lights(off ? 0 : Plugin.LeanLights.Value);
            Distance(off ? 0f : Plugin.LeanDistance.Value);
            Bodies(!off && Plugin.LeanBodies.Value);
            Quality(off ? 0f : Plugin.LeanDetail.Value);
            Animators(!off && Plugin.LeanAnimators.Value);
            Reflections(!off && Plugin.LeanReflections.Value);
        }

        // ---- what's in the scene -------------------------------------------------------------------------------------

        private static readonly List<Renderer> small = new List<Renderer>();
        private static readonly List<float> sizes = new List<float>();
        private static readonly List<Light> lamps = new List<Light>();
        private static readonly HashSet<Light> lampSet = new HashSet<Light>();

        // The renderers found and still to sort, how far through them, what that's cost so far.
        private static MeshRenderer[] pending;
        private static int pendingAt, pendingNew, pendingFrames;
        private static float scanTook;

        // Every renderer, light, prop's animation and reflection there is: the renderers are sorted over the next frames
        // (only what's new since the last look), the rest at once (there are few).
        private static void StartScan()
        {
            float started = Time.realtimeSinceStartup;
            try
            {
                pending = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
                pendingAt = 0;
                pendingNew = 0;
                pendingFrames = 0;
                FindLights();
                FindAnimators();
                FindProbes();
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Lean: looking round: " + e.Message); pending = null; }
            scanTook = (Time.realtimeSinceStartup - started) * 1000f;
        }

        // Each frame of a look round: the next of the renderers found, sorted.
        private static void ScanStep()
        {
            if (pending == null) return;
            float started = Time.realtimeSinceStartup;
            int added = 0, looked = 0;
            try
            {
                for (; pendingAt < pending.Length && added < NewEachFrame && looked < LookEachFrame; pendingAt++, looked++)
                {
                    var r = pending[pendingAt];
                    if (r == null || !seen.Add(r)) continue;
                    added++;
                    if (!r.enabled || r.forceRenderingOff || !r.gameObject.activeInHierarchy) continue;
                    // Anyone's body and kit, things that move about (loot, a door's leaf) and what the siege draws itself: left to the game.
                    float size = r.bounds.size.magnitude;
                    if (size >= Mathf.Max(NoShadowUnder, CullUnder) || size <= 0f) continue;
                    if (r.transform.root.GetComponent<Player>() != null || r.GetComponentInParent<Door>() != null) continue;
                    var body = r.GetComponentInParent<Rigidbody>();
                    if (body != null && !body.isKinematic) continue;
                    // Nor any item's model (a gun on a rack, its parts and rounds, anything lying on the floor, settled or
                    // not): the game hands the same models out again from its pool, and one taken for the gun in your
                    // hands kept the place and the hiding it had here, so your gun went missing as you turned.
                    if (Pooled(r)) continue;
                    small.Add(r);
                    sizes.Add(size);
                    pendingNew++;
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Lean: sorting what's there: " + e.Message); pendingAt = pending.Length; }
            pendingFrames++;
            scanTook += (Time.realtimeSinceStartup - started) * 1000f;
            if (pendingAt < pending.Length) return;
            pending = null;
            if (group != null) RebuildGroup();
            Plugin.Log.LogInfo($"[siege] Lean: {small.Count} small things ({pendingNew} new), {lamps.Count} lights with shadows, {props.Count} props' animation stopped out of sight, "
                + $"{probes.Count} reflections drawn once; {scanTook:F0} ms over {pendingFrames} frames.");
        }

        private static bool Pooled(Renderer r)
        {
            if (r.GetComponentInParent<LootItem>() != null || r.GetComponentInParent<WeaponPrefab>() != null) return true;
            var pooled = r.GetComponentInParent<EFT.AssetsManager.AssetPoolObject>();
            return pooled is EFT.AssetsManager.WeaponModPoolObject || pooled is EFT.AssetsManager.AmmoPoolObject;
        }

        // ---- small things cast no shadow ----------------------------------------------------------------------------------

        // How far down the list of small things the shadows have been taken off (new ones are added at its end).
        private static int shadowsDone;

        private static void Shadows(bool on)
        {
            if (on)
            {
                for (; shadowsDone < small.Count; shadowsDone++)
                {
                    var r = small[shadowsDone];
                    if (r == null || sizes[shadowsDone] >= NoShadowUnder || r.shadowCastingMode != ShadowCastingMode.On) continue;
                    shadowsOff[r] = r.shadowCastingMode;
                    r.shadowCastingMode = ShadowCastingMode.Off;
                }
                return;
            }
            if (shadowsDone == 0) return;
            shadowsDone = 0;
            foreach (var pair in shadowsOff) if (pair.Key != null) pair.Key.shadowCastingMode = pair.Value;
            shadowsOff.Clear();
        }

        // ---- only the nearest lights cast shadows ---------------------------------------------------------------------------

        private static readonly Dictionary<Light, LightShadows> lightsOff = new Dictionary<Light, LightShadows>();
        // A light whose reach ends further from you than this casts no shadow, however few are nearer.
        private const float LightShadowsWithin = 8f;
        private static readonly List<(Light Light, float Far)> byDistance = new List<(Light, float)>();

        // Lights with shadows (the ones found before, now and then, and any that have come since: an attacker's torch).
        private static void FindLights()
        {
            try
            {
                foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                    if (l != null && (l.type == LightType.Point || l.type == LightType.Spot) && l.shadows != LightShadows.None && lampSet.Add(l)) lamps.Add(l);
                // Gone with whoever carried them.
                if (lamps.RemoveAll(l => l == null) > 0)
                {
                    lampSet.RemoveWhere(l => l == null);
                    var gone = new List<Light>();
                    foreach (var l in lightsOff.Keys) if (l == null) gone.Add(l);
                    foreach (var l in gone) lightsOff.Remove(l);
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Lean: lights: " + e.Message); }
        }

        // A light that has its shadow keeps it until another is this much nearer, and past LightShadowsWithin by this much:
        // walking along, two lights about as near don't swap back and forth.
        private const float LightShadowsHold = 1.5f;

        private static void Lights(int keep)
        {
            if (keep <= 0)
            {
                if (lightsOff.Count == 0) return;
                foreach (var pair in lightsOff) if (pair.Key != null) pair.Key.shadows = pair.Value;
                lightsOff.Clear();
                return;
            }
            var eye = Eye();
            if (eye == null) return;
            Vector3 at = eye.position;
            byDistance.Clear();
            foreach (var l in lamps)
            {
                if (l == null) continue;
                // How far from its light's reach: one whose light reaches you is as near as can be. Only where you are
                // counts, not where you're looking: picking those in view first (2026-12-05) swapped lights' shadows on and
                // off as you turned, and the rooms flickered with every quick look round. One behind you costs nothing to
                // keep (the game draws no shadow for a light nowhere in view).
                float far = Mathf.Max(0f, Vector3.Distance(l.transform.position, at) - l.range);
                if (!lightsOff.ContainsKey(l)) far -= LightShadowsHold;
                byDistance.Add((l, far));
            }
            byDistance.Sort((a, b) => a.Far.CompareTo(b.Far));
            int kept = 0;
            for (int i = 0; i < byDistance.Count; i++)
            {
                var l = byDistance[i].Light;
                // A light that's off (the power cut, a broken lamp) doesn't take one of the places.
                bool shadowed = kept < keep && l.isActiveAndEnabled && l.intensity > 0f && byDistance[i].Far < LightShadowsWithin;
                if (shadowed)
                {
                    kept++;
                    if (lightsOff.TryGetValue(l, out var was)) { l.shadows = was; lightsOff.Remove(l); }
                }
                else if (!lightsOff.ContainsKey(l) && l.shadows != LightShadows.None)
                {
                    lightsOff[l] = l.shadows;
                    l.shadows = LightShadows.None;
                }
            }
        }

        // ---- small things far away aren't drawn -------------------------------------------------------------------------------

        private static CullingGroup group;
        private static BoundingSphere[] spheres = new BoundingSphere[0];
        private static Renderer[] culled = new Renderer[0];
        private static int[] band = new int[0];
        private static readonly HashSet<Renderer> hidden = new HashSet<Renderer>();
        private static float groupWithin;
        private static Camera groupCamera;

        private static void Distance(float within)
        {
            if (within <= 0f)
            {
                DropGroup();
                return;
            }
            var eye = Eye();
            var camera = eye != null ? eye.GetComponent<Camera>() : null;
            if (camera == null) return;
            if (group == null || !Mathf.Approximately(groupWithin, within) || groupCamera != camera)
            {
                DropGroup();
                groupWithin = within;
                groupCamera = camera;
                group = new CullingGroup { targetCamera = camera };
                group.SetDistanceReferencePoint(camera.transform);
                group.SetBoundingDistances(new[] { within * .6f, within });
                group.onStateChanged = (System.Action<CullingGroupEvent>)Changed;
                RebuildGroup();
            }
            HiddenMoved();
            if (fullPassAt >= 0f && Time.unscaledTime >= fullPassAt)
            {
                fullPassAt = -1f;
                for (int i = 0; i < groupCount; i++) Show(i, group.GetDistance(i));
                if (!reported && pending == null)
                {
                    reported = true;
                    Plugin.Log.LogInfo($"[siege] Lean: {hidden.Count} of {groupCount} small things too far to draw, {shadowsOff.Count} small things' shadows off, {lightsOff.Count} of {lamps.Count} lights' shadows off.");
                }
            }
        }

        private static bool reported;

        // Every small thing, its sphere, and how far off it's no longer drawn: a cup at the first band, a box at the
        // second, a chair at the third.
        private static void RebuildGroup()
        {
            int n = small.Count;
            if (spheres.Length < n) { spheres = new BoundingSphere[n]; culled = new Renderer[n]; band = new int[n]; }
            int k = 0;
            for (int i = 0; i < n; i++)
            {
                var r = small[i];
                if (r == null || sizes[i] >= CullUnder) continue;
                // Since become someone's (in their hands): left to the game.
                if (r.transform.root.GetComponent<Player>() != null) { Unhide(r); continue; }
                spheres[k] = new BoundingSphere(r.bounds.center, sizes[i] * .5f);
                culled[k] = r;
                placedAt[r] = spheres[k].position;
                // A cup goes at the first distance, a box at the second.
                band[k] = sizes[i] < .5f ? 1 : 2;
                k++;
            }
            group.SetBoundingSpheres(spheres);
            group.SetBoundingSphereCount(k);
            groupCount = k;
            // Once the group's had a frame to place them all: each one's band then, without waiting for it to change (a
            // slot's last band can be another thing's from before the rebuild).
            fullPassAt = Time.unscaledTime + .1f;
        }

        private static int groupCount;
        private static float fullPassAt = -1f;

        private static void Changed(CullingGroupEvent e)
        {
            if (e.index < groupCount) Show(e.index, e.currentDistance);
        }

        private static void Show(int i, int distance)
        {
            var r = culled[i];
            if (r == null) return;
            bool hide = distance >= band[i];
            if (hide)
            {
                // Its sphere is where it was found: one that's moved since (taken up, or the game's pool has handed its
                // model out again, into someone's hands) is no longer judged by it, and is out of the group for good.
                if (Moved(r)) { culled[i] = null; Unhide(r); return; }
                if (!hidden.Contains(r) && !r.forceRenderingOff) { hidden.Add(r); r.forceRenderingOff = true; }
            }
            else if (hidden.Remove(r)) r.forceRenderingOff = false;
        }

        // Where each small thing was when its sphere was made.
        private static readonly Dictionary<Renderer, Vector3> placedAt = new Dictionary<Renderer, Vector3>();
        private static readonly List<Renderer> movedOff = new List<Renderer>();
        private static float nextMovedLook;

        private static bool Moved(Renderer r)
        {
            if (!placedAt.TryGetValue(r, out var was)) return false;
            if ((r.bounds.center - was).sqrMagnitude > .3f * .3f) return true;
            return r.transform.root.GetComponent<Player>() != null;
        }

        private static void Unhide(Renderer r)
        {
            if (hidden.Remove(r) && r != null) r.forceRenderingOff = false;
        }

        // Now and then, everything hidden: one that's moved since it was hidden is drawn again (and left to the game).
        private static void HiddenMoved()
        {
            if (hidden.Count == 0 || Time.unscaledTime < nextMovedLook) return;
            nextMovedLook = Time.unscaledTime + .25f;
            movedOff.Clear();
            foreach (var r in hidden) if (r == null || Moved(r)) movedOff.Add(r);
            if (movedOff.Count == 0) return;
            foreach (var r in movedOff) Unhide(r);
            for (int i = 0; i < groupCount; i++) if (culled[i] != null && movedOff.Contains(culled[i])) culled[i] = null;
            hidden.RemoveWhere(r => r == null);
        }

        private static void DropGroup()
        {
            if (group != null) { group.onStateChanged = null; group.Dispose(); group = null; }
            foreach (var r in hidden) if (r != null) r.forceRenderingOff = false;
            hidden.Clear();
            placedAt.Clear();
            groupCamera = null;
            groupCount = 0;
            fullPassAt = -1f;
        }

        // ---- the dead, and what's dropped ------------------------------------------------------------------------------------

        private sealed class Lying
        {
            internal LootItem Item;
            internal Renderer[] Parts;
            // Exactly what was switched off, so it's exactly that which comes back.
            internal readonly List<Renderer> Off = new List<Renderer>();
            internal Bounds Box;
            internal float NextBox;
            internal bool Hidden;
            // Looks in a row that found it out of sight: hidden only after a few.
            internal int Unseen;
        }

        private static readonly List<Lying> lying = new List<Lying>();
        private static readonly HashSet<LootItem> known = new HashSet<LootItem>();
        private static float nextBodyLook, nextBodySight;
        private static bool bodiesOn;
        // Always drawn this near; out of sight this many looks in a row (.15 s apart) before it's hidden.
        private const float BodyAlwaysWithin = 12f;
        private const int UnseenLooks = 4;

        private static void Bodies(bool on)
        {
            if (!on)
            {
                if (!bodiesOn) return;
                bodiesOn = false;
                foreach (var b in lying) Unhide(b);
                return;
            }
            bodiesOn = true;
            // New ones, now and then: each goes without a shadow from the start. A body, and anything else lying on the
            // floor (the gun he dropped, what's been thrown down).
            if (Time.unscaledTime >= nextBodyLook)
            {
                nextBodyLook = Time.unscaledTime + 1f;
                try
                {
                    foreach (var item in world.LootList)
                    {
                        if (!(item is LootItem loot) || loot == null || !known.Add(loot)) continue;
                        // A sentry is the game's loot too: never hidden, and its shadow's its own (hiding it read as it vanishing).
                        if (loot is StationaryWeapon) continue;
                        var parts = loot.GetComponentsInChildren<Renderer>(true);
                        foreach (var r in parts) if (r != null && r.shadowCastingMode == ShadowCastingMode.On) r.shadowCastingMode = ShadowCastingMode.Off;
                        // The dead themselves are always drawn: hiding them drew bodies in pieces, then a dead teammate's
                        // gun hung in the air with no body under it (2026-12-13). Only their shadows go.
                        if (loot is Corpse) continue;
                        lying.Add(new Lying { Item = loot, Parts = parts });
                    }
                }
                catch (Exception e) { Plugin.Log.LogWarning("[siege] Lean: bodies: " + e.Message); nextBodyLook = Time.unscaledTime + 10f; }
            }
        }

        // Several times a second, from Update's quick path: each body (or dropped thing) in sight, or close, is drawn; the rest aren't.
        private static void BodySight()
        {
            if (!bodiesOn || lying.Count == 0 || Time.unscaledTime < nextBodySight) return;
            nextBodySight = Time.unscaledTime + .15f;
            var eye = Eye();
            if (eye == null) return;
            Vector3 from = eye.position;
            int mask = LayersMaskController.HighPolyWithTerrainMask;
            for (int i = lying.Count - 1; i >= 0; i--)
            {
                var b = lying[i];
                // Picked up, or gone with the siege.
                if (b.Item == null) { lying.RemoveAt(i); continue; }
                // Where it lies and what it's made of, now and then: it falls for a while after dying, and a body's parts
                // aren't all there as it's first listed (its kit comes after, PIT changes a mate's gear). Hiding only the
                // parts first found left bodies drawn in pieces (2026-12-13).
                if (Time.unscaledTime >= b.NextBox)
                {
                    b.NextBox = Time.unscaledTime + 2f;
                    try
                    {
                        b.Parts = b.Item.GetComponentsInChildren<Renderer>(true);
                        foreach (var r in b.Parts) if (r != null && r.shadowCastingMode == ShadowCastingMode.On) r.shadowCastingMode = ShadowCastingMode.Off;
                    }
                    catch (Exception) { }
                    if (b.Hidden) { Unhide(b); b.Unseen = 0; }
                    bool any = false;
                    foreach (var r in b.Parts)
                    {
                        if (r == null) continue;
                        if (!any) { b.Box = r.bounds; any = true; }
                        else b.Box.Encapsulate(r.bounds);
                    }
                    if (!any) { lying.RemoveAt(i); continue; }
                }
                Vector3 c = b.Box.center, e = b.Box.extents;
                var near = b.Box;
                near.Expand(.6f);
                bool see = (c - from).sqrMagnitude < BodyAlwaysWithin * BodyAlwaysWithin
                    || Clear(from, c, mask, near) || Clear(from, c + new Vector3(e.x, e.y, e.z) * .8f, mask, near) || Clear(from, c - new Vector3(e.x, -e.y, e.z) * .8f, mask, near)
                    || Clear(from, c + new Vector3(e.x, -e.y * .5f, -e.z) * .8f, mask, near) || Clear(from, c + new Vector3(-e.x, -e.y * .5f, e.z) * .8f, mask, near);
                // Also the place it was listed at (a body's own spot, should its parts' box be off somewhere else).
                if (!see)
                {
                    var at = b.Item.transform.position + Vector3.up * .3f;
                    see = (at - from).sqrMagnitude < BodyAlwaysWithin * BodyAlwaysWithin || Clear(from, at, mask, near);
                }
                if (see) { b.Unseen = 0; Unhide(b); }
                else if (!b.Hidden && ++b.Unseen >= UnseenLooks)
                {
                    b.Hidden = true;
                    b.Off.Clear();
                    foreach (var r in b.Parts)
                        if (r != null && !r.forceRenderingOff) { r.forceRenderingOff = true; b.Off.Add(r); }
                }
            }
        }

        // Nothing in the way, or only the body itself (or what's lying on it).
        private static bool Clear(Vector3 from, Vector3 to, int mask, Bounds body) =>
            !Physics.Linecast(from, to, out var hit, mask, QueryTriggerInteraction.Ignore) || body.Contains(hit.point);

        private static void Unhide(Lying b)
        {
            if (!b.Hidden) return;
            b.Hidden = false;
            foreach (var r in b.Off) if (r != null) r.forceRenderingOff = false;
            b.Off.Clear();
        }

        // ---- the other cameras see everything ---------------------------------------------------------------------------

        /// <summary>
        /// On a camera of the siege's own (the monitors', the camera view, the one being placed, the stills): while it
        /// draws, what's hidden from your view is drawn for it (a room's things far from you, a body round a corner).
        /// </summary>
        internal sealed class SeeAll : MonoBehaviour
        {
            public SeeAll(System.IntPtr pointer) : base(pointer) { }

            private void OnPreCull() => ShowHidden(true);
            private void OnPostRender() => ShowHidden(false);
        }

        private static bool showingAll;

        private static void ShowHidden(bool show)
        {
            if (show == showingAll) return;
            showingAll = show;
            try
            {
                foreach (var r in hidden) if (r != null) r.forceRenderingOff = !show;
                foreach (var b in lying)
                    if (b.Hidden)
                        foreach (var r in b.Off) if (r != null) r.forceRenderingOff = !show;
            }
            catch (Exception) { }
        }

        // ---- props out of sight don't move ----------------------------------------------------------------------------------

        private static readonly List<Animator> props = new List<Animator>();
        private static readonly HashSet<Animator> animatorsSeen = new HashSet<Animator>();
        private static readonly Dictionary<Animator, AnimatorCullingMode> animatorsWere = new Dictionary<Animator, AnimatorCullingMode>();
        private static int animatorsDone;
        private static float nextAnimatorLook;

        // The hideout's moving props (a fan, the generator, a machine), always animated by the game even when nobody can
        // see them. Not anyone's body or kit (the crew, the dogs, the shared hideout's others), not a door, nothing lying
        // about, nothing with a light or a camera on it.
        private static void FindAnimators()
        {
            foreach (var a in Object.FindObjectsByType<Animator>(FindObjectsSortMode.None))
            {
                if (a == null || !animatorsSeen.Add(a) || a.cullingMode != AnimatorCullingMode.AlwaysAnimate) continue;
                if (a.transform.root.GetComponent<Player>() != null) continue;
                if (a.GetComponentInParent<WorldInteractiveObject>() != null || a.GetComponentInParent<LootItem>() != null) continue;
                // No item's model (a gun on a rack has an Animator): the game's pool hands the model out again, into your
                // hands, and a gun whose animation stops when the game thinks it's out of sight is left behind as you turn.
                if (a.GetComponentInParent<WeaponPrefab>() != null || a.GetComponentInParent<EFT.AssetsManager.AssetPoolObject>() != null) continue;
                if (a.GetComponentInChildren<SkinnedMeshRenderer>(true) != null || a.GetComponentInChildren<Camera>(true) != null || a.GetComponentInChildren<Light>(true) != null) continue;
                if (a.GetComponentInChildren<Renderer>() == null) continue;
                props.Add(a);
            }
        }

        // Out of sight, the game still runs them (their sounds and events go on) but doesn't move their parts.
        private static void Animators(bool on)
        {
            if (on)
            {
                for (; animatorsDone < props.Count; animatorsDone++)
                {
                    var a = props[animatorsDone];
                    if (a == null || animatorsWere.ContainsKey(a)) continue;
                    animatorsWere[a] = a.cullingMode;
                    a.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                }
                // One that's since become someone's (picked up, handed out again): animated always, as the game had it.
                if (animatorsWere.Count > 0 && Time.unscaledTime >= nextAnimatorLook)
                {
                    nextAnimatorLook = Time.unscaledTime + 1f;
                    List<Animator> taken = null;
                    foreach (var pair in animatorsWere)
                        if (pair.Key != null && pair.Key.transform.root.GetComponent<Player>() != null) (taken ??= new List<Animator>()).Add(pair.Key);
                    if (taken != null)
                        foreach (var a in taken)
                        {
                            a.cullingMode = animatorsWere[a];
                            animatorsWere.Remove(a);
                        }
                }
                return;
            }
            if (animatorsDone == 0) return;
            animatorsDone = 0;
            foreach (var pair in animatorsWere) if (pair.Key != null) pair.Key.cullingMode = pair.Value;
            animatorsWere.Clear();
        }

        // ---- reflections drawn once ----------------------------------------------------------------------------------------

        private static readonly List<ReflectionProbe> probes = new List<ReflectionProbe>();
        private static readonly HashSet<ReflectionProbe> probeSet = new HashSet<ReflectionProbe>();
        private static readonly Dictionary<ReflectionProbe, ReflectionProbeRefreshMode> probesWere = new Dictionary<ReflectionProbe, ReflectionProbeRefreshMode>();

        // Any reflection the game draws again every frame (it draws the room six times over for it). In each look round,
        // the ones already taken over are drawn again: once a break, say.
        private static void FindProbes()
        {
            foreach (var p in Object.FindObjectsByType<ReflectionProbe>(FindObjectsSortMode.None))
                if (p != null && p.mode == ReflectionProbeMode.Realtime && p.refreshMode == ReflectionProbeRefreshMode.EveryFrame && probeSet.Add(p)) probes.Add(p);
            foreach (var p in probesWere.Keys)
            {
                try { if (p != null && p.isActiveAndEnabled) p.RenderProbe(); }
                catch (Exception) { }
            }
        }

        private static void Reflections(bool on)
        {
            if (on)
            {
                foreach (var p in probes)
                {
                    if (p == null || probesWere.ContainsKey(p)) continue;
                    probesWere[p] = p.refreshMode;
                    p.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
                    try { if (p.isActiveAndEnabled) p.RenderProbe(); }
                    catch (Exception) { }
                }
                return;
            }
            if (probesWere.Count == 0) return;
            foreach (var pair in probesWere) if (pair.Key != null) pair.Key.refreshMode = pair.Value;
            probesWere.Clear();
        }

        // ---- detail at a distance ------------------------------------------------------------------------------------

        private static float? lodWas;

        private static void Quality(float cap)
        {
            if (cap <= 0f)
            {
                if (lodWas.HasValue) { QualitySettings.lodBias = lodWas.Value; lodWas = null; }
                return;
            }
            if (!lodWas.HasValue) lodWas = QualitySettings.lodBias;
            float want = Mathf.Min(lodWas.Value, cap);
            if (!Mathf.Approximately(QualitySettings.lodBias, want)) QualitySettings.lodBias = want;
        }

        // ---- presets -------------------------------------------------------------------------------------------------

        private struct Values
        {
            internal bool Shadows, Bodies, Animators, Reflections;
            internal int Lights;
            internal float Distance, Detail;

            internal bool Same(Values o) => Shadows == o.Shadows && Bodies == o.Bodies && Animators == o.Animators && Reflections == o.Reflections
                && Lights == o.Lights && Mathf.Approximately(Distance, o.Distance) && Mathf.Approximately(Detail, o.Detail);
        }

        // Balanced: as measured (2560x1440, 76 to 94 fps at the spots, 41 to 71 without). Fast: two lights' shadows, small
        // things stop sooner, less detail far off. Off: as the game has it.
        private static Values For(SiegeLeanPreset preset)
        {
            switch (preset)
            {
                case SiegeLeanPreset.Fast: return new Values { Shadows = true, Lights = 2, Distance = 18f, Bodies = true, Detail = 1.5f, Animators = true, Reflections = true };
                case SiegeLeanPreset.Off: return new Values { Shadows = false, Lights = 0, Distance = 0f, Bodies = false, Detail = 0f, Animators = false, Reflections = false };
                default: return new Values { Shadows = true, Lights = 4, Distance = 25f, Bodies = true, Detail = 0f, Animators = true, Reflections = true };
            }
        }

        private static Values Current() => new Values
        {
            Shadows = Plugin.LeanShadows.Value, Lights = Plugin.LeanLights.Value, Distance = Plugin.LeanDistance.Value, Bodies = Plugin.LeanBodies.Value,
            Detail = Plugin.LeanDetail.Value, Animators = Plugin.LeanAnimators.Value, Reflections = Plugin.LeanReflections.Value,
        };

        private static bool applying;

        /// <summary>Once the settings are bound: a preset picked sets the rest, and a setting changed by hand shows which preset that is (or Custom).</summary>
        internal static void BindPresets()
        {
            Plugin.LeanPreset.SettingChanged += (_, __) => ApplyPreset();
            void Changed(object _, EventArgs __) => MatchPreset();
            Plugin.LeanShadows.SettingChanged += Changed;
            Plugin.LeanLights.SettingChanged += Changed;
            Plugin.LeanDistance.SettingChanged += Changed;
            Plugin.LeanBodies.SettingChanged += Changed;
            Plugin.LeanDetail.SettingChanged += Changed;
            Plugin.LeanAnimators.SettingChanged += Changed;
            Plugin.LeanReflections.SettingChanged += Changed;
            MatchPreset();
        }

        private static void ApplyPreset()
        {
            var preset = Plugin.LeanPreset.Value;
            if (applying || preset == SiegeLeanPreset.Custom) return;
            var v = For(preset);
            applying = true;
            try
            {
                Plugin.LeanShadows.Value = v.Shadows;
                Plugin.LeanLights.Value = v.Lights;
                Plugin.LeanDistance.Value = v.Distance;
                Plugin.LeanBodies.Value = v.Bodies;
                Plugin.LeanDetail.Value = v.Detail;
                Plugin.LeanAnimators.Value = v.Animators;
                Plugin.LeanReflections.Value = v.Reflections;
            }
            finally { applying = false; }
        }

        private static void MatchPreset()
        {
            if (applying) return;
            var now = Current();
            var match = SiegeLeanPreset.Custom;
            foreach (var preset in new[] { SiegeLeanPreset.Balanced, SiegeLeanPreset.Fast, SiegeLeanPreset.Off })
                if (For(preset).Same(now)) { match = preset; break; }
            if (Plugin.LeanPreset.Value == match) return;
            applying = true;
            try { Plugin.LeanPreset.Value = match; }
            finally { applying = false; }
        }

        // ---- the rest ----------------------------------------------------------------------------------------------

        private static Transform Eye()
        {
            var main = Camera.main;
            return main != null ? main.transform : null;
        }

        private static void Reset()
        {
            ShowHidden(false);
            Shadows(false);
            Lights(0);
            DropGroup();
            Quality(0f);
            Animators(false);
            Reflections(false);
            foreach (var b in lying) Unhide(b);
            lying.Clear();
            known.Clear();
            bodiesOn = false;
            small.Clear();
            sizes.Clear();
            lamps.Clear();
            lampSet.Clear();
            seen.Clear();
            props.Clear();
            animatorsSeen.Clear();
            probes.Clear();
            probeSet.Clear();
            pending = null;
            reported = false;
            scannedOnce = false;
            lastPhase = SiegePhase.None;
            nextScan = 0f;
            nextLights = 0f;
        }
    }
}
