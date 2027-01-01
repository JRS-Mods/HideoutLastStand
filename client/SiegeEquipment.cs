using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.Ballistics;
using EFT.Interactive;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace HideoutSiege
{
    /// <summary>
    /// A blast shield: a heavy plate on castors, bent in three, with a vision slot. It stops bullets, and stood behind it
    /// you're spared most of a blast. They go round it, or blow it like the rest. Placed with Hideout Interiors.
    /// </summary>
    internal static class SiegeShield
    {
        internal const string DecorKey = "hideoutsiege.shield";
        internal const int Limit = 3;
        private const float Width = .9f, Height = 1.25f, Thick = .05f, SlotLow = 1.02f, SlotHigh = 1.09f, SlotHalf = .13f;
        private static Mesh mesh;
        private static Material look;
        private static bool loaded;

        internal sealed class Mark : MonoBehaviour { public Mark(System.IntPtr pointer) : base(pointer) { } }

        internal static void Offer() => SiegeDecor.Offer(DecorKey, Loc.T("decor.shield"), Limit, () => Look("Hideout Siege blast shield (decor)"), "Other");

        private static GameObject Look(string name)
        {
            if (!loaded)
            {
                loaded = true;
                try { (mesh, look) = SiegeDecor.Model("shield", false, .2f, .3f); }
                catch (Exception e) { mesh = null; Plugin.Log.LogWarning("[siege] Couldn't load the blast shield's model, so it's a plain block: " + e.Message); }
            }
            return SiegeDecor.Shape(name, mesh, look, new Vector3(Width, Height, .1f), new Color(.2f, .21f, .21f));
        }

        internal static void Arm()
        {
            int armed = 0;
            foreach (var shield in SiegeDecor.Placed(DecorKey, Limit))
            {
                if (shield.GetComponent<NavMeshObstacle>() != null || SiegeDecor.InTheWay(shield, "blast shield")) continue;
                foreach (var c in shield.GetComponentsInChildren<Collider>(true)) c.enabled = false;
                SiegeDecor.Solid(shield, new Vector3(0f, Height / 2f, 0f), new Vector3(Width, Height, .1f));
                SiegeDefences.BulletBox(shield, new Vector3(0f, SlotLow / 2f, 0f), new Vector3(Width, SlotLow, Thick), MaterialType.MetalThick);
                SiegeDefences.BulletBox(shield, new Vector3(0f, (SlotHigh + Height) / 2f, 0f), new Vector3(Width, Height - SlotHigh, Thick), MaterialType.MetalThick);
                foreach (float side in new[] { -1f, 1f })
                    SiegeDefences.BulletBox(shield, new Vector3(side * (Width / 2f + SlotHalf) / 2f, (SlotLow + SlotHigh) / 2f, 0f), new Vector3(Width / 2f - SlotHalf, SlotHigh - SlotLow, Thick), MaterialType.MetalThick);
                SiegeDecor.Block(shield.gameObject, new Vector3(0f, Height / 2f, -.2f), new Vector3(Width + .2f, Height, .7f));
                shield.gameObject.AddComponent<Mark>();
                SiegeDecor.Blocks(shield);
                armed++;
            }
            if (armed > 0) { Physics.SyncTransforms(); Plugin.Log.LogInfo($"[siege] {armed} blast shields of yours are in the hideout."); }
        }

        /// <summary>How much of a blast at <paramref name="at"/> reaches someone at <paramref name="who"/>: a quarter of it behind a shield.</summary>
        internal static float Spared(Vector3 at, Vector3 who)
        {
            foreach (var s in SiegeDecor.Standing())
            {
                if (s == null || s.GetComponent<Mark>() == null) continue;
                // Close behind it, and it between them and the blast.
                if ((s.position - who).sqrMagnitude > 1.6f * 1.6f) continue;
                Vector3 toBlast = at - who, toShield = s.position - who;
                toBlast.y = toShield.y = 0f;
                if (Vector3.Dot(toBlast.normalized, toShield.normalized) > .5f && toShield.magnitude < toBlast.magnitude) return .25f;
            }
            return 1f;
        }
    }

    /// <summary>
    /// Security cameras (with Surveillance built): placed with Hideout Interiors, watched at a monitor, the Security station
    /// or the Surveillance desk. Each is the game's own security camera (the Security station's at level 3), copied from the
    /// hideout: on its wall bracket, put wherever you like with Hideout Interiors (lifted with its arrows onto a wall, the
    /// ceiling or a shelf, and turned with its rings), or on a post to stand on the floor. It sees the way its lens points.
    /// They need power, from the generator or the emergency battery, and a blast or a saboteur puts one out.
    /// </summary>
    internal static class SiegeCctv
    {
        internal const string DecorKey = "hideoutsiege.cctv", WallKey = "hideoutsiege.cctvwall";
        internal const int Limit = 4;
        internal sealed class Wall : MonoBehaviour { public Wall(System.IntPtr pointer) : base(pointer) { } }
        private static Mesh mesh;
        private static Material look;
        private static bool loaded;
        internal static readonly List<Transform> Cameras = new List<Transform>();

        internal static void Offer()
        {
            SiegeDecor.Offer(DecorKey, Loc.T("decor.camera"), Limit, () => Look("Hideout Siege camera (decor)"), "Other");
            SiegeDecor.Offer(WallKey, Loc.T("decor.wallCamera"), Limit, () => WallLook("Hideout Siege wall camera (decor)"), "Other");
        }

        // The game's own security camera (tools\cctv\extract.py), on top of a slim post of this height.
        private const float Post = 1.6f;
        private static Mesh head;
        private static Material headLook, postLook;

        private static GameObject Look(string name)
        {
            Load();
            if (head == null && SiegeGameProps.Find(SiegeGameProps.Camera, SiegeGameProps.CameraPart) == null)
                return SiegeDecor.Shape(name, mesh, look, new Vector3(.2f, 2f, .2f), new Color(.78f, .77f, .73f));
            return Build(name);
        }

        // ---- the game's camera --------------------------------------------------------------------------------------

        internal const string GameCamera = "Hideout Siege game camera";
        // The hideout's own cameras are named this ("CameraStreet", "CameraStreet (1)"...): the Security station's seven at
        // level 3, the shooting range's three at its level 2.
        internal const string GameCameraName = "CameraStreet";

        private static readonly List<Transform> gameCams = new List<Transform>();
        private static Object gameCamsFrom;

        /// <summary>
        /// The hideout's own security cameras that are up (their station built that far), hooked up to the monitors with
        /// yours: looked for once a scene, under the Security station and the shooting range only.
        /// </summary>
        internal static List<Transform> GameCameras()
        {
            if (gameCamsFrom == null || gameCams.Any(c => c == null))
            {
                gameCams.Clear();
                gameCamsFrom = null;
                foreach (var area in Object.FindObjectsOfType<EFT.Hideout.HideoutArea>(true))
                {
                    var type = area != null && area.AreaTemplate != null ? area.AreaTemplate.Type : (EAreaType)(-1);
                    if (type != EAreaType.Security && type != EAreaType.ShootingRange) continue;
                    // Ours are copies of the Library: never these.
                    if (area.name.StartsWith("Hideout Siege area")) continue;
                    gameCamsFrom = area;
                    gameCams.AddRange(area.GetComponentsInChildren<Transform>(true)
                        .Where(t => t.name.StartsWith(GameCameraName) && t.Find(SiegeGameProps.CameraPart) != null));
                }
                // The same order in every game (a camera's put out by its number).
                gameCams.Sort((a, b) => string.CompareOrdinal(a.parent?.parent?.parent?.name + "/" + a.name, b.parent?.parent?.parent?.name + "/" + b.name));
            }
            return gameCams.Where(c => c != null && c.gameObject.activeInHierarchy).ToList();
        }

        /// <summary>Whether this is a camera: one of yours (placed) or one of the hideout's own.</summary>
        internal static bool IsCamera(Transform t) =>
            t != null && (t.Find(GameCamera) != null || t.GetComponent<Wall>() != null || (t.name.StartsWith(GameCameraName) && t.Find(SiegeGameProps.CameraPart) != null)
                || t.name.StartsWith("Hideout Siege camera") || t.name.StartsWith("Hideout Siege wall camera"));

        /// <summary>A camera's name for keeping which screen shows it: Hideout Interiors' id for one of yours (the same in the
        /// hideout and a siege), its own name for one of the hideout's.</summary>
        internal static string KeyOf(Transform camera)
        {
            if (camera == null) return null;
            if (camera.name.StartsWith(GameCameraName) && camera.Find(SiegeGameProps.CameraPart) != null) return "game:" + camera.name;
            return SiegeDecor.IdOf(camera) ?? FormattableString.Invariant($"at:{camera.position.x:F1},{camera.position.y:F1},{camera.position.z:F1}");
        }
        // The game's camera in its own space: it hangs off its plate (at y = 0) and looks down -y, +z its way up. Its lens is
        // here, looking this way (a little below level).
        private static readonly Vector3 LensAt = new Vector3(0f, -.277f, .061f), LensLooks = new Vector3(0f, -.98f, -.19f);
        // Turned to look along +z with +y up: its plate's back is at z = 0 and the bottom of it this far below its middle.
        private static readonly Quaternion Upright = Quaternion.Euler(-90f, 0f, 0f);
        private const float PlateFoot = .044f;

        // A copy of the game's camera on this, its plate's back at the given place's z, its bottom at its y. Null if the
        // hideout hasn't one to copy.
        private static Transform GameHead(Transform on, Vector3 at)
        {
            var copy = SiegeGameProps.Copy(SiegeGameProps.Camera, SiegeGameProps.CameraPart);
            if (copy == null) return null;
            copy.name = GameCamera;
            copy.transform.SetParent(on, false);
            copy.transform.localPosition = at + new Vector3(0f, PlateFoot, 0f);
            copy.transform.localRotation = Upright;
            return copy.transform;
        }

        // The bracket camera: the game's own, on its bracket. Its plate's back is at z = 0 and its foot at y = 0, so it sits
        // flat on whatever it's put against; where it goes and which way it looks are up to you. (Without the game's to
        // copy, a head of our own on an arm out from a plate.)
        private static GameObject WallLook(string name)
        {
            Load();
            var root = new GameObject(name) { layer = LayerMask.NameToLayer("LowPolyCollider") };
            root.AddComponent<Wall>();
            if (GameHead(root.transform, Vector3.zero) != null) return root;
            var mount = new GameObject("mount") { layer = root.layer }.transform;
            mount.SetParent(root.transform, false);
            Part(mount, "plate", new Vector3(0f, .09f, .01f), new Vector3(.12f, .18f, .02f));
            Part(mount, "arm", new Vector3(0f, .09f, .12f), new Vector3(.035f, .035f, .2f));
            var camera = new GameObject("camera") { layer = root.layer };
            camera.transform.SetParent(mount, false);
            camera.transform.localPosition = new Vector3(0f, .11f, .2f);
            if (head != null)
            {
                camera.AddComponent<MeshFilter>().sharedMesh = head;
                camera.AddComponent<MeshRenderer>().sharedMaterial = headLook;
            }
            else Part(camera.transform, "box", new Vector3(0f, .05f, .1f), new Vector3(.1f, .1f, .25f));
            return root;
        }

        private static void Part(Transform parent, string name, Vector3 at, Vector3 size)
        {
            var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(part.GetComponent<Collider>());
            part.name = name;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = at;
            part.transform.localScale = size;
            var renderer = part.GetComponent<MeshRenderer>();
            if (postLook == null) postLook = new Material(renderer.sharedMaterial) { name = "Hideout Siege camera post", color = new Color(.46f, .47f, .48f) };
            renderer.sharedMaterial = postLook;
        }

        internal static bool OnWall(Transform camera) => camera != null && camera.GetComponent<Wall>() != null;

        private static void Load()
        {
            if (!loaded)
            {
                loaded = true;
                try { (head, headLook) = SiegeDecor.Model("cctv_cam", false, .3f, .45f); }
                catch (Exception e) { head = null; Plugin.Log.LogInfo("[siege] No game camera model (" + e.Message + "): the plain one."); }
                if (head == null)
                    try { (mesh, look) = SiegeDecor.Model("cctv", false, 0f, .35f); }
                    catch (Exception e) { mesh = null; Plugin.Log.LogWarning("[siege] Couldn't load the camera's model: " + e.Message); }
            }
        }

        private static GameObject Build(string name)
        {
            var root = new GameObject(name) { layer = LayerMask.NameToLayer("LowPolyCollider") };
            var post = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(post.GetComponent<Collider>());
            post.name = "post";
            post.transform.SetParent(root.transform, false);
            post.transform.localPosition = new Vector3(0f, Post / 2f, 0f);
            post.transform.localScale = new Vector3(.05f, Post, .05f);
            var renderer = post.GetComponent<MeshRenderer>();
            if (postLook == null) postLook = new Material(renderer.sharedMaterial) { name = "Hideout Siege camera post", color = new Color(.46f, .47f, .48f) };
            renderer.sharedMaterial = postLook;
            // The game's camera on the post's front, near its top; or a head of our own on top of it.
            if (GameHead(root.transform, new Vector3(0f, Post - .19f, .025f)) != null) return root;
            var camera = new GameObject("camera") { layer = root.layer };
            camera.transform.SetParent(root.transform, false);
            camera.transform.localPosition = new Vector3(0f, Post, 0f);
            camera.AddComponent<MeshFilter>().sharedMesh = head;
            camera.AddComponent<MeshRenderer>().sharedMaterial = headLook;
            return root;
        }

        internal static void Reset()
        {
            Cameras.Clear();
            // What the last siege had out: a camera put out at the same number this time must still go out.
            shownOut = "";
            SiegeCamModes.Reset();
        }

        internal static void Arm()
        {
            Cameras.Clear();
            var placed = SiegeDecor.Placed(DecorKey, Limit);
            placed.AddRange(SiegeDecor.Placed(WallKey, Limit));
            if (!HideoutCopy.Unlocked(SiegeUnlocks.Cctv)) { foreach (var c in placed) c.gameObject.SetActive(false); SiegeDecor.NotBuilt(Loc.T("decor.camera"), placed.Count); if (placed.Count > 0) Plugin.Log.LogInfo("[siege] Your cameras aren't wired up: build CCTV at the Security station."); return; }
            foreach (var c in placed)
            {
                foreach (var col in c.GetComponentsInChildren<Collider>(true)) col.enabled = false;
                Cameras.Add(c);
            }
            // The hideout's own cameras (the Security station's at level 3) are wired up with yours.
            var own = GameCameras();
            Cameras.AddRange(own);
            if (own.Count > 0) Plugin.Log.LogInfo($"[siege] {own.Count} of the hideout's own cameras are hooked up too.");
            // (The tablet's raid page took a still from each camera here; with the tablet unhooked nothing shows them, so they
            // aren't taken: a render and a JPEG written for each camera at every siege's start.)
            if (Cameras.Count > 0) Plugin.Log.LogInfo($"[siege] {Cameras.Count} cameras are watching.");
        }

        /// <summary>Where a camera looks from, and which way.</summary>
        internal static (Vector3 Eye, Quaternion Look) View(Transform camera)
        {
            // The game's camera (one of the hideout's own, or ours, a copy of it): from just in front of its lens, the way the
            // lens points, rolled with it.
            var game = camera.name.StartsWith(GameCameraName) ? camera : camera.Find(GameCamera);
            if (game != null)
            {
                Vector3 looks = game.TransformDirection(LensLooks).normalized;
                return (game.TransformPoint(LensAt) + looks * .06f, Quaternion.LookRotation(looks, game.TransformDirection(Vector3.forward)));
            }
            // A bracket camera: from its head's lens, the way its head points however it's been placed and turned (the game's
            // camera looks forward and down, as on the post).
            var head = OnWall(camera) ? camera.Find("mount/camera") : null;
            if (head != null)
                return Loaded() != null
                    ? (head.TransformPoint(new Vector3(0f, .26f, .22f)), head.rotation * Quaternion.Euler(30f, 0f, 0f))
                    : (head.TransformPoint(new Vector3(0f, .05f, .25f)), head.rotation * Quaternion.Euler(12f, 0f, 0f));
            return Posted(camera);
        }

        private static (Vector3 Eye, Quaternion Look) Posted(Transform camera) => Loaded() != null
            // From the game camera's lens, looking the way it points (forward and down).
            ? (camera.TransformPoint(new Vector3(0f, Post + .26f, .22f)), camera.rotation * Quaternion.Euler(30f, 0f, 0f))
            : (camera.TransformPoint(new Vector3(0f, 1.95f, .27f)), camera.rotation * Quaternion.Euler(12f, 0f, 0f));

        private static Mesh Loaded() { Load(); return head; }

        internal static bool Working(Transform camera) => camera != null && camera.gameObject.activeInHierarchy && SiegePower.Has(SiegePower.Cameras);

        // How far a camera sees someone, and how far either side of where it points.
        internal const float Reach = 14f, HalfAngle = 42f;

        /// <summary>
        /// On the host: which working cameras have one of theirs in sight, and how many each, as "index:count,..." (empty
        /// for none). Watching the monitors is no use while you're fighting, so this is what the HUD tells you instead.
        /// "index:count:x:z:y" a camera, then the middle of those it sees (x and z to the metre, so it changes less often). Not those still waiting outside to come in.
        /// </summary>
        internal static string Spotting(IEnumerable<BotOwner> attackers)
        {
            if (Cameras.Count == 0) return "";
            var bots = attackers.Where(b => b != null && !b.IsDead && b.GetPlayer != null && !SiegeDirector.Waiting.Contains(b)).ToList();
            if (bots.Count == 0) return "";
            int mask = LayerMask.GetMask("HighPolyCollider", "LowPolyCollider", "Terrain");
            var parts = new List<string>();
            for (int i = 0; i < Cameras.Count; i++)
            {
                if (!Working(Cameras[i])) continue;
                var (eye, look) = View(Cameras[i]);
                var seen = bots.Where(b => Sees(eye, look, b.Position, mask)).ToList();
                if (seen.Count == 0) continue;
                // Where they are (the middle of those it sees), so every screen can say which room and which way.
                var mid = seen.Aggregate(Vector3.zero, (sum, b) => sum + b.Position) / seen.Count;
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                parts.Add(i + ":" + seen.Count + ":" + mid.x.ToString("F0", inv) + ":" + mid.z.ToString("F0", inv) + ":" + mid.y.ToString("F1", inv));
            }
            return string.Join(",", parts);
        }

        /// <summary>Someone standing here is in a camera's sight: near enough, in front of its lens, nothing in between.</summary>
        internal static bool Sees(Vector3 eye, Quaternion look, Vector3 feet, int mask)
        {
            Vector3 chest = feet + Vector3.up * 1.3f, to = chest - eye;
            if (to.sqrMagnitude > Reach * Reach) return false;
            Vector3 flatTo = new Vector3(to.x, 0f, to.z), flatLook = look * Vector3.forward;
            flatLook.y = 0f;
            if (Vector3.Angle(flatTo, flatLook) > HalfAngle) return false;
            return !Physics.Linecast(eye, chest, mask, QueryTriggerInteraction.Ignore);
        }

        /// <summary>A blast near one puts it out (in every game, as blasts are).</summary>
        internal static void Blasted(Vector3 at)
        {
            foreach (var c in Cameras.Where(c => c != null && c.gameObject.activeInHierarchy && (View(c).Eye - at).sqrMagnitude < 3.5f * 3.5f).ToList())
            {
                c.gameObject.SetActive(false);
                Plugin.Log.LogInfo($"[siege] A camera at {c.position:F1} is out.");
            }
        }

        /// <summary>On the host: a saboteur's put this one out.</summary>
        internal static void Wrecked(Transform camera)
        {
            int index = Cameras.IndexOf(camera);
            if (index < 0) return;
            string now = SiegeState.Get("camerasOut");
            SiegeState.Set("camerasOut", string.IsNullOrEmpty(now) ? index.ToString() : now + "," + index);
            Net.Broadcast();
        }

        // Every frame: the cameras the host says are out.
        private static string shownOut = "";

        internal static void Update()
        {
            string now = SiegeState.Get("camerasOut");
            if (now == shownOut) return;
            shownOut = now;
            foreach (string part in now.Split(','))
                if (int.TryParse(part, out int i) && i >= 0 && i < Cameras.Count && Cameras[i] != null) Cameras[i].gameObject.SetActive(false);
        }
    }

    /// <summary>The cameras' picture, full screen, at the Security station: left and right to switch, move or Escape to stop.</summary>
    internal static class SiegeCctvView
    {
        private static Camera eye;
        private static RenderTexture picture;
        private static int index;
        internal static bool Watching => eye != null;
        // Shown on the tablet's screen, not over the whole of yours: the tablet draws the picture and closes it.
        internal static bool Framed { get; private set; }
        internal static Texture Picture => picture;
        internal static Camera Eye => eye;
        internal static int Index => index;

        /// <summary>The next camera along (or back, under 0): put right as the picture's next placed.</summary>
        internal static void Step(int by) => index += by;

        // A camera to show next (one clicked on the tablet's map), whether the picture's up yet or not.
        private static Transform wanted;

        internal static void Want(Transform camera) => wanted = camera;

        internal static void OpenFramed()
        {
            Open(false);
            Framed = Watching;
        }
        private static GUIStyle corner;

        // Watching because you're down and the others fight on: no stopping it by moving.
        private static bool spectating, wasAlive = true;

        internal static void Open() => Open(false);

        private static void Open(bool dead)
        {
            if (eye != null) Close();
            spectating = dead;
            var working = Working();
            if (working.Count == 0) { SiegeState.Notify(!SiegeLauncher.InSiege || SiegeCctv.Cameras.Count == 0 ? Loc.T("cam.none") : Loc.T("cam.noneWorking"), 2.5f); return; }
            index = wanted != null ? Mathf.Max(0, working.IndexOf(wanted)) : 0;
            wanted = null;
            if (picture == null) picture = new RenderTexture(960, 540, 24) { name = "Hideout Siege CCTV" };
            eye = new GameObject("Hideout Siege CCTV eye").AddComponent<Camera>();
            eye.targetTexture = picture;
            eye.fieldOfView = 78f;
            eye.nearClipPlane = .05f;
            if (Camera.main != null) eye.cullingMask = Camera.main.cullingMask;
            eye.gameObject.AddComponent<SiegeCamModes.Boost>();
            eye.gameObject.AddComponent<SiegeLean.SeeAll>();
            Place(working[0]);
        }

        // In a siege, the cameras that work; in the hideout, the ones you've placed (to look round with, from Surveillance's monitors).
        private static List<Transform> Working() => SiegeLauncher.InSiege ? SiegeCctv.Cameras.Where(SiegeCctv.Working).ToList() : SiegeMonitors.Placed();

        private static bool InHideout => !SiegeLauncher.InSiege && Interop.IsHideout(Singleton<GameWorld>.Instance);

        private static void Place(Transform camera)
        {
            var (at, look) = SiegeCctv.View(camera);
            eye.transform.SetPositionAndRotation(at, look);
        }

        internal static void Close()
        {
            if (eye != null) Object.Destroy(eye.gameObject);
            eye = null;
            Framed = false;
        }

        internal static void Update()
        {
            var me = Singleton<GameWorld>.Instance?.MainPlayer;
            // In co-op, down while the others hold on: the cameras, for as long as the game keeps you here. (A client has the
            // host with them; HadPeers is only ever set on the host, so a client who went down never got the cameras.)
            bool alive = me != null && me.HealthController != null && me.HealthController.IsAlive;
            if (wasAlive && !alive && me != null && SiegeLauncher.InSiege && (Net.HadPeers || Net.IsClient) && SiegeDirector.Defenders().Any() && Working().Count > 0) Open(true);
            wasAlive = alive || me == null;
            if (eye == null) return;
            var working = Working();
            if (working.Count == 0 || me == null || (!alive && !spectating) || !(SiegeLauncher.InSiege || InHideout)) { Close(); return; }
            if (!Framed && (Input.GetKeyDown(KeyCode.Escape) || (!spectating && (Input.GetKeyDown(KeyCode.W) || Input.GetKeyDown(KeyCode.S))))) { Close(); return; }
            if (Input.GetKeyDown(KeyCode.RightArrow) || (!Framed && Input.GetKeyDown(KeyCode.D))) index++;
            if (Input.GetKeyDown(KeyCode.LeftArrow) || (!Framed && Input.GetKeyDown(KeyCode.A))) index--;
            if (Input.GetKeyDown(Plugin.CamModeKey.Value)) SiegeCamModes.Next();
            if (wanted != null) { index = Mathf.Max(0, working.IndexOf(wanted)); wanted = null; }
            index = (index % working.Count + working.Count) % working.Count;
            Place(working[index]);
        }

        internal static void Draw()
        {
            if (eye == null || Framed || Event.current.type != EventType.Repaint) return;
            if (corner == null) corner = SiegeUi.Style(TextAnchor.UpperLeft, true);
            float w = Screen.width, h = Screen.height, unit = h / 1080f;
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(0, 0, w, h), picture, ScaleMode.ScaleAndCrop);
            SiegeCamModes.Overlay(new Rect(0, 0, w, h), unit, eye);
            SiegeUi.Fill(new Rect(0, 0, w, h), new Color(.1f, .15f, .12f, .25f));
            SiegeUi.ScanLines(new Rect(0, 0, w, h), unit);
            var ink = new Color(.85f, .95f, .85f, .9f);
            SiegeUi.Text(new Rect(52 * unit, 40 * unit, w, 40 * unit), Loc.T("cam.number", (index + 1).ToString("00")), corner, 24 * unit, ink);
            SiegeUi.Text(new Rect(52 * unit, h - 76 * unit, w, 40 * unit), spectating ? Loc.T("cam.keysDown", Plugin.CamModeKey.Value) : Loc.T("cam.keys", Plugin.CamModeKey.Value), corner, 16 * unit, ink);
            if (SiegeCamModes.Any) SiegeUi.Text(new Rect(52 * unit, 76 * unit, w, 30 * unit), Loc.T("cam.mode", Plugin.CamModeKey.Value, SiegeCamModes.Name), corner, 16 * unit, ink);
        }
    }

    /// <summary>
    /// The emergency battery (with the Security station's unlock). Once the generator's off (switched off, tripped, or cut),
    /// it runs two of your systems for 5 minutes: the lights, the cameras, the shutters, the sentries. Chosen at the
    /// Security station's console; lights and cameras to start with. With the generator on, everything has power.
    /// </summary>
    internal static class SiegePower
    {
        internal const string Lights = "lights", Cameras = "cameras", Shutters = "shutters", Gun = "gun";
        internal const float Capacity = 300f;
        private static float drained;

        internal static bool Fitted => HideoutCopy.Unlocked(SiegeUnlocks.EmergencyPower);

        internal static void Reset() => drained = 0f;

        // "battery" = "seconds left|chosen,chosen", as the host says. Read again only when it changes: what has power is asked
        // every frame by each sentry, the cameras and the lights.
        private static string batteryRead;
        private static string[] chosenRead = { Lights, Cameras };
        private static float? leftRead;

        private static void ReadBattery()
        {
            string said = SiegeState.Get("battery");
            if (ReferenceEquals(said, batteryRead) || said == batteryRead) return;
            batteryRead = said;
            int bar = said.IndexOf('|');
            chosenRead = bar < 0 ? new[] { Lights, Cameras } : said.Substring(bar + 1).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            leftRead = bar > 0 && float.TryParse(said.Substring(0, bar), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float s) ? s : (float?)null;
        }

        private static string[] Chosen()
        {
            ReadBattery();
            return chosenRead;
        }

        internal static float Left
        {
            get
            {
                ReadBattery();
                return leftRead ?? (Fitted ? Capacity : 0f);
            }
        }

        internal static bool IsChosen(string system) => Array.IndexOf(Chosen(), system) >= 0;

        internal static bool OnBattery => SiegeGenerator.Off && Fitted && Left > 0f;

        /// <summary>Whether this system has power now.</summary>
        internal static bool Has(string system) => !SiegeGenerator.Off || (OnBattery && IsChosen(system));

        /// <summary>On the host, from the console: this system on the battery or off it (two at most).</summary>
        internal static void Toggle(string system)
        {
            var chosen = Chosen().ToList();
            if (chosen.Contains(system)) chosen.Remove(system);
            else
            {
                if (chosen.Count >= 2) chosen.RemoveAt(0);
                chosen.Add(system);
            }
            Publish(chosen);
        }

        private static void Publish(List<string> chosen)
        {
            SiegeState.Set("battery", Mathf.Max(0f, Capacity - drained).ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + "|" + string.Join(",", chosen));
            Net.Broadcast();
        }

        private static float nextSay;

        /// <summary>Every frame in every game: the lights as the battery has them; on the host, the battery running down.</summary>
        internal static void Update()
        {
            if (!SiegeLauncher.InSiege || !Fitted) return;
            if (!Net.IsClient && SiegeGenerator.Off && drained < Capacity)
            {
                drained += Time.deltaTime;
                if (Time.time >= nextSay || drained >= Capacity)
                {
                    nextSay = Time.time + 5f;
                    Publish(Chosen().ToList());
                    if (drained >= Capacity) { SiegeState.Announce(Loc.K("banner.batteryFlat"), 3f); Net.Broadcast(); }
                }
            }
            bool lit = !SiegeGenerator.Off || (OnBattery && IsChosen(Lights));
            if (lit && SiegeLights.PowerOut) SiegeLights.PowerBack();
            else if (!lit && !SiegeLights.PowerOut) SiegeLights.CutPower();
        }
    }

    /// <summary>
    /// The Security station in the siege, as a console: watch the cameras, roll every shutter down or up, and choose what
    /// the emergency battery runs. What it can do depends on what you've built there.
    /// </summary>
    internal static class SiegeConsole
    {
        internal static EFT.UI.AvailableInteractionState ActionsFor(GamePlayerOwner owner)
        {
            var actions = new List<EFT.UI.InteractionAction>();
            void Act(string name, Action action, bool disabled = false) => actions.Add(new EFT.UI.InteractionAction { Name = name, Disabled = disabled, Action = new System.Action(() => { action(); owner.Player.UpdateInteractionCast(); }) });
            if (HideoutCopy.Unlocked(SiegeUnlocks.Cctv))
                Act(SiegeCctv.Cameras.Count == 0 ? Loc.T("console.camerasNone") : SiegePower.Has(SiegePower.Cameras) ? Loc.T("console.cameras") : Loc.T("console.camerasNoPower"), SiegeCctvView.Open,
                    SiegeCctv.Cameras.Count == 0 || !SiegePower.Has(SiegePower.Cameras));
            if (SiegeShutters.All.Count > 0)
            {
                bool any = SiegeShutters.AnyClosed;
                Act(any ? Loc.T("console.shuttersUp") : Loc.T("console.shuttersDown"), () => Net.Act(any ? "shutters:open" : "shutters:close"), !SiegePower.Has(SiegePower.Shutters));
            }
            if (SiegePower.Fitted)
            {
                foreach (var (system, name) in new[] { (SiegePower.Lights, "power.lights"), (SiegePower.Cameras, "power.cameras"), (SiegePower.Shutters, "power.shutters"), (SiegePower.Gun, "power.gun") })
                    Act(Loc.T(SiegePower.IsChosen(system) ? "console.batteryRuns" : "console.batteryDoesnt", Loc.T(name)), () => Net.Act("battery:" + system));
                actions.Add(new EFT.UI.InteractionAction { Name = Loc.T(SiegePower.OnBattery ? "console.batteryRunning" : "console.batteryLeft", SiegeUi.Clock(SiegePower.Left)), Disabled = true, Action = new System.Action(() => { }) });
            }
            if (actions.Count == 0) return null;
            return new EFT.UI.AvailableInteractionState { Actions = actions.ToIl2CppList() };
        }

        internal static EFT.UI.AvailableInteractionState ShutterActions(SiegeShutterSwitch at, GamePlayerOwner owner)
        {
            int index = SiegeShutters.IndexOf(at.Shutter);
            bool closed = SiegeShutters.IsOpen(at.Shutter) == false;
            bool power = SiegePower.Has(SiegePower.Shutters);
            return new EFT.UI.AvailableInteractionState
            {
                Actions = new List<EFT.UI.InteractionAction>
                {
                    new EFT.UI.InteractionAction
                    {
                        Name = Loc.T(closed ? (power ? "console.shutterUp" : "console.shutterUpNoPower") : power ? "console.shutterDown" : "console.shutterDownNoPower"),
                        Disabled = !power || index < 0,
                        Action = new System.Action(() => { Net.Act("shutter:" + index); owner.Player.UpdateInteractionCast(); }),
                    },
                }.ToIl2CppList(),
            };
        }

        /// <summary>On the host: what was asked of the console.</summary>
        internal static bool Do(string action)
        {
            if (action == "shutters:open") { SiegeShutters.Set(-1, false); return true; }
            if (action == "shutters:close") { SiegeShutters.Set(-1, true); return true; }
            if (action.StartsWith("shutter:") && int.TryParse(action.Substring(8), out int i)) { SiegeShutters.Set(i, null); return true; }
            if (action.StartsWith("battery:")) { SiegePower.Toggle(action.Substring(8)); return true; }
            return false;
        }
    }
}
