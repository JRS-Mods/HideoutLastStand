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

        internal sealed class Mark : MonoBehaviour { }

        internal static void Offer() => SiegeDecor.Offer(DecorKey, "Blast shield", Limit, () => Look("Hideout Siege blast shield (decor)"), "Other");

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
    /// Security cameras (with the Security station's CCTV): placed with Hideout Interiors, watched at the Security station.
    /// They need power, from the generator or the emergency battery, and a blast or a saboteur puts one out.
    /// </summary>
    internal static class SiegeCctv
    {
        internal const string DecorKey = "hideoutsiege.cctv";
        internal const int Limit = 4;
        private static Mesh mesh;
        private static Material look;
        private static bool loaded;
        internal static readonly List<Transform> Cameras = new List<Transform>();

        internal static void Offer() => SiegeDecor.Offer(DecorKey, "Security camera", Limit, () => Look("Hideout Siege camera (decor)"), "Other");

        private static GameObject Look(string name)
        {
            if (!loaded)
            {
                loaded = true;
                try { (mesh, look) = SiegeDecor.Model("cctv", false, 0f, .35f); }
                catch (Exception e) { mesh = null; Plugin.Log.LogWarning("[siege] Couldn't load the camera's model: " + e.Message); }
            }
            return SiegeDecor.Shape(name, mesh, look, new Vector3(.2f, 2f, .2f), new Color(.78f, .77f, .73f));
        }

        internal static void Reset() => Cameras.Clear();

        internal static void Arm()
        {
            Cameras.Clear();
            var placed = SiegeDecor.Placed(DecorKey, Limit);
            if (!HideoutCopy.Unlocked(SiegeUnlocks.Cctv)) { foreach (var c in placed) c.gameObject.SetActive(false); if (placed.Count > 0) Plugin.Log.LogInfo("[siege] Your cameras aren't wired up: build CCTV at the Security station."); return; }
            foreach (var c in placed)
            {
                foreach (var col in c.GetComponentsInChildren<Collider>(true)) col.enabled = false;
                Cameras.Add(c);
            }
            if (Cameras.Count > 0) Plugin.Log.LogInfo($"[siege] {Cameras.Count} cameras are watching.");
        }

        /// <summary>Where a camera looks from, and which way.</summary>
        internal static (Vector3 Eye, Quaternion Look) View(Transform camera) =>
            (camera.TransformPoint(new Vector3(0f, 1.95f, .27f)), camera.rotation * Quaternion.Euler(12f, 0f, 0f));

        internal static bool Working(Transform camera) => camera != null && camera.gameObject.activeInHierarchy && SiegePower.Has(SiegePower.Cameras);

        /// <summary>A blast near one puts it out (in every game, as blasts are).</summary>
        internal static void Blasted(Vector3 at)
        {
            foreach (var c in Cameras.Where(c => c != null && c.gameObject.activeInHierarchy && (c.position + Vector3.up * 1.9f - at).sqrMagnitude < 3.5f * 3.5f).ToList())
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
        private static GUIStyle corner;

        // Watching because you're down and the others fight on: no stopping it by moving.
        private static bool spectating, wasAlive = true;

        internal static void Open() => Open(false);

        private static void Open(bool dead)
        {
            spectating = dead;
            var working = Working();
            if (working.Count == 0) { SiegeState.Notify(SiegeCctv.Cameras.Count == 0 ? "You've no cameras" : "No camera's working", 2.5f); return; }
            index = 0;
            if (picture == null) picture = new RenderTexture(960, 540, 24) { name = "Hideout Siege CCTV" };
            eye = new GameObject("Hideout Siege CCTV eye").AddComponent<Camera>();
            eye.targetTexture = picture;
            eye.fieldOfView = 78f;
            eye.nearClipPlane = .05f;
            if (Camera.main != null) eye.cullingMask = Camera.main.cullingMask;
            Place(working[0]);
        }

        private static List<Transform> Working() => SiegeCctv.Cameras.Where(SiegeCctv.Working).ToList();

        private static void Place(Transform camera)
        {
            var (at, look) = SiegeCctv.View(camera);
            eye.transform.SetPositionAndRotation(at, look);
        }

        internal static void Close()
        {
            if (eye != null) Object.Destroy(eye.gameObject);
            eye = null;
        }

        internal static void Update()
        {
            var me = Singleton<GameWorld>.Instance?.MainPlayer;
            // In co-op, down while the others hold on: the cameras, for as long as the game keeps you here.
            bool alive = me != null && me.HealthController != null && me.HealthController.IsAlive;
            if (wasAlive && !alive && me != null && SiegeLauncher.InSiege && Net.HadPeers && SiegeDirector.Defenders().Any() && Working().Count > 0) Open(true);
            wasAlive = alive || me == null;
            if (eye == null) return;
            var working = Working();
            if (working.Count == 0 || me == null || (!alive && !spectating) || !SiegeLauncher.InSiege) { Close(); return; }
            if (Input.GetKeyDown(KeyCode.Escape) || (!spectating && (Input.GetKeyDown(KeyCode.W) || Input.GetKeyDown(KeyCode.S)))) { Close(); return; }
            if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D)) index++;
            if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A)) index--;
            index = (index % working.Count + working.Count) % working.Count;
            Place(working[index]);
        }

        internal static void Draw()
        {
            if (eye == null || Event.current.type != EventType.Repaint) return;
            if (corner == null) corner = SiegeUi.Style(TextAnchor.UpperLeft, true);
            float w = Screen.width, h = Screen.height, unit = h / 1080f;
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(0, 0, w, h), picture, ScaleMode.ScaleAndCrop);
            SiegeUi.Fill(new Rect(0, 0, w, h), new Color(.1f, .15f, .12f, .25f));
            GUI.DrawTextureWithTexCoords(new Rect(0, 0, w, h), SiegeUi.Lines, new Rect(0f, 0f, 1f, h / (Mathf.Max(2f, 3f * unit) * 2f)));
            var ink = new Color(.85f, .95f, .85f, .9f);
            SiegeUi.Text(new Rect(52 * unit, 40 * unit, w, 40 * unit), $"CAM {index + 1:00}", corner, 24 * unit, ink);
            SiegeUi.Text(new Rect(52 * unit, h - 76 * unit, w, 40 * unit), spectating ? "YOU'RE DOWN: WATCHING THE OTHERS      LEFT / RIGHT  SWITCH" : "LEFT / RIGHT  SWITCH      MOVE  STOP WATCHING", corner, 16 * unit, ink);
        }
    }

    /// <summary>
    /// Motion sensors (with the Security station's unlock): placed with Hideout Interiors, each marks anyone who moves within
    /// 6 metres of it, with a beep. Checked by the host.
    /// </summary>
    internal static class SiegeSensors
    {
        internal const string DecorKey = "hideoutsiege.sensor";
        internal const int Limit = 4;
        private const float Range = 6f;
        private static Mesh mesh;
        private static Material look;
        private static bool loaded;
        private static readonly List<Transform> sensors = new List<Transform>();
        private static readonly Dictionary<Transform, float> quietUntil = new Dictionary<Transform, float>();

        internal static void Offer() => SiegeDecor.Offer(DecorKey, "Motion sensor", Limit, () => Look("Hideout Siege motion sensor (decor)"), "Other");

        private static GameObject Look(string name)
        {
            if (!loaded)
            {
                loaded = true;
                try { (mesh, look) = SiegeDecor.Model("sensor", false, 0f, .35f); }
                catch (Exception e) { mesh = null; Plugin.Log.LogWarning("[siege] Couldn't load the motion sensor's model: " + e.Message); }
            }
            return SiegeDecor.Shape(name, mesh, look, new Vector3(.2f, .6f, .2f), new Color(.82f, .8f, .76f));
        }

        internal static void Arm()
        {
            sensors.Clear();
            quietUntil.Clear();
            var placed = SiegeDecor.Placed(DecorKey, Limit);
            if (!HideoutCopy.Unlocked(SiegeUnlocks.MotionSensors)) { foreach (var s in placed) s.gameObject.SetActive(false); return; }
            foreach (var s in placed) { foreach (var col in s.GetComponentsInChildren<Collider>(true)) col.enabled = false; sensors.Add(s); }
        }

        /// <summary>On the host, now and then: anyone of theirs moving by a sensor.</summary>
        internal static void Check(IEnumerable<BotOwner> attackers)
        {
            if (sensors.Count == 0) return;
            foreach (var s in sensors)
            {
                if (s == null || !s.gameObject.activeInHierarchy || (quietUntil.TryGetValue(s, out float q) && Time.time < q)) continue;
                var bot = attackers.FirstOrDefault(b => b != null && !b.IsDead && !SiegeDirector.Waiting.Contains(b) && (b.Position - s.position).sqrMagnitude < Range * Range
                    && b.GetPlayer != null && b.GetPlayer.Velocity.sqrMagnitude > .2f);
                if (bot == null) continue;
                quietUntil[s] = Time.time + 5f;
                SiegeSounds.Play("beep");
                SiegeMarkers.Breach(bot.Position, "MOTION");
            }
        }
    }

    /// <summary>
    /// Security shutters (with the Security station's unlock): a steel shutter you place in a doorway with Hideout Interiors.
    /// Open, they're rolled up out of the way; closed, nothing gets through, and they blow it like a barricade. Opened and
    /// closed at it, or all at once from the Security station's console, while there's power for them.
    /// </summary>
    internal static class SiegeShutters
    {
        internal const string DecorKey = "hideoutsiege.shutter";
        internal const int Limit = 3;
        private const float DoorWidth = 1.4f, DoorHeight = 2.0f, Rolls = 1.6f;
        private static Mesh frameMesh, doorMesh;
        private static Material look;
        private static bool loaded;
        internal static readonly List<Transform> All = new List<Transform>();
        private static readonly Dictionary<Transform, float> shown = new Dictionary<Transform, float>();

        internal sealed class Mark : MonoBehaviour { internal bool Closed; }

        internal static void Offer() => SiegeDecor.Offer(DecorKey, "Security shutter", Limit, () => Look("Hideout Siege security shutter (decor)"), "Other");

        private static GameObject Look(string name)
        {
            if (!loaded)
            {
                loaded = true;
                try
                {
                    (frameMesh, look) = SiegeDecor.Model("shutter_frame", false, .6f, .3f);
                    (doorMesh, _) = SiegeDecor.Model("shutter_door", false, .6f, .3f);
                }
                catch (Exception e) { frameMesh = doorMesh = null; Plugin.Log.LogWarning("[siege] Couldn't load the shutter's model: " + e.Message); }
            }
            var root = SiegeDecor.Shape(name, frameMesh, look, new Vector3(1.5f, 2.3f, .3f), new Color(.52f, .53f, .53f));
            if (doorMesh != null)
            {
                var door = new GameObject("door");
                door.transform.SetParent(root.transform, false);
                door.AddComponent<MeshFilter>().sharedMesh = doorMesh;
                door.AddComponent<MeshRenderer>().sharedMaterial = look;
            }
            return root;
        }

        internal static void Reset()
        {
            All.Clear();
            shown.Clear();
        }

        /// <summary>Whether this defence is a shutter rolled up: not in anyone's way.</summary>
        internal static bool IsOpen(Transform b) => b != null && b.GetComponent<Mark>() is Mark m && !m.Closed;

        internal static void Arm()
        {
            All.Clear();
            var placed = SiegeDecor.Placed(DecorKey, Limit);
            if (!HideoutCopy.Unlocked(SiegeUnlocks.Shutters)) { foreach (var s in placed) s.gameObject.SetActive(false); if (placed.Count > 0) Plugin.Log.LogInfo("[siege] Your shutters aren't fitted: build them at the Security station."); return; }
            foreach (var s in placed)
            {
                if (s.GetComponent<Mark>() != null) continue;
                foreach (var c in s.GetComponentsInChildren<Collider>(true)) c.enabled = false;
                // The parts that only stand while it's down: they're the door's.
                var door = s.Find("door") ?? s;
                var closed = new GameObject("Hideout Siege shutter closed").transform;
                closed.SetParent(s, false);
                SiegeDecor.Solid(closed, new Vector3(0f, DoorHeight / 2f, 0f), new Vector3(DoorWidth, DoorHeight, .1f));
                SiegeDefences.BulletBox(closed, new Vector3(0f, DoorHeight / 2f, 0f), new Vector3(DoorWidth, DoorHeight, .05f), MaterialType.MetalThin);
                SiegeDecor.Block(closed.gameObject, new Vector3(0f, DoorHeight / 2f, 0f), new Vector3(DoorWidth + .1f, DoorHeight, .4f));
                var zone = new GameObject("Hideout Siege shutter switch") { layer = LayerMask.NameToLayer("Interactive") };
                zone.transform.SetParent(s, false);
                zone.transform.localPosition = new Vector3(.85f, 1.2f, .3f);
                var box = zone.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = new Vector3(.4f, .5f, .6f);
                zone.AddComponent<SiegeShutterSwitch>().Shutter = s;
                s.gameObject.AddComponent<Mark>();
                SiegeDecor.Blocks(s);
                All.Add(s);
                Show(s, false, true);
            }
            if (All.Count > 0) { Physics.SyncTransforms(); Plugin.Log.LogInfo($"[siege] {All.Count} security shutters, rolled up."); }
        }

        // The door down or up, and with it what stops them.
        private static void Show(Transform s, bool closed, bool now)
        {
            var mark = s.GetComponent<Mark>();
            if (mark != null) mark.Closed = closed;
            var stops = s.Find("Hideout Siege shutter closed");
            if (stops != null) stops.gameObject.SetActive(closed);
            if (now) shown[s] = closed ? 0f : 1f;
            Physics.SyncTransforms();
        }

        /// <summary>Every frame in every game: each as the host says ("shutters" = one 0 or 1 for each), rolling smoothly.</summary>
        internal static void Update()
        {
            if (All.Count == 0) return;
            string state = SiegeState.Get("shutters");
            for (int i = 0; i < All.Count; i++)
            {
                var s = All[i];
                if (s == null || !s.gameObject.activeInHierarchy) continue;
                bool closed = i < state.Length && state[i] == '1';
                var mark = s.GetComponent<Mark>();
                if (mark != null && mark.Closed != closed) { Show(s, closed, false); SiegeSounds.Play("powerdown"); SiegePush.NotShutOut(); }
                // 0 down, 1 rolled up.
                shown.TryGetValue(s, out float at);
                float want = closed ? 0f : 1f;
                at = Mathf.MoveTowards(at, want, Time.deltaTime / 1.5f);
                shown[s] = at;
                var door = s.Find("door");
                if (door != null)
                {
                    door.localPosition = new Vector3(0f, at * Rolls, 0f);
                    door.localScale = new Vector3(1f, Mathf.Lerp(1f, .12f, at), 1f);
                }
            }
        }

        /// <summary>On the host: this one (or all of them, -1) up or down.</summary>
        internal static void Set(int index, bool? closed)
        {
            if (!SiegePower.Has(SiegePower.Shutters)) { SiegeState.Notify("No power for the shutters", 2.5f); return; }
            var state = SiegeState.Get("shutters").PadRight(All.Count, '0').ToCharArray();
            for (int i = 0; i < All.Count; i++)
                if (index < 0 || i == index) state[i] = (closed ?? state[i] != '1') ? '1' : '0';
            SiegeState.Set("shutters", new string(state));
            Net.Broadcast();
        }

        internal static int IndexOf(Transform s) => All.IndexOf(s);

        internal static bool AnyClosed => SiegeState.Get("shutters").Contains('1');
    }

    /// <summary>The switch on a shutter.</summary>
    internal sealed class SiegeShutterSwitch : InteractableObject
    {
        internal Transform Shutter;
    }

    /// <summary>
    /// The emergency battery (with the Security station's unlock). Once the generator's off (switched off, tripped, or cut),
    /// it runs two of your systems for 5 minutes: the lights, the cameras, the shutters, the mounted gun. Chosen at the
    /// Security station's console; lights and the mounted gun to start with. With the generator on, everything has power.
    /// </summary>
    internal static class SiegePower
    {
        internal const string Lights = "lights", Cameras = "cameras", Shutters = "shutters", Gun = "gun";
        internal const float Capacity = 300f;
        private static float drained;

        internal static bool Fitted => HideoutCopy.Unlocked(SiegeUnlocks.EmergencyPower);

        internal static void Reset() => drained = 0f;

        // "battery" = "seconds left|chosen,chosen", as the host says.
        private static string[] Chosen()
        {
            string said = SiegeState.Get("battery");
            int bar = said.IndexOf('|');
            return bar < 0 ? new[] { Lights, Gun } : said.Substring(bar + 1).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
        }

        internal static float Left
        {
            get
            {
                string said = SiegeState.Get("battery");
                int bar = said.IndexOf('|');
                return bar > 0 && float.TryParse(said.Substring(0, bar), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float s) ? s : Fitted ? Capacity : 0f;
            }
        }

        internal static bool IsChosen(string system) => Chosen().Contains(system);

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
                    if (drained >= Capacity) { SiegeState.Announce("THE BATTERY'S FLAT", 3f); Net.Broadcast(); }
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
            void Act(string name, Action action, bool disabled = false) => actions.Add(new EFT.UI.InteractionAction { Name = name, Disabled = disabled, Action = () => { action(); owner.Player.UpdateInteractionCast(); } });
            if (HideoutCopy.Unlocked(SiegeUnlocks.Cctv))
                Act(SiegeCctv.Cameras.Count == 0 ? "Watch the cameras (you've none placed)" : SiegePower.Has(SiegePower.Cameras) ? "Watch the cameras" : "Watch the cameras (no power)", SiegeCctvView.Open,
                    SiegeCctv.Cameras.Count == 0 || !SiegePower.Has(SiegePower.Cameras));
            if (SiegeShutters.All.Count > 0)
            {
                bool any = SiegeShutters.AnyClosed;
                Act(any ? "Roll up every shutter" : "Bring down every shutter", () => Net.Act(any ? "shutters:open" : "shutters:close"), !SiegePower.Has(SiegePower.Shutters));
            }
            if (SiegePower.Fitted)
            {
                foreach (var (system, name) in new[] { (SiegePower.Lights, "lights"), (SiegePower.Cameras, "cameras"), (SiegePower.Shutters, "shutters"), (SiegePower.Gun, "mounted gun") })
                    Act($"Battery runs the {name}: {(SiegePower.IsChosen(system) ? "yes" : "no")}", () => Net.Act("battery:" + system));
                actions.Add(new EFT.UI.InteractionAction { Name = $"Battery: {SiegeUi.Clock(SiegePower.Left)} left{(SiegePower.OnBattery ? ", running" : "")}", Disabled = true, Action = () => { } });
            }
            if (actions.Count == 0) return null;
            return new EFT.UI.AvailableInteractionState { Actions = actions };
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
                        Name = (closed ? "Roll up the shutter" : "Bring down the shutter") + (power ? "" : " (no power)"),
                        Disabled = !power || index < 0,
                        Action = () => { Net.Act("shutter:" + index); owner.Player.UpdateInteractionCast(); },
                    },
                },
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
