using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Comfort.Common;
using EFT;
using HarmonyLib;
using System.Text.Json.Serialization;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using System.Reflection;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    /// <summary>
    /// Security monitors: the three on the Surveillance area's desks, and any placed with Hideout Interiors on a wall or a desk.
    /// Once Surveillance is built they show your cameras (yours and the hideout's own), live, in the hideout and in a siege
    /// (where they need the cameras' power): each screen one after another, or one camera you've set it to. Using one puts the
    /// cameras full screen (in the hideout to look round and try their ways of seeing; in a siege it's the Security console,
    /// with the shutters and the battery too), or sets which camera that screen shows. The pictures come from one small camera
    /// that's only drawn while you're near a monitor and a few times a second, so they cost next to nothing.
    /// </summary>
    internal static class SiegeMonitors
    {
        internal const string WallKey = "hideoutsiege.monitor", DeskKey = "hideoutsiege.monitordesk";
        internal const int Limit = 4;
        private const float Near = 15f, DrawEvery = .2f, NextCameraAfter = 6f;
        // Pictures drawn each time (one camera's picture drawn is about what a monitor costs).
        private const int DrawsEachTime = 2;
        // Surveillance's furniture: its monitors are copies of the Intelligence Center's (SiegeFurnish), named as theirs are.
        private const string Furniture = "Hideout Siege furniture", FurnitureMonitor = "PC_monitor (1)", FurnitureScreen = "Hideout Siege screen";
        private const string MonitorZone = "Hideout Siege monitor desk";

        // The picture of the cameras in turn, and one for each camera a screen's been set to.
        private sealed class Feed
        {
            internal RenderTexture Picture;
            internal Material Look;
            internal Transform Camera;
        }

        private static RenderTexture feed;
        private static Camera eye;
        private static Material live, dark;
        private static readonly List<Transform> monitors = new List<Transform>();
        private static readonly List<Renderer> screens = new List<Renderer>();
        // The cameras to show, as they were at the last look (once a second): finding them is too dear for every frame.
        private static List<Transform> cams = new List<Transform>();
        // Which camera each screen's set to, of those (none: it shows them in turn), and the pictures that takes.
        private static readonly Dictionary<Transform, Transform> setTo = new Dictionary<Transform, Transform>();
        private static readonly Dictionary<string, Feed> fixedFeeds = new Dictionary<string, Feed>();
        private static readonly List<Feed> drawing = new List<Feed>();
        private static bool anyInTurn;
        private static int nextFixed;
        private static readonly Plane[] frustum = new Plane[6];
        private static float nextLook, nextDraw, nextCamera;
        private static int camera;
        private static bool showing, built;
        /// <summary>For the test driver: the feed's drawn wherever you are.</summary>
        internal static bool TestNear;

        internal static void Offer()
        {
            SiegeDecor.Offer(WallKey, Loc.T("decor.monitor"), Limit, () => Look("Hideout Siege monitor (decor)", false), "Other");
            SiegeDecor.Offer(DeskKey, Loc.T("decor.monitorDesk"), Limit, () => Look("Hideout Siege desk monitor (decor)", true), "Other");
        }

        // A dark frame with a screen in it, facing the way it's placed (forward). The desk one stands on a foot; the wall one hangs
        // from its bottom edge, for Interiors' arrows to lift onto a wall.
        private static GameObject Look(string name, bool desk)
        {
            var root = new GameObject(name) { layer = LayerMask.NameToLayer("LowPolyCollider") };
            float lift = desk ? .28f : 0f;
            if (desk)
            {
                Box(root.transform, "foot", new Vector3(0f, .01f, 0f), new Vector3(.28f, .02f, .2f), new Color(.08f, .08f, .08f));
                Box(root.transform, "neck", new Vector3(0f, .14f, -.03f), new Vector3(.05f, .26f, .04f), new Color(.08f, .08f, .08f));
            }
            Box(root.transform, "frame", new Vector3(0f, lift + .2f, 0f), new Vector3(.66f, .4f, .05f), new Color(.06f, .06f, .065f));
            var screen = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(screen.GetComponent<Collider>());
            screen.name = "screen";
            screen.layer = root.layer;
            screen.transform.SetParent(root.transform, false);
            // A quad shows its face along -z: turned round, it faces the way the monitor does.
            screen.transform.localPosition = new Vector3(0f, lift + .2f, .027f);
            screen.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            screen.transform.localScale = new Vector3(.6f, .34f, 1f);
            screen.GetComponent<MeshRenderer>().sharedMaterial = Dark();
            return root;
        }

        private static void Box(Transform parent, string name, Vector3 at, Vector3 size, Color colour)
        {
            var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(part.GetComponent<Collider>());
            part.name = name;
            part.layer = parent.gameObject.layer;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = at;
            part.transform.localScale = size;
            part.GetComponent<MeshRenderer>().material.color = colour;
        }

        private static Shader ScreenShader() => Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Texture") ?? Shader.Find("Legacy Shaders/Diffuse");

        private static Material Dark()
        {
            if (dark == null) dark = new Material(ScreenShader()) { name = "Hideout Siege monitor (off)", color = new Color(.02f, .03f, .035f) };
            return dark;
        }

        private static Material Live()
        {
            if (feed == null) feed = new RenderTexture(384, 216, 16) { name = "Hideout Siege monitor feed" };
            if (live == null) live = new Material(ScreenShader()) { name = "Hideout Siege monitor (on)", mainTexture = feed, color = Color.white };
            return live;
        }

        private static Feed FixedFeed(string key)
        {
            if (fixedFeeds.TryGetValue(key, out var f) && f.Picture != null) return f;
            var picture = new RenderTexture(384, 216, 16) { name = "Hideout Siege monitor feed (" + key + ")" };
            f = new Feed { Picture = picture, Look = new Material(ScreenShader()) { name = "Hideout Siege monitor (" + key + ")", mainTexture = picture, color = Color.white } };
            fixedFeeds[key] = f;
            return f;
        }

        // ---- what there is to show ----------------------------------------------------------------------------------

        private static List<Transform> placed = new List<Transform>();
        private static float placedAt = -10f;

        /// <summary>
        /// In the hideout, the cameras: yours (placed with Hideout Interiors) and the hideout's own that are up (the Security
        /// station's at level 3). Looked for at most once a second.
        /// </summary>
        internal static List<Transform> Placed()
        {
            if (Time.unscaledTime - placedAt >= 1f || placed.Any(c => c == null))
            {
                placedAt = Time.unscaledTime;
                placed = SiegeDecor.Raw(SiegeCctv.DecorKey).Concat(SiegeDecor.Raw(SiegeCctv.WallKey)).Where(c => c != null && c.gameObject.activeInHierarchy)
                    .Concat(SiegeCctv.GameCameras()).ToList();
            }
            return placed;
        }

        private static int surveillance;
        private static float surveillanceAt = -10f;

        /// <summary>Your Surveillance area's level, in the hideout (looked at every two seconds at most).</summary>
        internal static int Surveillance()
        {
            if (Time.unscaledTime - surveillanceAt < 2f) return surveillance;
            surveillanceAt = Time.unscaledTime;
            try { surveillance = HideoutCopy.OwnLevels().TryGetValue(SiegeAreas.Surveillance, out int level) ? level : 0; }
            catch (Exception) { surveillance = 0; }
            return surveillance;
        }

        // The cameras come with Surveillance: until it's built, the monitors have nothing to show.
        private static bool Built() => SiegeLauncher.InSiege ? HideoutCopy.Unlocked(SiegeUnlocks.Cctv) : Surveillance() >= 1;

        // The cameras the monitors show: in a siege, those working; in the hideout, every one there is.
        private static List<Transform> Cameras() => SiegeLauncher.InSiege ? SiegeCctv.Cameras.Where(SiegeCctv.Working).ToList() : Placed().ToList();

        // ---- which camera each screen shows (kept per profile, for the siege too) ----------------------------------------

        private static Dictionary<string, string> choices = new Dictionary<string, string>();
        private static string choicesFile;

        private static string ChoicesFile()
        {
            string id = null;
            try { if (TarkovApplication.Exist(out TarkovApplication app)) id = app.Session?.Profile?.Id; }
            catch (Exception) { }
            return string.IsNullOrEmpty(id) ? null : Path.Combine(BepInEx.Paths.ConfigPath, $"jrs.hideoutsiege.screens.{SharedLayouts.FileId(id)}.json");
        }

        private static Dictionary<string, string> Choices()
        {
            string file = ChoicesFile();
            if (file == choicesFile) return choices;
            choicesFile = file;
            choices = new Dictionary<string, string>();
            try { if (file != null && File.Exists(file)) choices = Json.Read<Dictionary<string, string>>(File.ReadAllText(file)) ?? choices; }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't read which camera each screen shows: " + e.Message); }
            return choices;
        }

        private static void Save()
        {
            try { if (choicesFile != null) File.WriteAllText(choicesFile, Json.Write(choices, true)); }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't keep which camera each screen shows: " + e.Message); }
        }

        // A screen's name for that: which of Surveillance's monitors, or Hideout Interiors' id for a placed one.
        private static string ScreenKey(Transform monitor)
        {
            if (monitor.name == FurnitureMonitor) return "desk:" + monitor.GetSiblingIndex();
            return "placed:" + (SiegeDecor.IdOf(monitor) ?? FormattableString.Invariant($"{monitor.position.x:F1},{monitor.position.y:F1},{monitor.position.z:F1}"));
        }

        // Which camera this screen's set to, if it's one there is now.
        private static Transform SetTo(Transform monitor) => monitor != null && setTo.TryGetValue(monitor, out var c) && c != null ? c : null;

        private static void Choose(Transform monitor, Transform cam)
        {
            var all = Choices();
            string key = ScreenKey(monitor);
            if (cam == null) all.Remove(key);
            else all[key] = SiegeCctv.KeyOf(cam);
            Save();
            Survey();
            Plugin.Log.LogInfo($"[siege] The screen at {monitor.position:F1} shows {(cam == null ? "every camera in turn" : "the camera at " + cam.position.ToString("F1"))}.");
        }

        // The next camera along on this screen, after the last back to all of them in turn.
        private static void Step(Transform monitor)
        {
            var now = SetTo(monitor);
            int next = now == null ? 0 : cams.IndexOf(now) + 1;
            Choose(monitor, next >= 0 && next < cams.Count ? cams[next] : null);
        }

        // ---- every frame ----------------------------------------------------------------------------------------------

        /// <summary>Every frame: the monitors found (once a second), their screens on or off, and the pictures drawn while you're near one.</summary>
        internal static void Update()
        {
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            var me = world?.MainPlayer;
            if (me == null) { Stop(); return; }
            float now = Time.unscaledTime;
            if (now >= nextLook) Survey();
            if (monitors.Count == 0) { Stop(); return; }
            bool near = TestNear;
            Vector3 at0 = me.Position;
            for (int i = 0; i < monitors.Count && !near; i++)
                if (monitors[i] != null && (monitors[i].position - at0).sqrMagnitude < Near * Near) near = true;
            bool power = built && (!SiegeLauncher.InSiege || SiegePower.Has(SiegePower.Cameras));
            var cameras = power && near ? cams : null;
            bool on = cameras != null && cameras.Count > 0;
            if (on != showing)
            {
                showing = on;
                foreach (var m in monitors) Screen(m, on);
                if (!on && eye != null) eye.enabled = false;
            }
            if (!on) return;
            if (eye == null)
            {
                eye = new GameObject("Hideout Siege monitor eye").AddComponent<Camera>();
                eye.enabled = false;
                Live();
                eye.fieldOfView = 78f;
                eye.nearClipPlane = .05f;
                eye.farClipPlane = 60f;
                // A small picture on a screen: none of the full view's extras.
                eye.allowHDR = false;
                eye.allowMSAA = false;
                eye.useOcclusionCulling = true;
                // What a camera looks at lit a little: in the dark, the screens looked switched off.
                eye.gameObject.AddComponent<SiegeCamModes.Lift>();
                eye.gameObject.AddComponent<SiegeLean.SeeAll>();
                Object.DontDestroyOnLoad(eye.gameObject);
            }
            if (Camera.main != null) eye.cullingMask = Camera.main.cullingMask;
            if (now >= nextCamera || camera >= cameras.Count)
            {
                nextCamera = now + NextCameraAfter;
                camera = (camera + 1) % cameras.Count;
            }
            if (now < nextDraw) return;
            nextDraw = now + DrawEvery;
            // Only while a screen's in sight: near one with your back to it, there's nobody to draw it for.
            if (!TestNear && !ScreenInView()) return;
            var shadows = QualitySettings.shadows;
            try
            {
                QualitySettings.shadows = ShadowQuality.Disable;
                int draws = 0;
                if (anyInTurn)
                {
                    var shown = cameras[camera];
                    if (shown == null) nextCamera = 0f;
                    else { Draw(shown, feed); draws++; }
                }
                // The screens set to one camera, a few each time, in turn.
                for (int i = 0; i < drawing.Count && draws < DrawsEachTime; i++, draws++)
                {
                    var f = drawing[nextFixed++ % drawing.Count];
                    if (f.Camera != null) Draw(f.Camera, f.Picture);
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] The monitors' picture: " + e.Message); nextDraw = now + 5f; }
            finally { QualitySettings.shadows = shadows; }
        }

        private static void Draw(Transform cam, RenderTexture into)
        {
            var (at, look) = SiegeCctv.View(cam);
            eye.transform.SetPositionAndRotation(at, look);
            eye.targetTexture = into;
            eye.Render();
        }

        // Once a second, and when a screen's changed: the monitors there are, each one fitted, the cameras, and which each shows.
        private static void Survey()
        {
            nextLook = Time.unscaledTime + 1f;
            built = Built();
            monitors.Clear();
            screens.Clear();
            foreach (var m in SiegeDecor.Raw(WallKey).Concat(SiegeDecor.Raw(DeskKey)).Where(m => m != null))
            {
                Fit(m);
                monitors.Add(m);
            }
            foreach (var m in OnTheDesks())
            {
                FitFurniture(m);
                monitors.Add(m);
            }
            foreach (var m in monitors)
            {
                var r = Glass(m)?.GetComponent<Renderer>();
                if (r != null) screens.Add(r);
            }
            cams = monitors.Count > 0 && built ? Cameras() : new List<Transform>();
            // Which each screen shows: a camera it's set to, while there is that camera; otherwise all of them in turn.
            setTo.Clear();
            drawing.Clear();
            anyInTurn = false;
            var all = Choices();
            var byKey = new Dictionary<string, Transform>();
            foreach (var c in cams) { string k = SiegeCctv.KeyOf(c); if (k != null && !byKey.ContainsKey(k)) byKey[k] = c; }
            foreach (var m in monitors)
            {
                if (all.TryGetValue(ScreenKey(m), out string want) && want != null && byKey.TryGetValue(want, out var cam))
                {
                    setTo[m] = cam;
                    var f = FixedFeed(want);
                    f.Camera = cam;
                    if (!drawing.Contains(f)) drawing.Add(f);
                }
                else anyInTurn = true;
                Screen(m, showing);
            }
        }

        // Whether any monitor's screen is in the view of the camera you're looking through.
        private static bool ScreenInView()
        {
            var view = Camera.main;
            if (view == null) return true;
            GeometryUtility.CalculateFrustumPlanes(view, frustum);
            foreach (var r in screens)
                if (r != null && GeometryUtility.TestPlanesAABB(frustum, r.bounds)) return true;
            return false;
        }

        // ---- the monitors ---------------------------------------------------------------------------------------------

        // The screen a monitor shows the picture on: a placed one's own, or the one put over the glass of one on Surveillance's desks.
        private static Transform Glass(Transform monitor) => monitor == null ? null : monitor.Find("screen") ?? monitor.Find(FurnitureScreen);

        // The Surveillance area's furniture, here (the hideout's, or the siege's copy of it).
        private static Transform Holder() =>
            SiegeAreas.PartOf.TryGetValue(SiegeAreas.Surveillance, out var part) && part != null ? part.transform.Find(Furniture) : null;

        /// <summary>Whether the Surveillance area here has its monitors (each its own console in a siege).</summary>
        internal static bool HasDeskMonitors()
        {
            var holder = Holder();
            if (holder == null) return false;
            for (int i = 0; i < holder.childCount; i++)
                if (holder.GetChild(i).name == FurnitureMonitor) return true;
            return false;
        }

        // The monitors on the Surveillance area's desks.
        private static IEnumerable<Transform> OnTheDesks()
        {
            var holder = Holder();
            if (holder == null) yield break;
            for (int i = 0; i < holder.childCount; i++)
            {
                var child = holder.GetChild(i);
                if (child.name == FurnitureMonitor) yield return child;
            }
        }

        // One of Surveillance's monitors: a screen over its glass, shown only while there's a picture (otherwise its own shows),
        // and somewhere in front of it to use it. The monitor stands with its own z up and faces its own -y. Its parts (the
        // glass, the model) are turned 5 degrees about its z inside it: the glass (its "bal_glass") is 0.497 by 0.314 m, its
        // middle at (0.0035, -0.007, 0.237) in theirs. A screen square to the monitor itself sank behind the glass along
        // one side, and the monitor's own picture showed there.
        private static readonly Quaternion PartsTurn = new Quaternion(0f, 0f, -.044f, .999f).normalized;
        private static readonly Vector3 GlassMiddle = new Vector3(.0035f, -.007f, .237f), GlassSize = new Vector3(.497f, .314f, 1f);
        private const float InFrontOfGlass = .003f;

        private static void FitFurniture(Transform monitor)
        {
            if (monitor.Find(FurnitureScreen) == null)
            {
                var screen = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Object.Destroy(screen.GetComponent<Collider>());
                screen.name = FurnitureScreen;
                screen.layer = monitor.gameObject.layer;
                screen.transform.SetParent(monitor, false);
                // Turned as the glass is (its own part's turn, if the copy kept it), just in front of it. A quad shows its
                // face along its -z: that along the glass's -y, the quad's up its z.
                var glass = monitor.Find("bal_glass");
                Quaternion turn = glass != null ? glass.localRotation : PartsTurn;
                Vector3 from = glass != null ? glass.localPosition : Vector3.zero;
                screen.transform.localPosition = from + turn * (GlassMiddle + new Vector3(0f, -InFrontOfGlass, 0f));
                screen.transform.localRotation = turn * Quaternion.LookRotation(Vector3.up, Vector3.forward);
                screen.transform.localScale = GlassSize;
                var r = screen.GetComponent<MeshRenderer>();
                r.sharedMaterial = Live();
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.enabled = false;
            }
            if (monitor.Find(MonitorZone) == null)
            {
                var zone = new GameObject(MonitorZone) { layer = LayerMask.NameToLayer("Interactive") };
                zone.transform.SetParent(monitor, false);
                // The whole of the monitor and the desk in front of it, out toward you (in metres, whatever the monitor's
                // scale): 0.85 m across (they stand 0.9 apart, so each is its own), from the desk to over its top, and from
                // just behind the glass to 0.45 m in front of it. A thin one over the glass was hard to look at: the look
                // went past it, or met the area's own box first (see LookThroughAreaPatch).
                zone.transform.localPosition = new Vector3(0f, -.2f, .2f);
                Vector3 lossy = zone.transform.lossyScale;
                var box = zone.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = new Vector3(.85f / Mathf.Max(.01f, Mathf.Abs(lossy.x)), .5f / Mathf.Max(.01f, Mathf.Abs(lossy.y)), .6f / Mathf.Max(.01f, Mathf.Abs(lossy.z)));
                var desk = zone.AddComponent<SiegeRoomDesk>();
                desk.Room = SiegeRooms.Surveillance;
                desk.Screen = monitor;
                // In a siege each monitor's the console now, not the desk in front of them.
                if (SiegeLauncher.InSiege) SiegeAreas.ScreensAreConsoles();
            }
        }

        // Hideout Interiors strips scripts off what it places: each monitor's screen is given its picture, and a place to use
        // it, by this mod.
        private static void Fit(Transform monitor)
        {
            foreach (var r in monitor.GetComponentsInChildren<Renderer>(true)) r.enabled = true;
            if (monitor.Find(MonitorZone) == null)
            {
                var zone = new GameObject(MonitorZone) { layer = LayerMask.NameToLayer("Interactive") };
                zone.transform.SetParent(monitor, false);
                var screen = monitor.Find("screen");
                zone.transform.localPosition = (screen != null ? screen.localPosition : new Vector3(0f, .2f, 0f)) + new Vector3(0f, 0f, .3f);
                var box = zone.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = new Vector3(.8f, .6f, .6f);
                var desk = zone.AddComponent<SiegeRoomDesk>();
                desk.Room = SiegeRooms.Surveillance;
                desk.Screen = monitor;
                Plugin.Log.LogInfo($"[siege] A security monitor at {monitor.position:F1} is somewhere to watch the cameras.");
            }
        }

        private static void Screen(Transform monitor, bool on)
        {
            var screen = Glass(monitor);
            var r = screen != null ? screen.GetComponent<Renderer>() : null;
            if (r == null) return;
            var cam = SetTo(monitor);
            var look = cam != null && fixedFeeds.TryGetValue(SiegeCctv.KeyOf(cam) ?? "", out var f) ? f.Look : Live();
            // On Surveillance's own monitors ours is only over the glass while there's a picture.
            if (screen.name == FurnitureScreen) { r.sharedMaterial = look; r.enabled = on; }
            else r.sharedMaterial = on ? look : Dark();
        }

        // ---- using one ----------------------------------------------------------------------------------------------------

        /// <summary>
        /// At a monitor (Surveillance's or one you've placed): in the hideout, the cameras full screen; in a siege, the console.
        /// Then which camera this screen shows: the next one along, or all of them in turn again.
        /// </summary>
        internal static EFT.UI.AvailableInteractionState ActionsFor(SiegeRoomDesk desk, GamePlayerOwner owner)
        {
            var actions = new List<EFT.UI.InteractionAction>();
            var monitor = desk != null ? desk.Screen : null;
            var shows = SetTo(monitor);
            // Watching from a screen set to one camera starts on that camera.
            Action watch = () => { if (shows != null) SiegeCctvView.Want(shows); SiegeCctvView.Open(); };
            if (SiegeLauncher.InSiege)
            {
                var console = SiegeConsole.ActionsFor(owner);
                if (console != null)
                    foreach (var a in console.Actions)
                    {
                        if (a.Name == Loc.T("console.cameras")) { var open = a.Action; a.Action = new System.Action(() => { if (shows != null) SiegeCctvView.Want(shows); open?.Invoke(); }); }
                        actions.Add(a);
                    }
            }
            else
            {
                bool ready = Surveillance() >= 1;
                int count = ready ? Placed().Count : 0;
                actions.Add(new EFT.UI.InteractionAction
                {
                    Name = !ready ? Loc.T("console.camerasNotBuilt") : count == 0 ? Loc.T("console.camerasNone") : Loc.T("console.cameras"),
                    Disabled = !ready || count == 0,
                    Action = new System.Action(() => { watch(); owner.Player.UpdateInteractionCast(); }),
                });
            }
            if (monitor != null && built && cams.Count > 0)
            {
                string now = shows == null ? Loc.T("screen.inTurn") : Loc.T("cam.number", (cams.IndexOf(shows) + 1).ToString("00"));
                actions.Add(new EFT.UI.InteractionAction { Name = Loc.T("screen.next", now), Action = new System.Action(() => { Step(monitor); owner.Player.UpdateInteractionCast(); }) });
                if (shows != null)
                    actions.Add(new EFT.UI.InteractionAction { Name = Loc.T("screen.allInTurn"), Action = new System.Action(() => { Choose(monitor, null); owner.Player.UpdateInteractionCast(); }) });
            }
            return actions.Count == 0 ? null : new EFT.UI.AvailableInteractionState { Actions = actions.ToIl2CppList() };
        }

        private static void Stop()
        {
            if (eye != null) Object.Destroy(eye.gameObject);
            eye = null;
            if (showing) foreach (var m in monitors) Screen(m, false);
            showing = false;
            monitors.Clear();
            screens.Clear();
            cams.Clear();
            setTo.Clear();
            drawing.Clear();
        }
    }

    /// <summary>
    /// A hideout area's own box (the one that gives "Switch to (SECURITY)" and the like) stands round the area, and the
    /// look stopped at it from outside: Surveillance's monitors inside it, and a shutter's switch in one, were hard to use
    /// ("Switch to" showed instead). Where the look meets an area's box, it carries on to one of this mod's own boxes behind
    /// it, within reach. Anything else it meets first (a door, loot) keeps it.
    /// </summary>
    internal sealed class LookThroughAreaPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(GameWorld), nameof(GameWorld.FindInteractable));

        private static int mask = -1;
        private static readonly Il2CppStructArray<RaycastHit> hits = new Il2CppStructArray<RaycastHit>(16);

        [PatchPostfix]
        private static void Postfix(Ray ray, ref RaycastHit hit, ref GameObject __result)
        {
            try
            {
                // Asked every frame you look at something, in every raid: only a siege has these.
                if (__result == null || !SiegeLauncher.InSiege) return;
                if (__result.GetComponentInParent<EFT.Hideout.IHideoutAreaWrapper>() == null) return;
                if (mask < 0) mask = LayerMask.GetMask("Interactive");
                float reach = EFTHardSettings.Instance.LOOT_RAYCAST_DISTANCE + EFTHardSettings.Instance.BEHIND_CAST;
                int n = Physics.RaycastNonAlloc(ray, hits, reach, mask, QueryTriggerInteraction.Collide);
                int best = -1;
                for (int i = 0; i < n; i++)
                {
                    var c = hits[i].collider;
                    if (c == null || (c.GetComponent<SiegeRoomDesk>() == null && c.GetComponent<SiegeShutterSwitch>() == null)) continue;
                    if (best < 0 || hits[i].distance < hits[best].distance) best = i;
                }
                if (best < 0) return;
                __result = hits[best].collider.gameObject;
                hit = hits[best];
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Looking past an area's box: " + e.Message); }
        }
    }
}
