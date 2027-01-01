using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using EFT;
using EFT.Ballistics;
using EFT.Interactive;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace HideoutSiege
{
    /// <summary>
    /// Security shutters (with Surveillance built: the front door's, and the doorways nearest it at level 1, every one at
    /// level 2): a steel rolling shutter fitted to each doorway. The front door's drops the moment the door's breached. Up,
    /// it's wound into its box out of the way; down, nothing gets through, and it takes more than one charge to blow
    /// (ShutterCharges). Worked at its switch, all at once from a console or the tablet, and dropped by an alarm, while
    /// there's power for them.
    ///
    /// The model is the user's (tools\shutter): a frame, and a curtain of slats that each follow one bone of a rig. Its
    /// Close clip is baked to a place and turn for each slat on each frame (shutter_roll.bin), played here in code.
    /// </summary>
    internal static class SiegeShutters
    {
        internal const string DecorKey = "hideoutsiege.shutter";
        internal const int Limit = 3;
        // The charge goes this high on it (as SiegeDecor.ChargeOn puts it), and the slats near it take the damage.
        internal const float ChargeHeight = .7f;
        internal static readonly List<Transform> All = new List<Transform>();
        /// <summary>The one just inside the front door (always the first fitted): it drops as the door's breached.</summary>
        internal static Transform Front;
        private static readonly Dictionary<int, int> blownHere = new Dictionary<int, int>();

        internal sealed class Mark : MonoBehaviour { internal bool Closed; public Mark(System.IntPtr pointer) : base(pointer) { } }

        // What's drawn of each shutter, in the same order as All. One that isn't moving is drawn as a single mesh: its slats
        // put together where they rest, the same mesh for every shutter that's up, and for every one that's down and unhit.
        // Only while it rolls are its 63 slats and bar drawn one by one (64 things to draw and shadow for each, otherwise).
        private sealed class Rig
        {
            internal Mark Mark;
            internal Transform[] Slats;
            internal Renderer[] SlatLooks;
            internal MeshFilter Still;
            internal Renderer StillLook;
            // 0 down, 1 rolled up, as shown now; the damage it was last posed with.
            internal float Shown = 1f;
            internal int PosedHits;
            internal bool Rolling;
            // The door in its doorway (the game's, or Hideout Extensions'), and until when it's waiting for that to shut.
            internal Door Door;
            internal Component Swing;
            internal float ShutDoorAt;
        }

        private static readonly List<Rig> rigs = new List<Rig>();

        /// <summary>For the test driver: every shutter drawn slat by slat, as before (to measure the difference).</summary>
        internal static bool TestSeparate;

        /// <summary>For the test driver: every shutter posed again on the next update (after TestSeparate changes).</summary>
        internal static void TestRedraw()
        {
            foreach (var rig in rigs) rig.PosedHits = -1;
        }

        // ---- the model ----------------------------------------------------------------------------------------------

        private static bool loaded;
        private static Mesh frameMesh, slatMesh, barMesh;
        private static Material frameLook, slatLook, barLook;
        // The clip: for each frame, each slat's place and turn in the shutter's space. Frame 0 is up, the last is down.
        private static Vector3[,] places;
        private static Quaternion[,] turns;
        private static int frames, bones;
        // The model's own measurements (shutter_roll.bin's header), in metres.
        private static float width = 1f, height = 2.1f, rail = .05f, opening = 1.95f;
        // How far behind the curtain (+Z) the frame's flat back is: the box stands out the other way (-Z), so that's the side
        // that goes against a wall.
        private static float boxBack = .034f;

        private static void Load()
        {
            if (loaded) return;
            loaded = true;
            try
            {
                string folder = Path.Combine(Plugin.Folder, "models");
                (frameMesh, frameLook) = SiegeDecor.Model("shutter_frame", false, .6f, .3f, "shutter");
                // Readable: they're put together into the resting curtains (Resting).
                slatMesh = SiegeCharge.ReadMesh(Path.Combine(folder, "shutter_slat.mesh"), out _, true);
                barMesh = SiegeCharge.ReadMesh(Path.Combine(folder, "shutter_bar.mesh"), out _, true);
                slatMesh.name = "Hideout Siege shutter slat";
                barMesh.name = "Hideout Siege shutter bar";
                // The slats a little darker than the frame, the bar darker still, as the model's own colours are.
                slatLook = new Material(frameLook) { name = "Hideout Siege shutter slat", color = new Color(.9f, .9f, .91f) };
                barLook = new Material(frameLook) { name = "Hideout Siege shutter bar", color = new Color(.74f, .75f, .76f) };
                using (var file = new BinaryReader(File.OpenRead(Path.Combine(folder, "shutter_roll.bin"))))
                {
                    if (new string(file.ReadChars(4)) != "ROLL" || file.ReadInt32() != 1) throw new IOException("shutter_roll.bin isn't a clip this version reads");
                    bones = file.ReadInt32();
                    frames = file.ReadInt32();
                    file.ReadSingle();
                    width = file.ReadSingle(); height = file.ReadSingle(); rail = file.ReadSingle(); opening = file.ReadSingle();
                    boxBack = file.ReadSingle(); file.ReadSingle();
                    places = new Vector3[frames, bones];
                    turns = new Quaternion[frames, bones];
                    for (int f = 0; f < frames; f++)
                        for (int b = 0; b < bones; b++)
                        {
                            places[f, b] = new Vector3(file.ReadSingle(), file.ReadSingle(), file.ReadSingle());
                            turns[f, b] = new Quaternion(file.ReadSingle(), file.ReadSingle(), file.ReadSingle(), file.ReadSingle());
                        }
                }
                Plugin.Log.LogInfo($"[siege] Shutter model ready: {bones - 1} slats and a bar, {frames} frames, {width:F2} x {height:F2} m.");
            }
            catch (Exception e)
            {
                places = null;
                slatMesh = barMesh = null;
                Plugin.Log.LogWarning("[siege] Couldn't load the shutter's model, so it'll be a plain block: " + e.Message);
            }
        }

        private static GameObject Look(string name)
        {
            Load();
            var root = new GameObject(name) { layer = LayerMask.NameToLayer("LowPolyCollider") };
            if (frameMesh != null)
            {
                var frame = new GameObject("frame");
                frame.transform.SetParent(root.transform, false);
                frame.AddComponent<MeshFilter>().sharedMesh = frameMesh;
                frame.AddComponent<MeshRenderer>().sharedMaterial = frameLook;
            }
            if (places != null)
            {
                var curtain = new GameObject("curtain").transform;
                curtain.SetParent(root.transform, false);
                // The slats, drawn only while it rolls (see Rig), then the curtain as one, drawn while it rests.
                for (int b = 0; b < bones; b++)
                {
                    var slat = new GameObject(b == bones - 1 ? "bar" : "slat");
                    slat.transform.SetParent(curtain, false);
                    slat.AddComponent<MeshFilter>().sharedMesh = b == bones - 1 ? barMesh : slatMesh;
                    var look = slat.AddComponent<MeshRenderer>();
                    look.sharedMaterial = b == bones - 1 ? barLook : slatLook;
                    look.enabled = false;
                }
                var still = new GameObject("still");
                still.transform.SetParent(curtain, false);
                still.AddComponent<MeshFilter>();
                still.AddComponent<MeshRenderer>().sharedMaterials = new[] { slatLook, barLook };
            }
            else if (frameMesh == null)
            {
                // Nothing to show it with: a plain steel block the size of the opening.
                var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Object.Destroy(block.GetComponent<Collider>());
                block.name = "curtain";
                block.transform.SetParent(root.transform, false);
                block.transform.localPosition = new Vector3(0f, opening / 2f, 0f);
                block.transform.localScale = new Vector3(width, opening, .05f);
                block.GetComponent<Renderer>().material.color = new Color(.52f, .53f, .53f);
            }
            return root;
        }

        // ---- fitting them ---------------------------------------------------------------------------------------------

        // In the hideout (not a siege): fitted to show, and worked by their switches here alone (no power, no host).
        private static bool inHideout;
        private static string hideoutState = "";
        private static GameWorld hideoutWorld;
        private static float hideoutArmAt;

        internal static void Reset()
        {
            inHideout = false;
            hideoutState = "";
            All.Clear();
            rigs.Clear();
            Front = null;
            blownHere.Clear();
            alarmQuietUntil = 0f;
        }

        /// <summary>Whether this defence is a shutter rolled up: not in anyone's way.</summary>
        internal static bool IsOpen(Transform b) => b != null && b.GetComponent<Mark>() is Mark m && !m.Closed;

        internal static bool IsShutter(Transform b) => b != null && b.GetComponent<Mark>() != null;

        /// <summary>
        /// With the shutters built (Surveillance): one fitted to each doorway in the hideout, rolled up. The extension
        /// rooms' doorways (from Hideout Extensions) and the hideout's own inner doors (never the tunnel), and one just inside
        /// the front door (first, whatever Surveillance's level), in the same order in every game so they all agree which is
        /// which.
        /// </summary>
        internal static void Arm()
        {
            All.Clear();
            rigs.Clear();
            Front = null;
            // Ones placed by hand, from before they were fitted: not used.
            foreach (var old in SiegeDecor.Raw(DecorKey)) old.gameObject.SetActive(false);
            if (!HideoutCopy.Unlocked(SiegeUnlocks.Shutters)) return;
            HideoutCopy.Levels().TryGetValue(SiegeAreas.Surveillance, out int level);
            FitAll(level, false);
        }

        /// <summary>
        /// Every frame: in the hideout, a few seconds into a visit (once Hideout Extensions has put its rooms and doors in),
        /// the shutters you've built are fitted to show there too, rolled up; leaving the hideout takes them away.
        /// </summary>
        internal static void HideoutTick()
        {
            var world = Comfort.Common.Singleton<GameWorld>.Instantiated ? Comfort.Common.Singleton<GameWorld>.Instance : null;
            bool hideout = Interop.IsHideout(world) && world.MainPlayer != null;
            if (!hideout)
            {
                if (inHideout) Reset();
                hideoutWorld = null;
                // Left before they were fitted: the next visit waits its own few seconds for Hideout Extensions' rooms.
                hideoutArmAt = 0f;
                return;
            }
            if (world == hideoutWorld) return;
            if (hideoutArmAt <= 0f) { hideoutArmAt = Time.unscaledTime + 5f; return; }
            if (Time.unscaledTime < hideoutArmAt) return;
            hideoutArmAt = 0f;
            hideoutWorld = world;
            try
            {
                Reset();
                inHideout = true;
                if (!SiegeDoorUpgrades.ForSiege().Unlocks.Contains(SiegeUnlocks.Shutters)) return;
                HideoutCopy.OwnLevels().TryGetValue(SiegeAreas.Surveillance, out int level);
                // A doorway a frame: all in one frame was a stall of almost half a second, a few seconds into the hideout.
                Plugin.Instance.StartCoroutine(Spread(FitSteps(level, true), world));
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't fit the shutters in the hideout: " + e.Message); }
        }

        private static System.Collections.IEnumerator Spread(System.Collections.IEnumerator steps, GameWorld world)
        {
            while (true)
            {
                // Left (or the hideout loaded again) part-way: the rest aren't fitted to a scene that's gone.
                if (hideoutWorld != world) yield break;
                try { if (!steps.MoveNext()) yield break; }
                catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't fit the shutters in the hideout: " + e.Message); yield break; }
                yield return null;
            }
        }

        private static void FitAll(int level, bool hideout)
        {
            var steps = FitSteps(level, hideout);
            while (steps.MoveNext()) { }
        }

        private static System.Collections.IEnumerator FitSteps(int level, bool hideout)
        {
            // Any left from before go first. The hideout's scene stays loaded between visits (and through the menu), so the
            // last visit's would still stand in their doorways as they were left (down, say), in front of the new ones.
            int old = 0;
            foreach (var mark in Object.FindObjectsOfType<Mark>(true))
                if (mark != null)
                {
                    // Out of the way at once (Destroy waits for the frame's end): the doorways are measured just below.
                    mark.gameObject.SetActive(false);
                    Object.Destroy(mark.gameObject);
                    old++;
                }
            if (old > 0) Plugin.Log.LogInfo($"[siege] Took away {old} shutters left from before.");
            // In the hideout they go in its scene, so they go when it does.
            var world = hideout ? Comfort.Common.Singleton<GameWorld>.Instance : null;
            blownBefore = hideout ? SiegeDoorUpgrades.Damage : HideoutCopy.Damage();
            var doorways = Doorways();
            // Surveillance level 1: the half of them nearest the front door, where they come in first. Level 2: every one.
            if (level < 2 && doorways.Count > 1)
            {
                var nearest = doorways.OrderBy(d => Flat(d.At - SiegeBreach.Doorway).sqrMagnitude).Take((doorways.Count + 1) / 2).ToList();
                doorways = doorways.Where(nearest.Contains).ToList();
                Plugin.Log.LogInfo($"[siege] Surveillance level {level}: shutters on the {doorways.Count} doorways nearest the front door (every one at level 2).");
            }
            // The front door's first, whatever the level: it's where they come in, and it drops as the door goes.
            var (frontAt, frontWide) = FrontDoorway();
            FitOne(frontAt, SiegeBreach.Outward, frontWide, SiegeBreach.FindFrontDoor(), 0f, true, hideout, world);
            Front = All.Count > 0 ? All[All.Count - 1] : null;
            yield return null;
            foreach (var (at, facing, wide, high, door) in doorways)
            {
                // A wide opening (one Hideout Extensions joins a room on with) isn't a doorway a shutter fits.
                if (wide > MaxWide) { Plugin.Log.LogInfo($"[siege] No shutter for the opening at {at:F1}: {wide:F2} m wide is more than one fits."); continue; }
                FitDoorway(at, Quaternion.Euler(0f, facing, 0f) * Vector3.forward, wide, door, high, hideout, world);
                yield return null;
            }
            if (All.Count > 0) { Physics.SyncTransforms(); Plugin.Log.LogInfo($"[siege] {All.Count} security shutters fitted to the {(hideout ? "hideout's doorways (to show)" : "hideout's doorways")}, rolled up."); }
            else Plugin.Log.LogInfo("[siege] Shutters built, but no doorways to fit them to.");
        }

        // The widest opening a shutter's made for (its frame stretched past this looks wrong).
        private const float MaxWide = 3f;

        /// <summary>
        /// A doorway's shutter: on the face of the wall on the side its door doesn't swing to, its back to the wall and its box
        /// out from it. The door's the wall's thickness away on the other side, so shut or open the two never meet (the
        /// Emergency Wall's door opens into the gym, so its shutter's on the rest space's side; Hideout Extensions' open into
        /// their rooms, so theirs are on the hideout's side). With no door, on the side the doorway faces (Hideout Extensions':
        /// the hideout's, or the room it's reached from).
        /// </summary>
        /// <param name="at">A point on the floor in the doorway.</param>
        /// <param name="through">The way through it (either way).</param>
        private static void FitDoorway(Vector3 at, Vector3 through, float wide, Door door, float high, bool hideout, GameWorld world)
        {
            through = Flat(through).sqrMagnitude > .01f ? Flat(through).normalized : Vector3.forward;
            Component swing = door == null ? SwingAt(at, out _) : null;
            Vector3 side;
            Vector3? hinge = null;
            string on;
            if (SwingsTo(door, swing, through, out Vector3 into, out Vector3 pivot)) { side = -into; hinge = pivot; on = "the side its door doesn't open to"; }
            else if (door != null) { side = -Outward(at, through); on = "your side (which way its door opens wasn't found)"; }
            else { side = through; on = "the side the doorway faces (no door)"; }
            string how = "Hideout Extensions' doorway";
            float tall = high > 0f ? high : Tall(at, door, -side, out how);
            float up = tall > 0f ? Mathf.Clamp(tall / opening, .85f, 1.6f) : 1f;
            float face = FaceOut(at, side, wide, tall > 0f ? tall : opening * up);
            bool found = !float.IsNaN(face);
            // Not found: a door's middle is about halfway through its wall; Hideout Extensions' doorways are given on its face.
            if (!found) face = door != null ? .12f : 0f;
            Vector3 spot = at + side * (face + boxBack * up + .01f);
            FitOne(spot, -side, wide, door, tall, false, hideout, world, swing, hinge, how,
                $" On {on}, {(found ? $"the wall's face {face:F2} m out from the doorway's middle" : "where the wall's face wasn't found")}.");
        }

        /// <param name="high">How high the doorway is, if that's known (Hideout Extensions cuts them to a size); 0 to measure it.</param>
        /// <param name="outward">Its front (+Z): the flat back of its frame, away from the box.</param>
        private static void FitOne(Vector3 at, Vector3 outward, float wide, Door door, float high, bool front, bool hideout, GameWorld world,
            Component swing = null, Vector3? hinge = null, string highHow = null, string where = "")
        {
            string how = highHow ?? "Hideout Extensions' doorway";
            float tall = high > 0f ? high : Tall(at, door, outward, out how);
            var s = Look("Hideout Siege security shutter").transform;
            // The front door's: its front (+Z) to where they come from, the box and the switch on your side. A doorway's: its
            // front against the wall (FitDoorway).
            s.SetPositionAndRotation(at, Quaternion.LookRotation(outward));
            // As wide as the doorway with a rail either side of it, the curtain down to the floor from the top of the opening
            // and the box over that, into the wall. Scaled the same up and through (y and z): the slats turn about x as they
            // roll, and that keeps them the same shape as they do.
            float across = Mathf.Clamp((wide + 2f * rail) / width, .6f, (MaxWide + 2f * rail) / width);
            float up = tall > 0f ? Mathf.Clamp(tall / opening, .85f, 1.6f) : 1f;
            s.localScale = new Vector3(across, up, up);
            if (hideout && world != null) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(s.gameObject, world.gameObject.scene);
            Plugin.Log.LogInfo($"[siege] Shutter {All.Count + 1} at {at:F2}: the doorway's {(tall > 0f ? tall.ToString("F2") + " m high (" + how + ")" : "height wasn't found, so it's " + opening.ToString("F2") + " m")}, {wide:F2} m wide.{where}");
            Fit(s, front, hideout, hinge);
            // Its door: the game's (Hideout Extensions' working doors are the game's too), or Hideout Extensions' own in the
            // same doorway. They work together (see DoorOpen and DoorActions).
            var rig = rigs[rigs.Count - 1];
            rig.Door = door;
            rig.Swing = door == null ? swing : null;
            if (!front && rig.Door == null && rig.Swing == null) Plugin.Log.LogInfo($"[siege] Shutter {All.Count}: no door in its doorway.");
            // Blown in an earlier siege and not rebuilt: it isn't there (in the hideout or a siege), only its rubble. Still
            // fitted and counted, so every game numbers the shutters alike; one that isn't there is never anyone's way in.
            if (SiegeDecor.ShutterBlown(s.position, blownBefore))
            {
                s.gameObject.SetActive(false);
                if (!hideout) SiegeDecor.ShutterNotRebuilt();
                Plugin.Log.LogInfo($"[siege] Shutter {All.Count} was blown in an earlier siege and hasn't been rebuilt: it isn't there.");
            }
        }

        // What earlier sieges blew and nobody's rebuilt, as the shutters are fitted: the hideout's own in the hideout, the
        // siege's hideout's (the host's) in a siege.
        private static List<SiegeDamagePart> blownBefore;

        /// <summary>
        /// In the hideout, every couple of seconds: a shutter repaired while you're here is back, standing where it was.
        /// </summary>
        internal static void HideBlown(List<SiegeDamagePart> damage)
        {
            if (!inHideout) return;
            blownBefore = damage;
            for (int i = 0; i < All.Count; i++)
            {
                var s = All[i];
                if (s == null) continue;
                bool blown = SiegeDecor.ShutterBlown(s.position, damage);
                if (s.gameObject.activeSelf != blown) continue;
                s.gameObject.SetActive(!blown);
                Plugin.Log.LogInfo($"[siege] Shutter {i + 1} {(blown ? "was blown and isn't rebuilt: taken out of the hideout" : "is rebuilt: back in the hideout")}.");
            }
        }

        // Which side of its doorway a door swings to (one way or the other along through), and where its hinge is. False if
        // there's no door or it can't be told. The game's: where its leaf goes between its shut and open angles, about its axis.
        // Hideout Extensions' own: into the room its prompt's box is turned to (it swings its leaf that way).
        private static bool SwingsTo(Door door, Component swing, Vector3 through, out Vector3 into, out Vector3 hinge)
        {
            into = hinge = Vector3.zero;
            try
            {
                Vector3 moved;
                if (door != null)
                {
                    if (!LeafAt(door, door.GetAngle(EDoorState.Open), out var open) || !LeafAt(door, door.GetAngle(EDoorState.Shut), out var shut)) return false;
                    hinge = door.transform.position;
                    moved = open - shut;
                }
                else if (swing != null)
                {
                    var zone = extensionZone != null ? swing.GetComponentInChildren(extensionZone, true) : null;
                    if (zone == null || swingHinge == null) return false;
                    moved = zone.transform.forward;
                    hinge = (Vector3)swingHinge.GetValue(swing);
                }
                else return false;
                float along = Vector3.Dot(Flat(moved), through);
                if (Mathf.Abs(along) < .05f) return false;
                into = along > 0f ? through : -through;
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogInfo("[siege] Which way a shutter's door opens wasn't found: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Where a door's leaf's middle is at one of its angles (shut or open), wherever it stands now: the game turns it by its
        /// angle about its axis, from its parent's turn, about its own origin (the hinge).
        /// </summary>
        internal static bool LeafAt(Door door, float angle, out Vector3 centre)
        {
            centre = Vector3.zero;
            if (door == null) return false;
            var shown = door.GetComponentsInChildren<Renderer>().Where(r => r != null && r.enabled && r.name.IndexOf("SHADOW", StringComparison.OrdinalIgnoreCase) < 0).ToArray();
            if (shown.Length == 0) return false;
            Bounds leaf = shown[0].bounds;
            foreach (var r in shown) leaf.Encapsulate(r.bounds);
            Transform pivot = door.transform, parent = pivot.parent;
            Vector3 axis = parent != null ? WorldInteractiveObject.GetRotationAxis(door.DoorAxis, parent) : Vector3.up;
            Quaternion now = pivot.rotation * Quaternion.Inverse(parent != null ? parent.rotation : Quaternion.identity);
            centre = pivot.position + Quaternion.AngleAxis(angle, axis) * (Quaternion.Inverse(now) * (leaf.center - pivot.position));
            return true;
        }

        // How far out from the doorway's middle (at) along side the face of the wall round it is on that side, as far out as
        // anything on it stands (a door's frame stands proud of the wall): level rays at the wall from that side, over the
        // opening (where the wall's whole), then down either side of it. NaN if there's no wall found over the opening.
        private static float FaceOut(Vector3 at, Vector3 side, float wide, float tall)
        {
            const float From = 1.2f;
            Vector3 right = Vector3.Cross(Vector3.up, side).normalized;
            float Out(Vector3 from)
            {
                foreach (var hit in Physics.RaycastAll(from, -side, From + 1f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
                {
                    if (Ignored(hit.collider)) continue;
                    // A face looking this way: anything else is something in the way, not the wall.
                    return Vector3.Dot(hit.normal, side) > .7f ? From - hit.distance : float.NaN;
                }
                return float.NaN;
            }
            float head = float.NaN;
            foreach (float h in new[] { tall + .1f, tall + .22f })
            {
                float o = Out(at + side * From + Vector3.up * h);
                if (!float.IsNaN(o) && o > -1f && o < From - .3f && (float.IsNaN(head) || o > head)) head = o;
            }
            if (float.IsNaN(head)) return float.NaN;
            float face = head;
            foreach (float across in new[] { 1f, -1f })
                foreach (float h in new[] { .5f, 1.4f })
                {
                    float o = Out(at + right * across * (wide / 2f + .05f) + side * From + Vector3.up * h);
                    // A frame's edge a little proud of the wall; not something stood in front of it.
                    if (!float.IsNaN(o) && o > face && o - head < .15f) face = o;
                }
            return face;
        }

        // ---- its door ------------------------------------------------------------------------------------------------

        // A shutter and the door in its doorway work together: coming down with the door open, it waits for the door to swing
        // shut first (or the door would stand through it); and with it down, the door's prompt says so and offers to raise it,
        // not to open the door into it.
        private const float DoorShuts = 1.1f;

        // Hideout Extensions' doors (its SwingDoor, reached by its door prompt's zone): read as it keeps them, to itself.
        private static Type extensionZone, swingDoor;
        private static FieldInfo zoneDoor;
        private static PropertyInfo swingIsOpen;
        private static MethodInfo swingClose;
        private static bool swingLooked;

        private static void LookForSwings()
        {
            if (swingLooked) return;
            swingLooked = true;
            const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
            extensionZone = ModTypes.Find("HideoutExtensions", "HideoutExtensions.ExtensionInteractive");
            swingDoor = ModTypes.Find("HideoutExtensions", "HideoutExtensions.SwingDoor");
            zoneDoor = extensionZone?.GetField("Door", Hidden);
            swingIsOpen = swingDoor?.GetProperty("IsOpen", Hidden);
            swingClose = swingDoor?.GetMethod("Close", Hidden, null, Type.EmptyTypes, null);
            swingHinge = swingDoor?.GetField("hinge", Hidden);
            if (extensionZone != null && (zoneDoor == null || swingIsOpen == null || swingClose == null))
                Plugin.Log.LogInfo("[siege] This Hideout Extensions' doors can't be told about the shutters: they won't shut themselves first.");
        }

        private static FieldInfo swingHinge;

        // The Hideout Extensions door in the doorway here (and its prompt's zone, which stands in the doorway, between its
        // two faces). Only its own kind: its working doors are the game's (Doorways finds those).
        private static Component SwingAt(Vector3 at, out Component zoneOf)
        {
            zoneOf = null;
            LookForSwings();
            if (extensionZone == null || zoneDoor == null) return null;
            Component best = null;
            float nearest = 1f;
            foreach (var o in Object.FindObjectsOfType(extensionZone.ToIl2Cpp()))
            {
                if (!(o is Component zone) || !(zoneDoor.GetValue(zone) is Component swing) || swing == null) continue;
                Vector3 d = zone.transform.position - at;
                float flat = Flat(d).sqrMagnitude;
                if (flat < nearest && Mathf.Abs(d.y) < 2f) { nearest = flat; best = swing; zoneOf = zone; }
            }
            return best;
        }

        private static bool DoorOpen(Rig rig)
        {
            try
            {
                if (rig.Door != null) return rig.Door.gameObject.activeInHierarchy && !SiegeBreach.IsBlown(rig.Door) && rig.Door.DoorState == EDoorState.Open;
                if (rig.Swing != null && swingIsOpen != null) return swingIsOpen.GetValue(rig.Swing) is true;
            }
            catch (Exception) { }
            return false;
        }

        private static void ShutDoor(Rig rig)
        {
            try
            {
                if (rig.Door != null) rig.Door.Interact(new InteractionResult(EInteractionType.Close));
                else if (rig.Swing != null) swingClose?.Invoke(rig.Swing, null);
            }
            catch (Exception e) { Plugin.Log.LogInfo("[siege] A shutter's door didn't shut: " + (e.InnerException?.Message ?? e.Message)); }
        }

        /// <summary>
        /// The prompt at a shut door with its shutter down: "The shutter's down" and the shutter's own switch (raise it), in
        /// place of opening the door into it. Null if this isn't such a door (its prompt as it is).
        /// </summary>
        /// <summary>Whether a door has a shutter of its own that's down (nobody opens the door into it).</summary>
        internal static bool ShutterDown(Door door)
        {
            if (door == null || All.Count == 0) return false;
            int i = rigs.FindIndex(r => r.Door == door);
            return i >= 0 && i < All.Count && All[i] != null && All[i].gameObject.activeInHierarchy && rigs[i].Mark != null && rigs[i].Mark.Closed;
        }

        internal static EFT.UI.AvailableInteractionState DoorActions(IInteractive interactive, GamePlayerOwner owner)
        {
            if (All.Count == 0 || interactive == null) return null;
            Door door = interactive as Door;
            Component swing = null;
            if (door == null)
            {
                LookForSwings();
                if (extensionZone == null || zoneDoor == null || !extensionZone.IsInstanceOfType(interactive)) return null;
                swing = zoneDoor.GetValue(interactive) as Component;
                if (swing == null) return null;
            }
            int i = rigs.FindIndex(r => door != null ? r.Door == door : r.Swing == swing);
            if (i < 0 || i >= All.Count || All[i] == null || !All[i].gameObject.activeInHierarchy) return null;
            var rig = rigs[i];
            if (rig.Mark == null || !rig.Mark.Closed || DoorOpen(rig)) return null;
            var at = All[i].GetComponentInChildren<SiegeShutterSwitch>(true);
            if (at == null) return null;
            var raise = inHideout ? HideoutActions(at, owner) : SiegeConsole.ShutterActions(at, owner);
            var state = new EFT.UI.AvailableInteractionState();
            if (raise?.Actions != null) state.Actions.AddRange(raise.Actions);
            state.Actions.Add(new EFT.UI.InteractionAction { Name = Loc.T("prompt.shutterDown"), Disabled = true, Action = new System.Action(() => { }) });
            state.InitSelected();
            return state;
        }

        // Just inside the front door, past its bars: as deep into the doorway as its sides go (so it sits in the opening, not
        // out in the room), square to it, and as wide as the opening is there. Fitted in every game the same way, found or not.
        private static (Vector3 At, float Wide) FrontDoorway()
        {
            Vector3 inward = -SiegeBreach.Outward.normalized, across = Vector3.Cross(Vector3.up, SiegeBreach.Outward).normalized;
            float floorY = NavMesh.SamplePosition(SiegeBreach.Doorway + inward * .6f, out var floor, 1.5f, NavMesh.AllAreas) ? floor.position.y : SiegeBreach.Doorway.y;
            bool Side(Vector3 from, Vector3 dir, out float d)
            {
                d = 0f;
                foreach (var hit in Physics.RaycastAll(from, dir, .95f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
                {
                    if (hit.collider == null || hit.collider.GetComponentInParent<Door>() != null || hit.collider.GetComponentInParent<Mark>() != null) continue;
                    if (hit.collider.GetComponentInParent<Player>() != null) continue;
                    d = hit.distance;
                    return true;
                }
                return false;
            }
            float depth = -1f, left = 0f, right = 0f;
            for (float d = .3f; d <= 1.01f; d += .05f)
            {
                Vector3 from = SiegeBreach.Doorway + inward * d;
                from.y = floorY + 1.2f;
                if (!Side(from, across, out float r) || !Side(from, -across, out float l)) break;
                depth = d; left = l; right = r;
            }
            float at = depth < 0f ? .35f : Mathf.Max(.3f, depth - .12f);
            Vector3 spot = SiegeBreach.Doorway + inward * at;
            float wide = 1.1f;
            if (depth >= 0f)
            {
                spot += across * ((right - left) / 2f);
                wide = Mathf.Clamp(left + right, .8f, 1.8f);
            }
            spot.y = floorY;
            Plugin.Log.LogInfo($"[siege] The front door's shutter: {at:F2} m in, {wide:F2} m wide{(depth < 0f ? " (its sides weren't found)" : "")}.");
            return (spot, wide);
        }

        // What a measuring ray takes no notice of: a shutter, anyone, the switch's panel, and a door's leaf (shut, it fills the
        // doorway: the rays looking for the wall over a doorway stopped at the leaf of every shut door, at the first height
        // they tried, and those shutters came out short; open, it stands beside the doorway where the switch goes).
        private static bool Ignored(Collider c) =>
            c == null || c.GetComponentInParent<Mark>() != null || c.GetComponentInParent<Player>() != null || Leaf(c.transform);

        // Part of a door that swings: the game's (a Door), or Hideout Extensions' copies of the metal door, whose leaf keeps the
        // game's name ("Outside_Door_Metal_door"; the game names its leaves "door" or "..._Door").
        private static bool Leaf(Transform t)
        {
            if (t.GetComponentInParent<Door>() != null) return true;
            for (int i = 0; t != null && i < 4; i++, t = t.parent)
                if (t.name.Equals("door", StringComparison.OrdinalIgnoreCase) || t.name.EndsWith("_door", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // The floor under a place (the first thing below it that isn't a door or anyone), for where there's no navmesh to ask:
        // the hideout itself has none, so the game's own doors (the Emergency Wall's) had no floor found and got no shutter.
        private static bool FloorUnder(Vector3 at, out float y)
        {
            y = 0f;
            foreach (var hit in Physics.RaycastAll(at + Vector3.up * .3f, Vector3.down, 3f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
            {
                if (Ignored(hit.collider)) continue;
                y = hit.point.y;
                return true;
            }
            return false;
        }

        // How high the doorway is from the floor at its middle. Its door's top if it has a door (shut, the door fills the
        // opening). Otherwise the lowest of: what's straight over the middle, and where the wall over the opening starts (level
        // rays through it from your side, rising until one stops at the wall). 0 if none of that's found; "how" says which.
        private static float Tall(Vector3 at, Door door, Vector3 outward, out string how)
        {
            how = "";
            if (door != null)
            {
                float top = float.MinValue;
                foreach (var c in door.GetComponentsInChildren<Collider>())
                    if (c != null && !c.isTrigger) top = Mathf.Max(top, c.bounds.max.y);
                if (top == float.MinValue)
                    foreach (var r in door.GetComponentsInChildren<Renderer>())
                        if (r != null && r.enabled) top = Mathf.Max(top, r.bounds.max.y);
                float fromDoor = top - at.y;
                if (fromDoor > 1.7f && fromDoor < 3.4f) { how = "its door"; return fromDoor; }
            }
            float over = 0f;
            foreach (var hit in Physics.RaycastAll(at + Vector3.up * .3f, Vector3.up, 3.4f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
            {
                if (Ignored(hit.collider)) continue;
                over = hit.distance + .3f;
                break;
            }
            Vector3 way = Flat(outward).sqrMagnitude > .01f ? Flat(outward).normalized : Vector3.forward;
            float lintel = 0f;
            for (float h = 1.8f; h <= 3.3f && lintel == 0f; h += .05f)
                foreach (var hit in Physics.RaycastAll(at + Vector3.up * h - way * .6f, way, .78f, ~0, QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
                {
                    if (Ignored(hit.collider)) continue;
                    lintel = h;
                    break;
                }
            bool overOk = over >= 1.8f, lintelOk = lintel >= 1.8f;
            if (overOk && (!lintelOk || over <= lintel)) { how = "what's over it"; return over; }
            if (lintelOk) { how = "the wall over it"; return lintel; }
            return 0f;
        }

        // Which way through the doorway they'd come from: the side nearer the front door by the way they'd walk.
        private static Vector3 Outward(Vector3 at, Vector3 through)
        {
            through = Flat(through).normalized;
            if (through.sqrMagnitude < .01f) through = Vector3.forward;
            Vector3 entrance = SiegeBreach.Doorway - SiegeBreach.Outward * 3f;
            float Walk(Vector3 side)
            {
                var path = new NavMeshPath();
                if (!NavMesh.SamplePosition(entrance, out var from, 2f, NavMesh.AllAreas) || !NavMesh.SamplePosition(side, out var to, .8f, NavMesh.AllAreas)) return float.MaxValue;
                if (!NavMesh.CalculatePath(from.position, to.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) return float.MaxValue;
                float length = 0f;
                for (int i = 1; i < path.corners.Length; i++) length += Vector3.Distance(path.corners[i - 1], path.corners[i]);
                return length;
            }
            float ahead = Walk(at + through * .9f), behind = Walk(at - through * .9f);
            if (ahead == float.MaxValue && behind == float.MaxValue)
                return Flat(SiegeBreach.Doorway - at).sqrMagnitude > 0f && Vector3.Dot(SiegeBreach.Doorway - at, through) < 0f ? -through : through;
            return ahead <= behind ? through : -through;
        }

        // The extension rooms' doorways (with their height, as Hideout Extensions cuts them), then the hideout's own doors
        // that aren't one of those (with their door, and their height to be measured).
        private static List<(Vector3 At, float Facing, float Width, float Height, Door Door)> Doorways()
        {
            var list = new List<(Vector3 At, float Facing, float Width, float Height, Door Door)>();
            var doors = Object.FindObjectsOfType<Door>().Where(d => d != null && d.gameObject.activeInHierarchy).ToList();
            // Hideout Extensions' working doors are copies of the game's (a Door): each doorway's own, the nearest in it.
            Door InDoorway(Vector3 at) => doors
                .Select(d => (Door: d, Centre: SiegeBreach.CentreOf(d)))
                .Where(d => Flat(d.Centre - at).sqrMagnitude < 1.3f * 1.3f && Mathf.Abs(d.Centre.y - at.y) < 2.5f)
                .OrderBy(d => Flat(d.Centre - at).sqrMagnitude).Select(d => d.Door).FirstOrDefault();
            foreach (var d in SiegeRooms.Ways())
                if (Usable(d.At)) list.Add((d.At, d.Facing, d.Width, d.Height, InDoorway(d.At)));
            foreach (var door in doors)
            {
                if (door == null || !door.gameObject.activeInHierarchy) continue;
                string path = door.transform.GetComponentsInParent<Transform>().Aggregate("", (a, t) => t.name + "/" + a);
                if (path.Contains("27_Cultist_Room")) continue;
                // Its middle shut, whether it's open or shut now (open, its leaf's out to one side of the doorway).
                Vector3 at = LeafAt(door, door.GetAngle(EDoorState.Shut), out var shutAt) ? shutAt : SiegeBreach.CentreOf(door);
                if (NavMesh.SamplePosition(at, out var floor, 1.5f, NavMesh.AllAreas)) at = floor.position;
                else if (FloorUnder(at, out float y)) at.y = y;
                else { Plugin.Log.LogInfo($"[siege] No floor found under the door at {at:F1}: no shutter for it."); continue; }
                if (!Usable(at)) { Plugin.Log.LogInfo($"[siege] The door at {at:F1} is the front door's or the tunnel's: no shutter of its own."); continue; }
                if (list.Any(l => Flat(l.At - at).sqrMagnitude < 1.8f * 1.8f)) continue;
                Vector3 through = SiegeBreach.ThroughDoor(door);
                float facing = Mathf.Atan2(through.x, through.z) * Mathf.Rad2Deg;
                float wide = 1.1f;
                var solid = door.GetComponentsInChildren<Collider>().Where(c => !c.isTrigger).OrderByDescending(c => c.bounds.size.y).FirstOrDefault();
                if (solid != null) wide = Mathf.Clamp(Mathf.Max(solid.bounds.size.x, solid.bounds.size.z), .8f, 1.8f);
                list.Add((at, facing, wide, 0f, door));
            }
            return list.OrderBy(l => Mathf.Round(l.At.x * 10f)).ThenBy(l => Mathf.Round(l.At.z * 10f)).ToList();
        }

        // Not the front door, nor the way the tunnel comes in.
        private static bool Usable(Vector3 at) =>
            Flat(at - SiegeBreach.Doorway).sqrMagnitude > 2.5f * 2.5f && !SiegeEntries.InTunnel(at)
            && (SiegeEntries.TunnelHole == Vector3.zero || Flat(at - SiegeEntries.TunnelHole).sqrMagnitude > 2.5f * 2.5f);

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        // What makes one a shutter: what stops them while it's down, the switch, and being a defence they blow. All of it in
        // the model's own measurements, scaled with it.
        private static void Fit(Transform s, bool front, bool hideout, Vector3? hinge = null)
        {
            foreach (var c in s.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            float inside = width - 2f * rail;
            var closed = new GameObject("Hideout Siege shutter closed").transform;
            closed.SetParent(s, false);
            var middle = new Vector3(0f, opening / 2f, 0f);
            SiegeDecor.Solid(closed, middle, new Vector3(inside, opening, .1f));
            SiegeDefences.BulletBox(closed, middle, new Vector3(inside, opening, .05f), MaterialType.MetalThin);
            SiegeDecor.Block(closed.gameObject, middle, new Vector3(inside + .1f, opening, .4f));
            PutSwitch(s, false);
            // A switch on the far side too, so it's worked from either room (shut yourself in, or let yourself out). Not the
            // front door's: its far side is outside, where they come from. The far side's the one its door opens into: that
            // one's away from the door's hinge, where the door opened back against the wall would stand over it.
            if (!front) PutSwitch(s, true, hinge);
            var rig = new Rig { Mark = s.gameObject.AddComponent<Mark>() };
            var curtain = s.Find("curtain");
            var still = curtain != null ? curtain.Find("still") : null;
            if (places != null && still != null && curtain.childCount > bones)
            {
                rig.Slats = new Transform[bones];
                rig.SlatLooks = new Renderer[bones];
                for (int b = 0; b < bones; b++)
                {
                    rig.Slats[b] = curtain.GetChild(b);
                    rig.SlatLooks[b] = rig.Slats[b].GetComponent<Renderer>();
                }
                rig.Still = still.GetComponent<MeshFilter>();
                rig.StillLook = still.GetComponent<Renderer>();
            }
            // Only a siege's are defences they come to blow.
            if (!hideout) SiegeDecor.Blocks(s);
            All.Add(s);
            rigs.Add(rig);
            Show(s, rig, false, true);
            Pose(s, rig, 1f, 0);
        }

        private static Material plateLook, buttonLook;

        // The switch's buttons this high off the floor, and this far out from the rail beside the doorway.
        private const float SwitchHeight = 1.35f, SwitchOut = .24f;
        // The game's alarm panel (SiegeGameProps.Panel), in its own space: its back flat at z = 0 and its face to +z, the box
        // of buttons this far from its middle (its conduit runs up from the box, over a metre).
        private static readonly Vector3 PanelButtons = new Vector3(.075f, -.211f, 0f);

        /// <summary>
        /// A switch, on your side (-Z), or the far side: on the face of the wall beside the doorway (the right-hand side as you
        /// face it, or the left if there's no wall there), its buttons at hand height, out where you can see it. The game's
        /// own alarm panel if the hideout has one to copy, otherwise a plain plate with a button. Where the wall's face isn't
        /// found, your side's goes beside the rail, just in front of the shutter; the far side's isn't put in (beside the rail
        /// there it'd be inside the wall the doorway goes through).
        /// </summary>
        private static void PutSwitch(Transform s, bool far, Vector3? hinge = null)
        {
            Vector3 ahead = Flat(s.forward).normalized * (far ? -1f : 1f), back = -ahead, right = Vector3.Cross(Vector3.up, ahead).normalized;
            float half = width / 2f * s.lossyScale.x, floor = s.position.y;
            // The far side's wall face is the wall's thickness beyond the shutter (it stands at the near face of a doorway that
            // goes through a thick wall): looked for from further out, along further.
            float start = far ? 1.6f : .9f, reach = far ? 2.3f : 1.25f;
            Vector3 spot = Vector3.zero;
            bool onWall = false;
            // The right-hand side first, unless that's where a door's hinge is (its latch side, then).
            var sides = new[] { 1f, -1f };
            if (hinge.HasValue && Vector3.Dot(hinge.Value - s.position, right) > 0f) sides = new[] { -1f, 1f };
            foreach (float side in sides)
            {
                Vector3 from = s.position + right * side * (half + SwitchOut) + Vector3.up * SwitchHeight + back * start;
                foreach (var hit in Physics.RaycastAll(from, ahead, reach, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
                {
                    if (Ignored(hit.collider)) continue;
                    // A wall facing you, near the doorway's line: not something standing out in the room.
                    if (hit.distance >= .15f && Vector3.Dot(hit.normal, back) > .7f) { spot = hit.point; onWall = true; }
                    break;
                }
                if (onWall) break;
            }
            if (!onWall && far)
            {
                Plugin.Log.LogInfo($"[siege] Shutter {All.Count + 1}: no wall on its far side for a second switch.");
                return;
            }
            if (!onWall) spot = s.position + right * (half + .09f) + Vector3.up * SwitchHeight + back * .06f;
            spot.y = floor + SwitchHeight;
            // Facing you, square to the shutter (so it keeps its shape under the shutter's stretch).
            var facing = Quaternion.LookRotation(back, Vector3.up);
            var panel = SiegeGameProps.Copy(SiegeGameProps.Panel, SiegeGameProps.PanelPart);
            if (panel != null)
            {
                panel.name = "Hideout Siege shutter switch panel";
                panel.transform.SetPositionAndRotation(spot + back * .003f - facing * PanelButtons, facing);
                panel.transform.SetParent(s, true);
            }
            else
            {
                var plate = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Object.Destroy(plate.GetComponent<Collider>());
                plate.name = "switch";
                plate.transform.SetPositionAndRotation(spot + back * .025f, facing);
                plate.transform.localScale = new Vector3(.08f, .13f, .05f);
                plate.transform.SetParent(s, true);
                // One look for every switch's plate and one for every button (not a copy of each for each shutter).
                var plateRender = plate.GetComponent<Renderer>();
                if (plateLook == null) plateLook = new Material(plateRender.sharedMaterial) { name = "Hideout Siege shutter switch", color = new Color(.16f, .17f, .17f) };
                plateRender.sharedMaterial = plateLook;
                // Too small to cast a shadow anyone would see, and each would be drawn again for every light that casts them.
                plateRender.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var button = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Object.Destroy(button.GetComponent<Collider>());
                button.transform.SetParent(plate.transform, false);
                button.transform.localPosition = new Vector3(0f, .15f, .6f);
                button.transform.localScale = new Vector3(.5f, .3f, .4f);
                var buttonRender = button.GetComponent<Renderer>();
                if (buttonLook == null) buttonLook = new Material(buttonRender.sharedMaterial) { name = "Hideout Siege shutter button", color = new Color(.75f, .55f, .1f) };
                buttonRender.sharedMaterial = buttonLook;
                buttonRender.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            var zone = new GameObject("Hideout Siege shutter switch") { layer = LayerMask.NameToLayer("Interactive") };
            zone.transform.SetPositionAndRotation(spot + back * .15f, facing);
            zone.transform.SetParent(s, true);
            var box = zone.AddComponent<BoxCollider>();
            box.isTrigger = true;
            // Its size in the world, whatever the shutter's stretch (it's square to it).
            Vector3 lossy = zone.transform.lossyScale;
            box.size = new Vector3(.4f / Mathf.Max(.01f, Mathf.Abs(lossy.x)), .5f / Mathf.Max(.01f, Mathf.Abs(lossy.y)), .3f / Mathf.Max(.01f, Mathf.Abs(lossy.z)));
            zone.AddComponent<SiegeShutterSwitch>().Shutter = s;
            if (!onWall) Plugin.Log.LogInfo($"[siege] Shutter {All.Count + 1}: no wall beside the doorway for its switch, so it's by the rail.");
        }

        // ---- up and down ------------------------------------------------------------------------------------------

        private static float alarmQuietUntil;

        /// <summary>
        /// On the host: an alarm has gone off (a camera seeing one of them; the front door going, with the camera alarm built). Every
        /// shutter that is up comes down, but not on anyone of yours standing in its doorway; then they stay as you leave
        /// them for a while.
        /// </summary>
        internal static void Alarm(string why)
        {
            if (All.Count == 0 || !SiegePower.Has(SiegePower.Shutters)) return;
            var defenders = SiegeDirector.Defenders().ToList();
            var state = SiegeState.Get("shutters").PadRight(All.Count, '0').ToCharArray();
            int dropped = 0;
            bool Drop(int i)
            {
                if (All[i] == null || !All[i].gameObject.activeInHierarchy || state[i] == '1') return false;
                if (defenders.Any(d => Flat(d.Position - All[i].position).sqrMagnitude < 1.2f * 1.2f)) return false;
                state[i] = '1';
                dropped++;
                return true;
            }
            // The front door's own drops the moment the door goes, camera alarm or not: it's there for that.
            int front = Front != null ? All.IndexOf(Front) : -1;
            if (why == "breach" && front >= 0 && Drop(front)) Plugin.Log.LogInfo("[siege] The front door's breached: its shutter comes down.");
            // Without the camera alarm nothing else works them for you: they're worked by hand.
            if (Time.time >= alarmQuietUntil && HideoutCopy.Unlocked(SiegeUnlocks.CameraAlarm) && SiegeRules.AlarmShutters)
            {
                alarmQuietUntil = Time.time + 25f;
                for (int i = 0; i < All.Count; i++) Drop(i);
            }
            else if (!HideoutCopy.Unlocked(SiegeUnlocks.CameraAlarm)) Plugin.Log.LogInfo($"[siege] Alarm ({why}): no camera alarm built, so the other shutters stay as they are.");
            if (dropped == 0) return;
            SiegeState.Set("shutters", new string(state));
            SiegeState.Announce(Loc.K("banner.shutters"), 2.5f);
            Net.Broadcast();
            Plugin.Log.LogInfo($"[siege] Alarm ({why}): {dropped} shutters down.");
        }

        // Down or up, and with it what stops them: on the moment it starts down, off the moment it starts up.
        private static void Show(Transform s, Rig rig, bool closed, bool now)
        {
            if (rig.Mark != null) rig.Mark.Closed = closed;
            var stops = s.Find("Hideout Siege shutter closed");
            if (stops != null) stops.gameObject.SetActive(closed);
            if (now) rig.Shown = closed ? 0f : 1f;
            Physics.SyncTransforms();
        }

        /// <summary>
        /// Every frame in every game: each as the host says ("shutters" = one 0 or 1 for each), rolling; the damage the
        /// host has counted ("shutterHits"); and any it says has been blown.
        /// </summary>
        internal static void Update()
        {
            if (All.Count == 0) return;
            string state = inHideout ? hideoutState : SiegeState.Get("shutters");
            var (hits, blows) = inHideout ? (none, none) : HitsShown();
            float seconds = Mathf.Max(.2f, SiegeRules.ShutterSeconds);
            for (int i = 0; i < All.Count && i < rigs.Count; i++)
            {
                var s = All[i];
                var rig = rigs[i];
                if (s == null) continue;
                // Blown on the host's say: once for each time it says.
                int blown = i < blows.Length ? blows[i] : 0;
                blownHere.TryGetValue(i, out int here);
                if (blown > here)
                {
                    blownHere[i] = blown;
                    if (s.gameObject.activeInHierarchy) { SiegeDecor.Blow(s); SiegePush.NotShutOut(); }
                    continue;
                }
                if (!s.gameObject.activeInHierarchy) continue;
                bool closed = i < state.Length && state[i] == '1';
                if (!closed) rig.ShutDoorAt = 0f;
                if (rig.Mark != null && rig.Mark.Closed != closed)
                {
                    // Coming down with its door open: the door swings shut first (or the door would stand through it), and
                    // it rolls once the door's had time to (Hideout Extensions' say they're shut as they start to swing).
                    // If the door doesn't shut (someone in the way), it comes down anyway once it's waited.
                    if (closed && rig.ShutDoorAt <= 0f && DoorOpen(rig)) { ShutDoor(rig); rig.ShutDoorAt = Time.unscaledTime + DoorShuts; }
                    if (closed && rig.ShutDoorAt > 0f && Time.unscaledTime < rig.ShutDoorAt) continue;
                    Show(s, rig, closed, false);
                    SiegeSounds.PlayAt(SiegeSounds.Clip("shutter") != null ? "shutter" : "powerdown", s.position + Vector3.up * 1.8f, seconds + .3f);
                    if (!inHideout) SiegePush.NotShutOut();
                }
                // 0 down, 1 rolled up.
                float want = closed ? 0f : 1f;
                int hit = i < hits.Length ? hits[i] : 0;
                // One that isn't moving and hasn't been hit since it was last put isn't touched.
                if (rig.Shown == want && rig.PosedHits == hit) continue;
                rig.Shown = Mathf.MoveTowards(rig.Shown, want, Time.deltaTime / seconds);
                Pose(s, rig, rig.Shown, hit);
            }
        }

        // Each slat where the clip has it this far up (0 down, 1 up), and the ones by the charge bent if it's been hit. At
        // rest (all the way up or down) it's the curtain as one mesh instead, made once and shared (Resting).
        private static void Pose(Transform s, Rig rig, float up, int hit)
        {
            rig.PosedHits = hit;
            if (places == null || rig.Slats == null) return;
            if (!TestSeparate && (up <= 0f || up >= 1f) && Resting(up >= 1f, hit, s.localScale.y) is Mesh still)
            {
                rig.Still.sharedMesh = still;
                // Rolled up it's inside its box, whose own shadow is the frame's: down, it casts one across the doorway.
                if (rig.StillLook != null) rig.StillLook.shadowCastingMode = up >= 1f ? UnityEngine.Rendering.ShadowCastingMode.Off : UnityEngine.Rendering.ShadowCastingMode.On;
                if (rig.Rolling) Rolling(rig, false);
                return;
            }
            if (!rig.Rolling) Rolling(rig, true);
            Frame(up, out int f0, out int f1, out float t);
            float charge = ChargeHeight / Mathf.Max(.01f, s.localScale.y);
            for (int b = 0; b < bones; b++)
            {
                PoseOf(b, f0, f1, t, up, hit, charge, out var place, out var turn);
                rig.Slats[b].localPosition = place;
                rig.Slats[b].localRotation = turn;
            }
        }

        // The slats drawn one by one (rolling), or the curtain as one (at rest).
        private static void Rolling(Rig rig, bool rolling)
        {
            rig.Rolling = rolling;
            foreach (var look in rig.SlatLooks) if (look != null) look.enabled = rolling;
            if (rig.StillLook != null) rig.StillLook.enabled = !rolling;
        }

        // Where the clip is this far up (0 down, 1 up): between frame f0 and f1, t of the way.
        private static void Frame(float up, out int f0, out int f1, out float t)
        {
            float f = Mathf.Clamp01(1f - up) * (frames - 1);
            f0 = Mathf.Min((int)f, frames - 1);
            f1 = Mathf.Min(f0 + 1, frames - 1);
            t = f - f0;
        }

        // One slat (or the bar, the last), in the curtain's space.
        private static void PoseOf(int b, int f0, int f1, float t, float up, int hit, float charge, out Vector3 place, out Quaternion turn)
        {
            place = Vector3.Lerp(places[f0, b], places[f1, b], t);
            turn = Quaternion.Slerp(turns[f0, b], turns[f1, b], t);
            if (hit <= 0 || b >= bones - 1) return;
            // Pushed in and tipped where the charge was, by a set amount for each slat (the same in every game), more for
            // each charge, and only while it's down in the doorway.
            float near = 1f - Mathf.Abs(places[frames - 1, b].y - charge) / .32f;
            if (near <= 0f) return;
            float down = 1f - Mathf.Clamp01(up);
            float amount = near * down * Mathf.Min(hit, 3) * (.6f + .4f * ((b * 37) % 7) / 6f);
            place += new Vector3(0f, 0f, -.035f * amount);
            turn = Quaternion.AngleAxis(((b % 2 == 0) ? 9f : -6f) * amount, Vector3.right) * turn;
        }

        // The resting curtains: one up, one down, and one down and dented for each number of charges (up to 3) and height
        // of shutter (the dent's at a set height, so it's further up a shorter one's slats). Made the first time wanted.
        private static Mesh restingUp, restingDown;
        private static readonly Dictionary<(int Hits, int Tall), Mesh> dented = new Dictionary<(int, int), Mesh>();
        private static bool cantRest;

        private static Mesh Resting(bool up, int hit, float scaleY)
        {
            if (cantRest || slatMesh == null || barMesh == null) return null;
            try
            {
                // Rolled up, the dents don't show (they're only while it's down): the same as unhit.
                if (up) return restingUp != null ? restingUp : restingUp = Curtain(1f, 0, scaleY, "up");
                if (hit <= 0) return restingDown != null ? restingDown : restingDown = Curtain(0f, 0, scaleY, "down");
                var key = (Mathf.Min(hit, 3), Mathf.RoundToInt(scaleY * 1000f));
                if (!dented.TryGetValue(key, out var mesh) || mesh == null) dented[key] = mesh = Curtain(0f, key.Item1, scaleY, $"dented {key.Item1}");
                return mesh;
            }
            catch (Exception e)
            {
                // Drawn slat by slat as before, then.
                cantRest = true;
                Plugin.Log.LogWarning("[siege] Couldn't put a shutter's slats together, so they're drawn one by one: " + e.Message);
                return null;
            }
        }

        private static Mesh Curtain(float up, int hit, float scaleY, string what)
        {
            Frame(up, out int f0, out int f1, out float t);
            float charge = ChargeHeight / Mathf.Max(.01f, scaleY);
            var parts = new CombineInstance[bones - 1];
            for (int b = 0; b < bones - 1; b++)
            {
                PoseOf(b, f0, f1, t, up, hit, charge, out var place, out var turn);
                parts[b] = new CombineInstance { mesh = slatMesh, transform = Matrix4x4.TRS(place, turn, Vector3.one) };
            }
            var slats = new Mesh();
            slats.CombineMeshes(parts, true, true);
            PoseOf(bones - 1, f0, f1, t, up, hit, charge, out var barAt, out var barTurn);
            // Two parts, as the slats and the bar have a look each.
            var mesh = new Mesh { name = "Hideout Siege shutter curtain (" + what + ")" };
            mesh.CombineMeshes(new[]
            {
                new CombineInstance { mesh = slats, transform = Matrix4x4.identity },
                new CombineInstance { mesh = barMesh, transform = Matrix4x4.TRS(barAt, barTurn, Vector3.one) },
            }, false, true);
            Object.Destroy(slats);
            mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>On the host: this one (or all of them, -1) up or down.</summary>
        internal static void Set(int index, bool? closed)
        {
            if (!SiegePower.Has(SiegePower.Shutters)) { SiegeState.Notify(Loc.T("notice.noShutterPower"), 2.5f); return; }
            var state = SiegeState.Get("shutters").PadRight(All.Count, '0').ToCharArray();
            for (int i = 0; i < All.Count; i++)
                if (index < 0 || i == index) state[i] = (closed ?? state[i] != '1') ? '1' : '0';
            SiegeState.Set("shutters", new string(state));
            Net.Broadcast();
        }

        internal static int IndexOf(Transform s) => All.IndexOf(s);

        internal static bool InHideout => inHideout;

        /// <summary>In the hideout: its switch rolls it up or down, here alone.</summary>
        internal static EFT.UI.AvailableInteractionState HideoutActions(SiegeShutterSwitch at, GamePlayerOwner owner)
        {
            int index = All.IndexOf(at.Shutter);
            if (!inHideout || index < 0) return null;
            bool closed = !IsOpen(at.Shutter);
            return new EFT.UI.AvailableInteractionState
            {
                Actions = new List<EFT.UI.InteractionAction>
                {
                    new EFT.UI.InteractionAction
                    {
                        Name = Loc.T(closed ? "console.shutterUp" : "console.shutterDown"),
                        Action = new System.Action(() =>
                        {
                            var state = hideoutState.PadRight(All.Count, '0').ToCharArray();
                            state[index] = state[index] == '1' ? '0' : '1';
                            hideoutState = new string(state);
                            owner.Player.UpdateInteractionCast();
                        }),
                    },
                }.ToIl2CppList(),
            };
        }

        internal static bool AnyClosed => SiegeState.Get("shutters").Contains('1');

        // ---- charges ------------------------------------------------------------------------------------------------

        // "shutterHits" = "charges it takes|hits.blows,hits.blows,...", one pair for each shutter in the same order as
        // "shutters": the charges on it since it was last blown, and how many times it's been blown. Only the host counts.
        private static (int Limit, int[] Hits, int[] Blows) Hits()
        {
            string said = SiegeState.Get("shutterHits");
            int bar = said.IndexOf('|');
            int limit = bar > 0 && int.TryParse(said.Substring(0, bar), out int l) ? l : Charges;
            var hits = new int[All.Count];
            var blows = new int[All.Count];
            if (bar >= 0)
            {
                var pairs = said.Substring(bar + 1).Split(',');
                for (int i = 0; i < All.Count && i < pairs.Length; i++)
                {
                    var two = pairs[i].Split('.');
                    if (two.Length > 0) int.TryParse(two[0], out hits[i]);
                    if (two.Length > 1) int.TryParse(two[1], out blows[i]);
                }
            }
            return (Math.Max(1, limit), hits, blows);
        }

        // The host's count as last read, read again only when it changes (Update wants it every frame).
        private static readonly int[] none = new int[0];
        private static string hitsRead;
        private static int hitsFor = -1;
        private static int[] hitsShown = none, blowsShown = none;

        private static (int[] Hits, int[] Blows) HitsShown()
        {
            string said = SiegeState.Get("shutterHits");
            if (said != hitsRead || hitsFor != All.Count)
            {
                (_, hitsShown, blowsShown) = Hits();
                hitsRead = said;
                hitsFor = All.Count;
            }
            return (hitsShown, blowsShown);
        }

        private static int Charges => Mathf.Clamp(SiegeRules.ShutterCharges, 1, 9);

        /// <summary>On the host: shot through (they'd no charges left). It goes, in every game, as if it had been blown.</summary>
        internal static void GiveWay(Transform shutter)
        {
            int index = All.IndexOf(shutter);
            if (index < 0 || Net.IsClient) return;
            var (_, hits, blows) = Hits();
            hits[index] = 0;
            blows[index]++;
            blownHere[index] = blows[index];
            SiegeState.Set("shutterHits", Charges + "|" + string.Join(",", hits.Select((h, i) => h + "." + blows[i])));
            SiegeDecor.Blow(shutter);
            SiegePush.NotShutOut();
            Net.Broadcast();
        }

        /// <summary>
        /// A charge has gone off on this shutter (in every game, as the blast happens). On the host it's counted: true if it
        /// holds (bent, with a banner), false if that was the last charge it takes and it goes now. Another player's game
        /// never blows it here: it goes when the host's count says so (Update), so a game that joins late agrees.
        /// </summary>
        internal static bool Holds(Transform shutter)
        {
            int index = All.IndexOf(shutter);
            if (index < 0) return false;
            if (Net.IsClient) return true;
            var (_, hits, blows) = Hits();
            int limit = Charges;
            hits[index]++;
            bool holds = hits[index] < limit;
            if (!holds)
            {
                hits[index] = 0;
                blows[index]++;
                blownHere[index] = blows[index];
            }
            SiegeState.Set("shutterHits", limit + "|" + string.Join(",", hits.Select((h, i) => h + "." + blows[i])));
            if (holds)
            {
                int left = limit - hits[index];
                SiegeState.Announce(left == 1 ? Loc.K("banner.shutterHolding") : Loc.K("banner.shutterHoldingMore", left), 3f);
                Plugin.Log.LogInfo($"[siege] The shutter at {shutter.position:F1} holds: {hits[index]} of {limit} charges.");
            }
            Net.Broadcast();
            return holds;
        }
    }

    /// <summary>The switch on a shutter.</summary>
    internal sealed class SiegeShutterSwitch : InteractableObject
    {
        public SiegeShutterSwitch(System.IntPtr pointer) : base(pointer) { }

        internal Transform Shutter;
    }
}
