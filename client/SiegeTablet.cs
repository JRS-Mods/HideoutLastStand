using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;
using UnityEngine.Video;
using Object = UnityEngine.Object;

namespace HideoutSiege
{
    /// <summary>
    /// The security tablet. Carried in a raid (the item's ordered at the Security station), its key brings it up over the
    /// screen: when the next invasion's due and who leads it, your cameras (live in a siege, the last pictures of them
    /// anywhere else), the siege's objectives, and the last report. While it's up it's worked by the mouse (the game's
    /// pointer comes up, and you neither look round nor shoot): click a page, the arrows by a camera's picture, the case's
    /// buttons, or anywhere off it to put it away. Up and down, left and right, and the wheel over the pages work too.
    ///
    /// If the countdown runs out while you're out on a raid, it buzzes, and shows them breaking in: the film in
    /// video\breakin.mp4 beside the plugin if there is one, otherwise a made-up feed over the front camera's last picture.
    /// Then the signal's gone for the rest of the raid.
    /// </summary>
    internal static class SiegeTablet
    {
        private enum Signal { Fine, BreakIn, Lost }

        private const int Hideout = 0, Cameras = 1, Map = 2, Objectives = 3, Report = 4, Tasks = 5;
        private static readonly string[] Names = { "tablet.tab.hideout", "tablet.tab.cameras", "tablet.tab.map", "tablet.tab.objectives", "tablet.tab.report", "tablet.tab.tasks" };
        // The pages, down the left: your tasks in a raid, the siege's objectives in a siege.
        private static readonly int[] RaidPages = { Hideout, Tasks, Map, Cameras, Report }, SiegePages = { Hideout, Objectives, Map, Cameras, Report };
        private static int[] Pages => siege ? SiegePages : RaidPages;

        // The buttons down the case's right side, lit for a moment as their keys are pressed: power, up, down, menu.
        private static readonly float[] pressed = { -1f, -1f, -1f, -1f };
        private static readonly Vector2[] Buttons = { new Vector2(.9345f, .302f), new Vector2(.9345f, .432f), new Vector2(.9345f, .531f), new Vector2(.9345f, .668f) };

        internal static bool Open { get; private set; }
        private static bool inRaid, siege, has;
        private static int tab, still;
        private static float nextHave, invasionAt, alertUntil, noteUntil;
        private static string note = "";
        private static SiegeStatus status;
        // Worked out once, when the server's answered: not every frame the page is drawn.
        private static string leader, defences, heldOf;
        private static Signal signal;

        // The break-in, once it's being watched.
        private static float playingSince = -1f, staticSince = -1f;
        private static bool blastPlayed, staticPlayed;
        private static VideoPlayer film;
        private static RenderTexture filmPicture;

        private static Texture2D frame;
        private static bool frameLooked;
        private static readonly List<(Texture2D Picture, DateTime Taken)> stills = new List<(Texture2D, DateTime)>();

        private static string StillsFolder => Path.Combine(BepInEx.Paths.ConfigPath, "HideoutSiege", "stills");

        // ---- the raid --------------------------------------------------------------------------------------------

        internal static void RaidStarted(bool isSiege)
        {
            inRaid = true;
            siege = isSiege;
            Open = false;
            signal = Signal.Fine;
            invasionAt = alertUntil = 0f;
            playingSince = staticSince = -1f;
            blastPlayed = staticPlayed = false;
            nextHave = 0f;
            status = null;
            leader = defences = heldOf = null;
            LoadFrame();
            LoadStills();
            SiegePlan.RaidStarted();
            SiegeTabletTasks.RaidStarted();
            SiegeRaidMap.RaidStarted(isSiege);
            tab = Hideout;
            scroll = 0f;
            Ask();
        }

        private static async void Ask()
        {
            var said = await SiegeBackend.GetStatus();
            if (said == null || !inRaid) return;
            status = said;
            try
            {
                leader = said.Known ? SiegeThreatBoard.Leader(said) : null;
                defences = $"{DefenceRating.Percent(HideoutCopy.OwnLevels()):F0}%";
                int sieges = said.History?.Count ?? 0;
                heldOf = sieges == 0 ? null : Loc.T("report.of", said.History.Count(r => r.Result == "held"), sieges);
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] The tablet's hideout page: " + e.Message); }
            long now = said.Now > 0 ? said.Now : DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            // Only one that comes while you're out: one that's already in is on the menu's alert.
            if (!siege && !said.Invaded && said.NextInvasion > 0) invasionAt = Time.realtimeSinceStartup + (said.NextInvasion - now);
        }

        internal static void RaidEnded()
        {
            inRaid = false;
            Close();
            StopFilm();
            signal = Signal.Fine;
            invasionAt = 0f;
        }

        private static void Close()
        {
            if (Open) Pointer(false);
            Open = false;
            if (SiegeCctvView.Framed) SiegeCctvView.Close();
        }

        private static void Show()
        {
            Open = true;
            Pointer(true);
        }

        // The game's own pointer, as it brings up for the Lighthouse keeper: while it's up the tablet's worked by the mouse,
        // and the game's told nothing of the mouse or the keys (see HoldAxesPatch and HoldCommandPatch).
        private static void Pointer(bool show)
        {
            try { EFT.GlobalEvents.GlobalEventsController.Instance?.CreateCommonEvent<EFT.GlobalEvents.ToggleShowInGameCursorEvent>().Invoke(show); }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] The tablet couldn't " + (show ? "bring up" : "put away") + " the pointer: " + e.Message); }
        }

        /// <summary>The page so many down the list (up, under 0) from this one.</summary>
        private static void Step(int by)
        {
            int at = Array.IndexOf(Pages, tab);
            Go(Pages[((at < 0 ? 0 : at) + by % Pages.Length + Pages.Length) % Pages.Length]);
        }

        private static void Go(int to)
        {
            if (tab != to) scroll = 0f;
            tab = to;
        }

        /// <summary>A camera clicked on the map: the cameras' page, on that one.</summary>
        internal static void Watch(Transform camera)
        {
            SiegeCctvView.Want(camera);
            Go(Cameras);
        }

        // The cameras' page: the next camera, or the next of their last pictures.
        private static void StepCamera(int by)
        {
            pressed[3] = Time.unscaledTime;
            if (tab != Cameras) return;
            if (siege) { if (SiegeCctvView.Framed) SiegeCctvView.Step(by); }
            else if (stills.Count > 0) still = ((still + by) % stills.Count + stills.Count) % stills.Count;
        }

        // For the test driver: carried whether or not it's in the kit, brought up on a page, and put away.
        internal static bool TestCarry;
        internal static int[] TestPages => Pages;
        internal static void TestShow(int page) { has = true; if (!Open) Show(); Go(page); }
        internal static void TestClose() => Close();

        private static bool Carrying(Player me)
        {
            if (TestCarry) return true;
            try { return me.Inventory?.Equipment?.GetAllItems().Any(i => i.StringTemplateId == SiegeIds.TabletTemplate) ?? false; }
            catch (Exception) { return false; }
        }

        private static void Note(string text, float seconds)
        {
            note = text;
            noteUntil = Time.unscaledTime + seconds;
        }

        internal static void Update()
        {
            if (!inRaid) return;
            var me = Singleton<GameWorld>.Instance?.MainPlayer;
            if (me == null) return;
            bool alive = me.HealthController != null && me.HealthController.IsAlive;
            if (Time.unscaledTime >= nextHave)
            {
                nextHave = Time.unscaledTime + 1f;
                has = Carrying(me);
                if (!has && Open) Close();
            }
            if (!alive) { if (Open) Close(); return; }

            if (signal == Signal.Fine && invasionAt > 0f && Time.realtimeSinceStartup >= invasionAt)
            {
                signal = Signal.BreakIn;
                invasionAt = 0f;
                Plugin.Log.LogInfo($"[siege] The invasion's come while you're out on a raid{(has ? ": the tablet's buzzing" : " (no tablet on you to say so)")}.");
                if (has)
                {
                    alertUntil = Time.unscaledTime + 12f;
                    SiegeSounds.Play("beep");
                }
            }

            if (siege) SiegePlan.Update();
            SiegeTabletTasks.Update(me, Open && tab == Tasks, has && !siege);
            if (Plugin.TabletKey.Value.IsDown())
            {
                pressed[0] = Time.unscaledTime;
                if (Open) Close();
                else if (!has) Note(Loc.T("tablet.none"), 3f);
                else
                {
                    Show();
                    alertUntil = 0f;
                    if (signal == Signal.BreakIn) Go(Cameras);
                }
            }
            // Once it's been looked at, the break-in runs its course whether or not the tablet's still up.
            if (signal == Signal.BreakIn && playingSince >= 0f) RunBreakIn();
            if (!Open) return;
            if (signal == Signal.BreakIn && playingSince < 0f) StartBreakIn();
            if (Input.GetKeyDown(KeyCode.Escape)) { Close(); return; }
            if (Input.GetKeyDown(KeyCode.DownArrow)) { Step(1); pressed[2] = Time.unscaledTime; }
            if (Input.GetKeyDown(KeyCode.UpArrow)) { Step(-1); pressed[1] = Time.unscaledTime; }
            // (The live cameras' own view reads these keys itself.)
            if (Input.GetKeyDown(KeyCode.LeftArrow)) { if (siege) pressed[3] = Time.unscaledTime; else StepCamera(-1); }
            if (Input.GetKeyDown(KeyCode.RightArrow)) { if (siege) pressed[3] = Time.unscaledTime; else StepCamera(1); }
            // The wheel: over the list of pages it goes through them, over the map it zooms, and over a page it scrolls.
            float wheel = Input.mouseScrollDelta.y;
            var mouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            if (wheel != 0f && navOnScreen.Contains(mouse)) Step(wheel < 0f ? 1 : -1);
            else if (wheel != 0f && pageOnScreen.Contains(mouse))
            {
                if (tab == Map && !siege) SiegeRaidMap.Zoom(wheel);
                else if (tab == Map) SiegePlan.Zoom(wheel);
                else scroll = Mathf.Max(0f, scroll - wheel * 60f);
            }
            // Dragging the map about.
            if (tab == Map)
            {
                if (Input.GetMouseButtonDown(0) && pageOnScreen.Contains(mouse)) dragFrom = mouse;
                if (Input.GetMouseButton(0) && dragFrom.HasValue)
                {
                    if (siege) SiegePlan.Drag(mouse - dragFrom.Value);
                    else SiegeRaidMap.Drag(mouse - dragFrom.Value, pageOnScreen.size);
                    dragFrom = mouse;
                }
                if (!Input.GetMouseButton(0)) dragFrom = null;
            }

            // The cameras, live, while their page is up in a siege.
            bool live = siege && tab == Cameras && SiegeLauncher.InSiege && SiegeState.Phase != SiegePhase.None;
            // (One left up over the whole screen from the Security station comes on to the tablet.)
            if (live && !SiegeCctvView.Framed && SiegeCctv.Cameras.Any(SiegeCctv.Working)) SiegeCctvView.OpenFramed();
            else if (!live && SiegeCctvView.Framed) SiegeCctvView.Close();
        }

        // ---- the break-in ----------------------------------------------------------------------------------------

        private const float StagedBlast = 2.5f, StagedStatic = 6f, StaticFor = 1.2f;

        private static void StartBreakIn()
        {
            playingSince = Time.unscaledTime;
            string path = Path.Combine(Plugin.Folder, "video", "breakin.mp4");
            if (!File.Exists(path)) { Plugin.Log.LogInfo("[siege] No video\\breakin.mp4: the tablet shows a made-up feed of the break-in."); return; }
            try
            {
                filmPicture = new RenderTexture(1280, 720, 0) { name = "Hideout Siege break-in" };
                film = new GameObject("Hideout Siege break-in film").AddComponent<VideoPlayer>();
                Object.DontDestroyOnLoad(film.gameObject);
                film.playOnAwake = false;
                film.source = VideoSource.Url;
                film.url = path;
                film.renderMode = VideoRenderMode.RenderTexture;
                film.targetTexture = filmPicture;
                film.isLooping = false;
                film.audioOutputMode = VideoAudioOutputMode.Direct;
                // Its sound's tracks aren't known until it's been read.
                film.prepareCompleted += ready => { for (ushort track = 0; track < ready.audioTrackCount; track++) ready.SetDirectAudioVolume(track, Plugin.Volume.Value); };
                film.loopPointReached += _ => { if (staticSince < 0f) staticSince = Time.unscaledTime; };
                film.errorReceived += (_, why) => { Plugin.Log.LogWarning("[siege] The break-in film wouldn't play (" + why + "): a made-up feed instead."); StopFilm(); };
                film.Play();
                Plugin.Log.LogInfo("[siege] Playing the break-in film on the tablet.");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[siege] The break-in film wouldn't play: " + e.Message);
                StopFilm();
            }
        }

        private static void StopFilm()
        {
            if (film != null) Object.Destroy(film.gameObject);
            film = null;
            if (filmPicture != null) { filmPicture.Release(); Object.Destroy(filmPicture); }
            filmPicture = null;
        }

        private static void RunBreakIn()
        {
            float t = Time.unscaledTime - playingSince;
            if (film == null)
            {
                if (t >= StagedBlast && !blastPlayed) { blastPlayed = true; SiegeSounds.Play("breach"); }
                if (t >= StagedStatic && staticSince < 0f) staticSince = Time.unscaledTime;
            }
            // A film that never says it's finished doesn't hold the signal up for ever.
            else if (t > 90f && staticSince < 0f) staticSince = Time.unscaledTime;
            if (staticSince < 0f) return;
            if (!staticPlayed) { staticPlayed = true; SiegeSounds.Play("static"); }
            if (Time.unscaledTime - staticSince < StaticFor) return;
            StopFilm();
            signal = Signal.Lost;
            Plugin.Log.LogInfo("[siege] The tablet's lost its signal: they're in your hideout.");
        }

        // ---- the cameras' last pictures --------------------------------------------------------------------------

        private static void LoadStills()
        {
            foreach (var (picture, _) in stills) if (picture != null) Object.Destroy(picture);
            stills.Clear();
            still = 0;
            try
            {
                if (!Directory.Exists(StillsFolder)) return;
                foreach (string path in Directory.GetFiles(StillsFolder, "cam*.jpg").OrderBy(p => p))
                {
                    var picture = new Texture2D(2, 2, TextureFormat.RGB24, false) { name = "Hideout Siege still" };
                    if (ImageConversion.LoadImage(picture, File.ReadAllBytes(path))) stills.Add((picture, File.GetLastWriteTime(path)));
                    else Object.Destroy(picture);
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't read the cameras' last pictures: " + e.Message); }
        }

        /// <summary>A siege in your own hideout has started: a picture from each camera, kept for the tablet in a raid.</summary>
        internal static void SaveStillsSoon()
        {
            if (Plugin.Instance != null) Plugin.Instance.StartCoroutine(SaveStills());
        }

        private static IEnumerator SaveStills()
        {
            // Once the cinematic's over and the lights are as they'll be.
            float giveUp = Time.time + 120f;
            while (Time.time < giveUp && SiegeLauncher.InSiege && SiegeState.Phase != SiegePhase.Prep && SiegeState.Phase != SiegePhase.Fighting) yield return new WaitForSeconds(1f);
            yield return new WaitForSeconds(3f);
            if (!SiegeLauncher.InSiege || !SiegeOwner.IsMe) yield break;
            var cameras = SiegeCctv.Cameras.Where(c => c != null && c.gameObject.activeInHierarchy).ToList();
            if (cameras.Count == 0) yield break;
            var target = new RenderTexture(960, 540, 24) { name = "Hideout Siege still" };
            var eye = new GameObject("Hideout Siege still eye").AddComponent<Camera>();
            eye.targetTexture = target;
            eye.fieldOfView = 78f;
            eye.nearClipPlane = .05f;
            if (Camera.main != null) eye.cullingMask = Camera.main.cullingMask;
            eye.gameObject.AddComponent<SiegeLean.SeeAll>();
            var shot = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            int saved = 0;
            try { Directory.CreateDirectory(StillsFolder); foreach (string old in Directory.GetFiles(StillsFolder, "cam*.jpg")) File.Delete(old); }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't clear the cameras' old pictures: " + e.Message); }
            for (int i = 0; i < cameras.Count; i++)
            {
                // The raid ending part-way takes the eye with it.
                if (eye == null) break;
                if (cameras[i] == null) continue;
                var (at, look) = SiegeCctv.View(cameras[i]);
                eye.transform.SetPositionAndRotation(at, look);
                yield return null;
                yield return new WaitForEndOfFrame();
                if (eye == null) break;
                try
                {
                    var before = RenderTexture.active;
                    RenderTexture.active = target;
                    shot.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                    shot.Apply();
                    RenderTexture.active = before;
                    File.WriteAllBytes(Path.Combine(StillsFolder, $"cam{i + 1:00}.jpg"), ImageConversion.EncodeToJPG(shot, 80));
                    saved++;
                }
                catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't keep a camera's picture: " + e.Message); }
            }
            if (eye != null) Object.Destroy(eye.gameObject);
            Object.Destroy(shot);
            target.Release();
            Object.Destroy(target);
            Plugin.Log.LogInfo($"[siege] Kept a picture from {saved} of your cameras for the tablet.");
        }

        // ---- drawing ---------------------------------------------------------------------------------------------

        private static readonly Color Body = new Color(.07f, .07f, .065f, 1f), Trim = new Color(.33f, .3f, .2f, 1f), Glass = new Color(.03f, .04f, .045f, 1f),
            Line = new Color(1f, 1f, 1f, .08f);
        internal static readonly Color Ink = new Color(.9f, .92f, .88f, 1f), Dim = new Color(.56f, .6f, .58f, 1f), Warn = new Color(1f, .42f, .32f, 1f);
        internal static readonly Color Accent = new Color(1f, .74f, .32f, 1f), Good = new Color(.52f, .86f, .5f, 1f), Card = new Color(1f, 1f, 1f, .035f);

        // ---- the mouse ----------------------------------------------------------------------------------------------

        // The tablet's drawn on a repaint and gone through again on a click, so what's clicked is where it was drawn.
        private static bool clicking;
        // The list of pages and the page, on the screen: the wheel over them goes through the pages, or scrolls or zooms.
        private static Rect navOnScreen, pageOnScreen;
        private static Vector2? dragFrom;
        // How far down the page it's scrolled, and how tall the page was the last time it was drawn.
        private static float scroll, pageTall;

        /// <summary>
        /// Somewhere that can be clicked, where it's drawn (in the group it's drawn in): does what it does if it's just been
        /// clicked, and says whether the pointer's on it, for it to be drawn lit.
        /// </summary>
        private static bool Hot(Rect where, Action does)
        {
            var e = Event.current;
            if (!where.Contains(e.mousePosition)) return false;
            if (clicking && e.type == EventType.MouseDown)
            {
                e.Use();
                does();
            }
            return true;
        }

        /// <summary>A button drawn with words on it, lit while the pointer's on it.</summary>
        private static void Button(Rect where, string words, float size, Action does, bool on = false)
        {
            bool over = Hot(where, does);
            SiegeUi.Fill(where, on ? new Color(1f, 1f, 1f, .14f) : over ? new Color(1f, 1f, 1f, .11f) : new Color(1f, 1f, 1f, .05f));
            if (over) Border(where, new Color(Accent.r, Accent.g, Accent.b, .6f));
            SiegeUi.Text(where, words, middle, size, over || on ? Ink : Dim);
        }

        internal static void Border(Rect r, Color colour)
        {
            SiegeUi.Fill(new Rect(r.x, r.y, r.width, 1f), colour);
            SiegeUi.Fill(new Rect(r.x, r.yMax - 1f, r.width, 1f), colour);
            SiegeUi.Fill(new Rect(r.x, r.y, 1f, r.height), colour);
            SiegeUi.Fill(new Rect(r.xMax - 1f, r.y, 1f, r.height), colour);
        }

        // A darker band down from the top of the screen, as if lit from above.
        private static Texture2D shade;

        private static void Styles()
        {
            if (left != null) return;
            left = SiegeUi.Style(TextAnchor.MiddleLeft, false);
            right = SiegeUi.Style(TextAnchor.MiddleRight, false);
            middle = SiegeUi.Style(TextAnchor.MiddleCenter, false);
            bold = SiegeUi.Style(TextAnchor.MiddleCenter, true);
            leftBold = SiegeUi.Style(TextAnchor.MiddleLeft, true);
            // Long lines (a task's) are cut off at the edge of where they go, or wrapped.
            clipped = SiegeUi.Style(TextAnchor.MiddleLeft, false);
            clipped.clipping = TextClipping.Clip;
            wrapped = SiegeUi.Style(TextAnchor.UpperLeft, false);
            wrapped.wordWrap = true;
            wrapped.clipping = TextClipping.Clip;
            shade = new Texture2D(1, 32, TextureFormat.RGBA32, false) { name = "Hideout Siege tablet shade", wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < 32; y++) shade.SetPixel(0, y, new Color(.35f, .55f, .6f, .07f * (y / 31f)));
            shade.Apply();
        }

        internal static GUIStyle left, right, middle, bold, leftBold, clipped, wrapped;

        internal static void Draw()
        {
            if (!inRaid) return;
            var e = Event.current;
            clicking = Open && e.type == EventType.MouseDown && e.button == 0;
            if (e.type != EventType.Repaint && !clicking) return;
            SiegeUi.Prepare();
            Styles();
            float sw = Screen.width, sh = Screen.height, unit = sh / 1080f;
            if (!Open)
            {
                if (e.type != EventType.Repaint) return;
                if (Time.unscaledTime < alertUntil && Time.unscaledTime % 1f < .7f)
                    SiegeUi.Text(new Rect(0, 150f * unit, sw, 30f * unit), Loc.T("tablet.alert", Plugin.TabletKey.Value), bold, 20f * unit, Warn);
                else if (Time.unscaledTime < noteUntil)
                    SiegeUi.Text(new Rect(0, sh * .68f, sw, 24f * unit), note, middle, 17f * unit, SiegeUi.Ink);
                GUI.color = Color.white;
                return;
            }

            // The tablet: 1.65 wide to 1 tall, as big as the screen has room for.
            float tall = Mathf.Min(sh * .86f, sw * .9f / 1.618f), wide = tall * 1.618f;
            var body = new Rect((sw - wide) / 2f, (sh - tall) / 2f, wide, tall);
            // Where the picture of the case has its screen cut out (tools\tablet\frame.py).
            var glass = new Rect(body.x + wide * .118f, body.y + tall * .195f, wide * .764f, tall * .61f);
            SiegeUi.Fill(new Rect(0, 0, sw, sh), new Color(0f, 0f, 0f, .6f));
            if (frame == null) DrawBody(body, glass, unit);
            SiegeUi.Fill(glass, Glass);
            GUI.color = Color.white;
            GUI.DrawTexture(glass, shade, ScaleMode.StretchToFill);
            GUI.BeginGroup(glass);
            try { DrawScreen(glass.width, glass.height, glass.height / 600f); }
            finally { GUI.EndGroup(); }
            if (frame != null)
            {
                GUI.color = Color.white;
                GUI.DrawTexture(body, frame, ScaleMode.StretchToFill);
                // The case's own buttons work too: power puts it away, up and down change the page, menu goes home.
                float size = wide * .034f;
                Action[] does = { Close, () => Step(-1), () => Step(1), () => Go(Hideout) };
                for (int i = 0; i < Buttons.Length; i++)
                {
                    int which = i;
                    var at = new Rect(body.x + wide * Buttons[i].x - size * .7f, body.y + tall * Buttons[i].y - size * .7f, size * 1.4f, size * 1.4f);
                    bool over = Hot(at, () => { pressed[which] = Time.unscaledTime; does[which](); });
                    float lit = 1f - (Time.unscaledTime - pressed[i]) / .18f;
                    float glow = Mathf.Max(lit * .45f, over ? .18f : 0f);
                    if (glow > 0f) SiegeUi.Fill(new Rect(body.x + wide * Buttons[i].x - size / 2f, body.y + tall * Buttons[i].y - size / 2f, size, size), new Color(1f, 1f, 1f, glow));
                }
            }
            GUI.color = Color.white;
            // A click anywhere off the tablet puts it away.
            if (clicking && e.type == EventType.MouseDown && !body.Contains(e.mousePosition)) { e.Use(); Close(); }
        }

        // The picture of the case, read once, as a raid starts: not on the frame the tablet's first brought up.
        private static void LoadFrame()
        {
            if (frameLooked) return;
            frameLooked = true;
            string path = Path.Combine(Plugin.Folder, "tablet", "frame.png");
            try
            {
                if (!File.Exists(path)) return;
                frame = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "Hideout Siege tablet" };
                if (!ImageConversion.LoadImage(frame, File.ReadAllBytes(path), true)) { Object.Destroy(frame); frame = null; }
            }
            catch (Exception e) { frame = null; Plugin.Log.LogWarning("[siege] Couldn't read tablet\\frame.png: " + e.Message); }
        }

        // A plain rugged case, drawn: used until there's a picture of one in tablet\frame.png.
        private static void DrawBody(Rect body, Rect glass, float unit)
        {
            float w = body.width, h = body.height, corner = h * .13f;
            SiegeUi.Fill(new Rect(body.x + corner * .35f, body.y + corner * .35f, w - corner * .7f, h - corner * .7f), Trim);
            foreach (var at in new[] { new Vector2(body.x, body.y), new Vector2(body.xMax - corner * 1.5f, body.y), new Vector2(body.x, body.yMax - corner), new Vector2(body.xMax - corner * 1.5f, body.yMax - corner) })
                SiegeUi.Fill(new Rect(at.x, at.y, corner * 1.5f, corner), Body);
            float edge = h * .035f;
            SiegeUi.Fill(new Rect(glass.x - edge, glass.y - edge, glass.width + edge * 2f, glass.height + edge * 2f), Body);
            float size = h * .085f, x = glass.xMax + edge + (body.xMax - glass.xMax - edge - corner * .35f - size) / 2f;
            for (int i = 0; i < 4; i++) SiegeUi.Fill(new Rect(x, glass.y + h * .05f + i * size * 1.55f, size, size), Body);
            SiegeUi.Text(new Rect(body.x, body.y + h * .06f, w, h * .08f), Loc.T("tablet.maker"), bold, h * .04f, new Color(.1f, .1f, .09f, .9f));
        }

        // A little count by a page's name: tasks ready to hand in, objectives still to do.
        private static string Badge(int page)
        {
            if (page == Tasks) { int n = SiegeTabletTasks.ReadyCount; return n > 0 ? n.ToString() : null; }
            if (page == Objectives && siege)
            {
                int n = SiegeState.Get("objectives").Split(';').Count(l => l.EndsWith("|open"));
                return n > 0 ? n.ToString() : null;
            }
            return null;
        }

        private static void DrawScreen(float w, float h, float u)
        {
            // Along the top: the time, the page, how well it hears the hideout, and a cross to put it away.
            float bar = 40f * u, pad = 16f * u;
            SiegeUi.Fill(new Rect(0, 0, w, bar), new Color(0f, 0f, 0f, .35f));
            SiegeUi.Text(new Rect(pad, 0, w, bar), DateTime.Now.ToString("HH:mm"), leftBold, 17f * u, Ink);
            SiegeUi.Text(new Rect(pad + 62f * u, 0, w, bar), Loc.T("tablet.maker"), left, 11f * u, Dim);
            SiegeUi.Text(new Rect(0, 0, w, bar), Loc.Upper(Loc.T(Names[tab])), bold, 15f * u, Accent);
            var shut = new Rect(w - bar, 0, bar, bar);
            bool overShut = Hot(shut, Close);
            if (overShut) SiegeUi.Fill(shut, new Color(Warn.r, Warn.g, Warn.b, .4f));
            SiegeUi.Text(shut, "X", bold, 16f * u, overShut ? Ink : Dim);
            bool lost = signal == Signal.Lost;
            // The signal: four bars, or none.
            float bx = w - bar - 30f * u;
            for (int i = 0; i < 4; i++)
            {
                float bh = (5f + i * 4f) * u;
                SiegeUi.Fill(new Rect(bx + i * 5f * u, bar / 2f + 9f * u - bh, 3f * u, bh), lost ? new Color(1f, 1f, 1f, .15f) : i < 3 ? Ink : new Color(1f, 1f, 1f, .3f));
            }
            if (lost) SiegeUi.Text(new Rect(0, 0, bx - 8f * u, bar), Loc.T("tablet.noSignal"), right, 12f * u, Warn);
            SiegeUi.Fill(new Rect(0, bar, w, 1f), Line);

            // Down the left: the pages, each a button.
            float side = w * .2f, row = 44f * u;
            SiegeUi.Fill(new Rect(0, bar + 1f, side, h - bar - 1f), new Color(0f, 0f, 0f, .25f));
            var pages = Pages;
            for (int i = 0; i < pages.Length; i++)
            {
                int which = pages[i];
                var r = new Rect(0, bar + 10f * u + i * row, side, row - 4f * u);
                bool over = Hot(r, () => Go(which));
                bool on = which == tab;
                if (on) { SiegeUi.Fill(r, new Color(Accent.r, Accent.g, Accent.b, .12f)); SiegeUi.Fill(new Rect(0, r.y, 3f * u, r.height), Accent); }
                else if (over) SiegeUi.Fill(r, new Color(1f, 1f, 1f, .06f));
                SiegeUi.Text(new Rect(pad, r.y, side - pad, r.height), Loc.T(Names[which]), left, 16f * u, on ? Ink : over ? Ink : Dim);
                string badge = Badge(which);
                if (badge != null)
                {
                    var b = new Rect(side - 34f * u, r.y + (r.height - 20f * u) / 2f, 24f * u, 20f * u);
                    SiegeUi.Fill(b, which == Tasks ? Good : Accent);
                    SiegeUi.Text(b, badge, bold, 12f * u, new Color(.05f, .06f, .05f, 1f));
                }
            }
            SiegeUi.Text(new Rect(pad, h - 30f * u, side, 22f * u), Loc.T("tablet.keysClose", Plugin.TabletKey.Value), left, 11f * u, Dim);
            SiegeUi.Fill(new Rect(side, bar, 1f, h - bar), Line);

            var page = new Rect(side + 1f, bar + 1f, w - side - 1f, h - bar - 1f);
            if (Event.current.type == EventType.Repaint)
            {
                var corner = GUIUtility.GUIToScreenPoint(new Vector2(0, bar));
                navOnScreen = new Rect(corner.x, corner.y, side, h - bar);
                var pageCorner = GUIUtility.GUIToScreenPoint(page.position);
                pageOnScreen = new Rect(pageCorner.x, pageCorner.y, page.width, page.height);
            }
            GUI.BeginGroup(page);
            try
            {
                // Pages taller than the screen scroll, on a group of their own.
                bool scrolls = tab == Hideout || tab == Tasks || tab == Objectives || tab == Report;
                if (scrolls)
                {
                    scroll = Mathf.Clamp(scroll, 0f, Mathf.Max(0f, pageTall - page.height));
                    GUI.BeginGroup(new Rect(0, -scroll, page.width, Mathf.Max(page.height, pageTall) + scroll));
                }
                float tallest = page.height;
                try
                {
                    if (signal == Signal.BreakIn && playingSince >= 0f && tab == Cameras) DrawBreakIn(page.width, page.height, u);
                    else if (lost && (tab == Hideout || tab == Cameras)) DrawNoSignal(page.width, page.height, u);
                    else if (tab == Hideout) tallest = DrawHideout(page.width, u);
                    else if (tab == Cameras) DrawCameras(page.width, page.height, u);
                    else if (tab == Map && siege) SiegePlan.Draw(page.width, page.height, u, siege, left, middle);
                    else if (tab == Map) SiegeRaidMap.Draw(page.width, page.height, u);
                    else if (tab == Tasks) tallest = SiegeTabletTasks.Draw(page.width, page.height, u);
                    else if (tab == Objectives) tallest = DrawObjectives(page.width, u);
                    else tallest = DrawReport(page.width, u);
                }
                finally { if (scrolls) GUI.EndGroup(); }
                if (Event.current.type == EventType.Repaint) pageTall = scrolls ? tallest : page.height;
                // A bar down the side, where there's more than fits.
                if (scrolls && pageTall > page.height + 1f)
                {
                    float track = page.height - 12f * u, thumb = Mathf.Max(24f * u, track * page.height / pageTall);
                    float at = 6f * u + (track - thumb) * (scroll / (pageTall - page.height));
                    SiegeUi.Fill(new Rect(page.width - 5f * u, 6f * u, 2f * u, track), new Color(1f, 1f, 1f, .05f));
                    SiegeUi.Fill(new Rect(page.width - 5f * u, at, 2f * u, thumb), new Color(1f, 1f, 1f, .3f));
                }
            }
            finally { GUI.EndGroup(); }
        }

        // ---- the pages' pieces --------------------------------------------------------------------------------------

        private static float rowY;

        /// <summary>A heading over a card, in small capitals with a short line under it.</summary>
        internal static void Heading(float x, ref float y, float w, float u, string text, Color? colour = null)
        {
            SiegeUi.Text(new Rect(x, y, w, 22f * u), Loc.Upper(text), leftBold, 12f * u, colour ?? Dim);
            y += 24f * u;
        }

        private static void Header(float w, float u, string text)
        {
            rowY += 4f * u;
            Heading(22f * u, ref rowY, w - 44f * u, u, text);
        }

        private static void Row(float w, float u, string label, string value, Color? colour = null)
        {
            var r = new Rect(22f * u, rowY, w - 44f * u, 30f * u);
            SiegeUi.Fill(r, Card);
            SiegeUi.Text(new Rect(r.x + 12f * u, r.y, r.width * .6f, r.height), label, clipped, 14f * u, Dim);
            SiegeUi.Text(new Rect(r.x, r.y, r.width - 12f * u, r.height), value, right, 14.5f * u, colour ?? Ink);
            rowY += 32f * u;
        }

        /// <summary>A bar filled so far, from 0 to 1.</summary>
        internal static void Meter(Rect r, float full, Color colour)
        {
            SiegeUi.Fill(r, new Color(1f, 1f, 1f, .08f));
            SiegeUi.Fill(new Rect(r.x, r.y, r.width * Mathf.Clamp01(full), r.height), colour);
        }

        private static float DrawHideout(float w, float u)
        {
            rowY = 16f * u;
            if (siege && SiegeState.Phase != SiegePhase.None)
            {
                // Big: the wave and who's left.
                var big = new Rect(22f * u, rowY, w - 44f * u, 92f * u);
                SiegeUi.Fill(big, new Color(Warn.r, Warn.g, Warn.b, .08f));
                SiegeUi.Fill(new Rect(big.x, big.y, 3f * u, big.height), Warn);
                SiegeUi.Text(new Rect(big.x + 18f * u, big.y + 8f * u, big.width, 22f * u), Loc.Upper(Loc.T("tablet.underAttack")), leftBold, 13f * u, Warn);
                string wave = SiegeState.TotalWaves > 0 ? Loc.T("report.of", SiegeState.Wave, SiegeState.TotalWaves) : SiegeState.Wave.ToString();
                SiegeUi.Text(new Rect(big.x + 18f * u, big.y + 32f * u, big.width, 44f * u), Loc.T("tablet.wave") + "  " + wave, leftBold, 30f * u, Ink);
                if (Plugin.HostilesLeft.Value)
                    SiegeUi.Text(new Rect(big.x, big.y + 32f * u, big.width - 18f * u, 44f * u), SiegeState.Remaining + "  " + Loc.T("hud.hostiles"), right, 18f * u, SiegeState.Remaining > 0 ? Warn : Good);
                rowY += big.height + 14f * u;
                Header(w, u, Loc.T("tablet.tab.hideout"));
                Row(w, u, Loc.T("tablet.killed"), SiegeState.Kills.ToString());
                string power = !SiegeGenerator.Off ? Loc.T("tablet.powerOn") : SiegePower.OnBattery ? Loc.T("tablet.powerBattery", SiegeUi.Clock(SiegePower.Left)) : Loc.T("tablet.powerOff");
                Row(w, u, Loc.T("tablet.power"), power, SiegeGenerator.Off ? Warn : (Color?)Good);
                if (SiegeCctv.Cameras.Count > 0) Row(w, u, Loc.T("tablet.camerasWorking"), Loc.T("report.of", SiegeCctv.Cameras.Count(SiegeCctv.Working), SiegeCctv.Cameras.Count));
                // The shutters, all at once, from here.
                if (SiegeShutters.All.Count > 0)
                {
                    rowY += 6f * u;
                    bool down = SiegeShutters.AnyClosed;
                    Button(new Rect(22f * u, rowY, w - 44f * u, 32f * u), Loc.T(down ? "tablet.shuttersUp" : "tablet.shuttersDown"), 13f * u,
                        () => Net.Act(down ? "shutters:open" : "shutters:close"));
                    rowY += 38f * u;
                }
                string unbuilt = SiegeDecor.UnbuiltNote();
                if (unbuilt != null) { rowY += 6f * u; SiegeUi.Text(new Rect(22f * u, rowY, w - 44f * u, 40f * u), unbuilt, wrapped, 12f * u, Accent); rowY += 44f * u; }
                return rowY + 10f * u;
            }
            // Big: when the next one comes, and who leads it.
            var card = new Rect(22f * u, rowY, w - 44f * u, 108f * u);
            SiegeUi.Fill(card, Card);
            SiegeUi.Text(new Rect(card.x + 18f * u, card.y + 10f * u, card.width, 20f * u), Loc.Upper(Loc.T("board.next")), leftBold, 12f * u, Dim);
            string when;
            Color whenColour = Ink;
            if (status == null) when = Loc.T("tablet.asking");
            else if (signal == Signal.BreakIn || status.Invaded) { when = Loc.T("board.now"); whenColour = Warn; }
            else if (invasionAt > 0f)
            {
                float until = invasionAt - Time.realtimeSinceStartup;
                when = SiegeUi.Clock(until);
                if (until < 300f) whenColour = Warn;
            }
            else when = Loc.T("board.anyMoment");
            SiegeUi.Text(new Rect(card.x + 18f * u, card.y + 30f * u, card.width, 46f * u), when, leftBold, 34f * u, whenColour);
            SiegeUi.Fill(new Rect(card.x, card.y, 3f * u, card.height), whenColour == Warn ? Warn : Accent);
            SiegeUi.Text(new Rect(card.x + 18f * u, card.y + 78f * u, card.width, 22f * u), Loc.T("board.who") + ":  " + (leader ?? Loc.T("tablet.unknown")), clipped, 14f * u, leader != null ? Accent : Dim);
            // Down the right of it: how ready the hideout is.
            float dw = Mathf.Min(220f * u, card.width * .38f);
            var dr = new Rect(card.xMax - dw - 18f * u, card.y + 40f * u, dw, 8f * u);
            float pct = 0f;
            if (defences != null) float.TryParse(defences.TrimEnd('%'), out pct);
            SiegeUi.Text(new Rect(dr.x, card.y + 12f * u, dw, 20f * u), Loc.Upper(Loc.T("defeat.defences")) + "   " + (defences ?? "-"), right, 12f * u, Ink);
            Meter(dr, pct / 100f, pct >= 66f ? Good : pct >= 33f ? Accent : Warn);
            rowY += card.height + 16f * u;
            Header(w, u, Loc.T("board.last"));
            if (heldOf == null) Row(w, u, Loc.T("board.none"), "-");
            else Row(w, u, Loc.T("result.held"), heldOf);
            if (status != null && status.EndlessBest > 0) Row(w, u, Loc.T("tablet.endlessBest"), status.EndlessBest.ToString());
            // Out on a raid: whether your shutters come down if they come while you're away (they take half as much).
            if (status != null)
            {
                Header(w, u, Loc.T("tablet.shutters"));
                bool down = status.ShuttersDown;
                Button(new Rect(22f * u, rowY, w - 44f * u, 32f * u), Loc.T(down ? "tablet.awayShuttersOn" : "tablet.awayShuttersOff"), 13f * u, () => SetAwayShutters(!down), down);
                rowY += 38f * u;
                SiegeUi.Text(new Rect(22f * u, rowY, w - 44f * u, 36f * u), Loc.T("tablet.awayShuttersWhy"), wrapped, 11.5f * u, Dim);
                rowY += 40f * u;
            }
            return rowY + 10f * u;
        }

        private static void SetAwayShutters(bool down)
        {
            if (status == null) return;
            status.ShuttersDown = down;
            System.Threading.Tasks.Task.Run(() =>
            {
                try { SPTushonka.Common.Http.RequestHandler.PostJson(SiegeIds.RouteShutters, "{\"Down\":" + (down ? "true" : "false") + "}"); }
                catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't set the shutters from the tablet: " + e.Message); }
            });
            Plugin.Log.LogInfo($"[siege] From the tablet: shutters {(down ? "down" : "up")} if they come while you're out.");
        }

        private static void Picture(float w, float h, float u, Texture picture, string topLeft, string bottom)
        {
            GUI.color = Color.white;
            if (picture != null) GUI.DrawTexture(new Rect(0, 0, w, h), picture, ScaleMode.ScaleAndCrop);
            SiegeUi.Fill(new Rect(0, 0, w, h), new Color(.1f, .15f, .12f, .28f));
            SiegeUi.ScanLines(new Rect(0, 0, w, h), u);
            if (!string.IsNullOrEmpty(topLeft))
            {
                // A red dot, recording.
                if (Time.unscaledTime % 1.2f < .8f) { GUI.color = Warn; GUI.DrawTexture(new Rect(16f * u, 17f * u, 10f * u, 10f * u), SiegeUi.Dot); }
                SiegeUi.Text(new Rect(34f * u, 10f * u, w, 24f * u), topLeft, leftBold, 16f * u, Ink);
            }
            if (!string.IsNullOrEmpty(bottom)) SiegeUi.Text(new Rect(18f * u, h - 36f * u, w, 28f * u), bottom, left, 13f * u, Ink);
        }

        private static void Words(float w, float h, float u, string text) => SiegeUi.Text(new Rect(0, 0, w, h), text, middle, 16f * u, Dim);

        private static void DrawCameras(float w, float h, float u)
        {
            if (siege)
            {
                if (SiegeCctvView.Framed && SiegeCctvView.Picture != null)
                {
                    // The picture, what the way of seeing adds to it, then the camera's own marks over both.
                    GUI.color = Color.white;
                    GUI.DrawTexture(new Rect(0, 0, w, h), SiegeCctvView.Picture, ScaleMode.ScaleAndCrop);
                    SiegeCamModes.Overlay(new Rect(0, 0, w, h), u, SiegeCctvView.Eye);
                    Picture(w, h, u, null, Loc.T("cam.number", (SiegeCctvView.Index + 1).ToString("00")), "");
                    CameraButtons(w, h, u, SiegeCctv.Cameras.Count(SiegeCctv.Working) > 1);
                    if (SiegeCamModes.Any)
                    {
                        var mode = new Rect(w - 210f * u, h - 40f * u, 196f * u, 30f * u);
                        Button(mode, Loc.T("cam.mode", Plugin.CamModeKey.Value, SiegeCamModes.Name), 12f * u, SiegeCamModes.Next);
                    }
                }
                else Words(w, h, u, SiegeCctv.Cameras.Count == 0 ? Loc.T("cam.none") : Loc.T("cam.noneWorking"));
                return;
            }
            if (stills.Count == 0) { Words(w, h, u, Loc.T("tablet.noStills")); return; }
            still = Mathf.Clamp(still, 0, stills.Count - 1);
            Picture(w, h, u, stills[still].Picture, Loc.T("cam.number", (still + 1).ToString("00")),
                Loc.T("tablet.lastSeen", stills[still].Taken.ToString("yyyy-MM-dd  HH:mm")));
            CameraButtons(w, h, u, stills.Count > 1);
        }

        // Down each side of the picture, a button to the camera before and after.
        private static void CameraButtons(float w, float h, float u, bool more)
        {
            if (!more) return;
            float bw = 40f * u, bh = 80f * u;
            Button(new Rect(10f * u, (h - bh) / 2f, bw, bh), "<", 22f * u, () => StepCamera(-1));
            Button(new Rect(w - bw - 10f * u, (h - bh) / 2f, bw, bh), ">", 22f * u, () => StepCamera(1));
        }

        private static void Static(float w, float h, float u, float much) => SiegeUi.Static(new Rect(0, 0, w, h), u, much, 70);

        private static void DrawBreakIn(float w, float h, float u)
        {
            float t = Time.unscaledTime - playingSince;
            string stamp = DateTime.Now.ToString("yyyy-MM-dd   HH:mm:ss");
            if (film != null)
            {
                Picture(w, h, u, filmPicture, Loc.T("cam.front"), stamp);
            }
            else
            {
                // Made up: the front camera's last picture, the door going, smoke, then nothing.
                float shake = t >= StagedBlast && t < StagedBlast + .6f ? 6f * u : 0f;
                GUI.BeginGroup(new Rect(UnityEngine.Random.Range(-shake, shake), UnityEngine.Random.Range(-shake, shake), w, h));
                Picture(w, h, u, stills.Count > 0 ? stills[0].Picture : null, Loc.T("cam.front"), stamp);
                GUI.EndGroup();
                if (t < StagedBlast && Time.unscaledTime % 1f < .6f)
                    SiegeUi.Text(new Rect(0, h * .42f, w, 34f * u), Loc.T("tablet.motion"), bold, 24f * u, Warn);
                if (t >= StagedBlast)
                {
                    float since = t - StagedBlast;
                    SiegeUi.Fill(new Rect(0, 0, w, h), new Color(1f, 1f, 1f, Mathf.Clamp01(1f - since / .5f)));
                    // Smoke rolling in, and shapes coming through it.
                    SiegeUi.Fill(new Rect(0, 0, w, h), new Color(.42f, .42f, .4f, Mathf.Clamp01(since / 2.5f) * .8f));
                    for (int i = 0; i < 3; i++)
                    {
                        float x = Mathf.Repeat(since * (.16f + .05f * i) + i * .31f, 1.2f) - .1f;
                        float figure = h * (.5f + .08f * i);
                        SiegeUi.Fill(new Rect(x * w, h - figure, figure * .22f, figure), new Color(.05f, .05f, .05f, Mathf.Clamp01(since - .6f - i * .5f) * .55f));
                        SiegeUi.Fill(new Rect(x * w + figure * .03f, h - figure - figure * .12f, figure * .16f, figure * .14f), new Color(.05f, .05f, .05f, Mathf.Clamp01(since - .6f - i * .5f) * .55f));
                    }
                    Static(w, h, u, Mathf.Clamp01(since / (StagedStatic - StagedBlast)) * .6f);
                }
            }
            if (staticSince >= 0f) { SiegeUi.Fill(new Rect(0, 0, w, h), new Color(.5f, .5f, .5f, .5f)); Static(w, h, u, 1f); }
        }

        private static void DrawNoSignal(float w, float h, float u)
        {
            Static(w, h, u, .08f);
            SiegeUi.Text(new Rect(0, h * .4f, w, 40f * u), Loc.T("tablet.noSignal"), bold, 30f * u, Warn);
            SiegeUi.Text(new Rect(0, h * .4f + 44f * u, w, 26f * u), Loc.T("tablet.noSignalWhy"), middle, 14f * u, Dim);
        }

        private static float DrawObjectives(float w, float u)
        {
            rowY = 16f * u;
            Header(w, u, Loc.T("tablet.tab.objectives"));
            string all = siege ? SiegeState.Get("objectives") : "";
            if (string.IsNullOrEmpty(all)) { Row(w, u, siege ? Loc.T("tablet.noObjectives") : Loc.T("tablet.onlyInSiege"), ""); return rowY; }
            foreach (string line in all.Split(';'))
            {
                int bar = line.LastIndexOf('|');
                if (bar < 0) continue;
                string state = line.Substring(bar + 1);
                Row(w, u, Loc.Show(line.Substring(0, bar)), Loc.T(state == "ok" ? "tablet.objectiveOk" : state == "failed" ? "tablet.objectiveFailed" : "tablet.objectiveOpen"),
                    state == "ok" ? Good : state == "failed" ? Warn : (Color?)Accent);
            }
            return rowY + 10f * u;
        }

        private static float DrawReport(float w, float u)
        {
            rowY = 16f * u;
            var report = SiegeAfterAction.Last;
            if (report?.Extra == null) { Header(w, u, Loc.T("tablet.tab.report")); Row(w, u, Loc.T("tablet.noReport"), ""); return rowY; }
            foreach (var (caption, rows) in report.Extra)
            {
                Header(w, u, caption);
                foreach (var (label, value) in rows) Row(w, u, label, value);
                rowY += 8f * u;
            }
            return rowY + 10f * u;
        }
    }
}
