using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.UI;
using EFT.UI.Screens;
using HarmonyLib;
using System.Text.Json.Serialization;
using SPTushonka.Common.Http;
using UnityEngine;
using System.Reflection;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    /// <summary>One of the other players in the shared hideout, as the server says where they are.</summary>
    internal sealed class SharedOther
    {
        public string ProfileId, Aid, Name;
        public float X, Y, Z, Yaw, Speed, Age;
        // What they're moving just now (SharedCarry).
        public List<SharedCarry.Entry> Carry;
        // Their hideout dog (K9 Companion's own description of it), or null.
        public string Dog;
    }

    internal sealed class SharedChange
    {
        public string By, ById, What;
        public int Area = -1;
        public long Version;
    }

    internal sealed class SharedAnswer
    {
        public bool Ok, NotInside;
        public string Why, Aid;
        // Going in: "copy" or "scratch" if that started the shared hideout; who started it, and from whose hideout.
        public string Made, By, From;
        public long Version;
        public List<string> Inside = new List<string>();
        public List<SharedOther> Players = new List<SharedOther>();
        public SharedChange Last;
        // The latest change by anyone else (the last one alone can be your own, hiding theirs just before it).
        public long Other;
        public List<SharedLockInfo> Locks = new List<SharedLockInfo>();
        // Changes whenever anyone's things on the racks or stands do (SharedRacks).
        public long Racks;
    }

    /// <summary>
    /// The Shared Hideout: a second HIDEOUT button on the main menu, for a hideout everyone on the server shares. Going in
    /// has the server swap the shared hideout into your profile and the game reload it (the way the game reloads after an
    /// error); going out puts yours back. Your racks, stash and skills stay yours. While you're in, the server's told where
    /// you stand a few times a second and says who else is there and whether someone's changed the hideout.
    /// </summary>
    internal static class SharedHideout
    {
        /// <summary>Whether this game's player is in the shared hideout (as far as the server's told us).</summary>
        internal static bool In { get; private set; }

        internal static List<string> Names = new List<string>();
        internal static List<SharedOther> Others = new List<SharedOther>();
        internal static string MyAid;

        private static DefaultUIButton button;
        private static bool busy, passing;
        private static string notice;
        private static float noticeUntil;
        // Something that can't be shown live (mannequin poses, a station knocked down, a layout file that couldn't be fetched) or that went wrong showing:
        // reloaded at the menu, or before an edit that needs it. The others' other changes are shown as they happen (SharedLive).
        private static bool stale;

        /// <summary>The hideout's loaded again the next time the player's at the menu (or before an edit that needs it).</summary>
        internal static void ReloadAtMenu() => stale = true;
        private static long seenChange = -1;
        private static float lastBeat = -10f, lastTime, nextOwn, lastYaw;
        private static Vector3 lastSpot;
        private static float speed;
        // Whether anyone else in the hideout was moving or carrying something at the last answer.
        private static bool othersBusy;
        // How often the position poll goes while you're in the hideout: with someone else in it too (the server only counts
        // someone who's in the hideout itself, not at the menu) and anyone moving or carrying something, with everyone standing
        // still, alone in it, and at the menu.
        private const float BeatEvery = .1f, StillEvery = .3f, AloneEvery = 2f, MenuEvery = 5f;
        private static bool beating, here;
        private static readonly ConcurrentQueue<KeyValuePair<int, SharedAnswer>> answers = new ConcurrentQueue<KeyValuePair<int, SharedAnswer>>();
        // Which visit a position answer belongs to: one still on its way as you leave mustn't count on the next visit (a
        // "not inside" from after you left would put you out again as soon as you were back in).
        private static int visit;

        // A visit begins or ends: the answers to the last one's position calls are dropped, and the next call's free to go.
        private static void NewVisit()
        {
            visit++;
            while (answers.TryDequeue(out _)) { }
            beating = false;
            SharedLive.Reset();
            SharedCarry.Reset();
            SharedDogs.Reset();
            SharedRacks.Reset();
        }
        private static GUIStyle text, middle;

        private static string Mine => (Singleton<ClientApplication<IEftSession>>.Instance as TarkovApplication)?.Session?.Profile?.Id;

        private static MainMenuShowOperation Menu
        {
            get
            {
                var app = Singleton<ClientApplication<IEftSession>>.Instance as TarkovApplication;
                return app?._menuOperation;
            }
        }

        private static bool OnMainMenu
        {
            get
            {
                var screens = EftScreenManager.Instance;
                return screens != null && screens.CheckCurrentScreen(EEftScreenType.MainMenu);
            }
        }

        // The main menu, with no raid (or the hideout) in the way.
        private static bool AtMenuNow
        {
            get
            {
                if (!OnMainMenu) return false;
                return !Singleton<GameWorld>.Instantiated || Interop.IsHideout(Singleton<GameWorld>.Instance);
            }
        }

        /// <summary>The hideout's own player, when the hideout is what's on the screen (not the menu with the hideout still loaded behind it).</summary>
        internal static Player HideoutPlayer
        {
            get
            {
                // Asked many times a frame (the poll, the puppets, the live changes, each GUI event): looked up once.
                int frame = Time.frameCount;
                if (frame == playerFrame) return playerNow;
                playerFrame = frame;
                playerNow = null;
                var world = Interop.HideoutWorld;
                if (world == null || world.MainPlayer == null) return null;
                var screens = EftScreenManager.Instance;
                if (screens == null) return null;
                // Stays so while a panel's open over it, until the menu's what's current.
                if (screens.CheckCurrentScreen(EEftScreenType.Hideout)) here = true;
                else if (screens.CheckCurrentScreen(EEftScreenType.MainMenu)) here = false;
                playerNow = here ? world.MainPlayer : null;
                return playerNow;
            }
        }

        private static int playerFrame = -1;
        private static Player playerNow;

        // ---- the button ----

        /// <summary>Whether the menu offers the Shared Hideout: only with Fika (alone there's nobody to share it with, and two
        /// hideouts is just confusing), and only while the setting's on.</summary>
        internal static bool Offered => Net.FikaInstalled && SiegeRules.SharedButton;

        private static MenuScreen menuScreen;

        /// <summary>The setting's been switched: the button goes or comes back at once (the menu's buttons spaced to suit).</summary>
        internal static void OfferChanged()
        {
            if (menuScreen != null) AddButton(menuScreen);
            else if (!Offered) button = null;
        }

        internal static void AddButton(MenuScreen menu)
        {
            try
            {
                menuScreen = menu;
                var original = menu._hideoutButton;
                if (original == null) return;
                if (button != null)
                {
                    button.GetComponent<SharedButtonPlace>()?.Restore();
                    button.gameObject.SetActive(false); // gone only at the frame's end: not to be taken for one of the menu's
                    UnityEngine.Object.Destroy(button.gameObject);
                    button = null;
                }
                if (!Offered)
                {
                    Plugin.Log.LogInfo(Net.FikaInstalled ? "[siege] shared: the Shared Hideout's switched off on the server (SharedHideout in config.json)."
                        : "[siege] shared: no Fika, so no Shared Hideout button: there's nobody to share it with.");
                    return;
                }
                button = UnityEngine.Object.Instantiate(original, original.transform.parent);
                button.name = "Hideout Siege shared hideout button";
                button.transform.SetSiblingIndex(original.transform.GetSiblingIndex() + 1);
                PlaceUnder(menu, original, button);
                button.OnClick.RemoveAllListeners();
                button.OnClick.AddListener(() => Press());
                button.SetRawText(Loc.T("shared.button"), original._fontSize);
                button.gameObject.SetActive(original.gameObject.activeSelf);
                Loc.Changed -= Rename;
                Loc.Changed += Rename;
                Plugin.Log.LogInfo("[siege] shared: the Shared Hideout button's on the main menu.");
            }
            catch (Exception e)
            {
                button = null;
                Plugin.Log.LogWarning("[siege] shared: couldn't put a button on the menu, drawing one: " + e.Message);
            }
        }

        // Directly under HIDEOUT. With a layout group the sibling order does it; without one, the clone sits on top of HIDEOUT.
        // The column is every shown button of the menu whose middle lines up with HIDEOUT's on screen (world space, as EXIT's
        // anchors and parent needn't be HIDEOUT's), and it's spread out again evenly between its top and bottom buttons, so
        // the menu keeps its height (one more step down would put EXIT on the taskbar). Gaps are never closer than a button's
        // height; if they would be, the column grows downwards instead.
        private static void PlaceUnder(MenuScreen menu, DefaultUIButton original, DefaultUIButton clone)
        {
            var parent = original.transform.parent as RectTransform;
            var from = original.transform as RectTransform;
            var to = clone.transform as RectTransform;
            if (parent == null || from == null || to == null) return;
            if (parent.GetComponent<UnityEngine.UI.LayoutGroup>() != null)
            {
                Plugin.Log.LogInfo($"[siege] shared: the button's under HIDEOUT (the menu's layout puts it at {to.GetSiblingIndex()}), 0 buttons moved.");
                return;
            }
            Vector3 Middle(RectTransform r) => r.TransformPoint(r.rect.center);
            float Height(RectTransform r) => Mathf.Abs(r.TransformVector(0f, r.rect.height, 0f).y);
            var hideout = Middle(from);
            float height = Height(from);
            var column = new List<RectTransform>();
            foreach (var b in menu.GetComponentsInChildren<DefaultUIButton>(false))
            {
                var r = b.transform as RectTransform;
                if (r == null || r == to || (r != from && !b.gameObject.activeInHierarchy)) continue;
                if (Mathf.Abs(Middle(r).x - hideout.x) > height * .5f) continue;
                if (r != from && Mathf.Abs(Middle(r).y - hideout.y) < height * .25f) continue; // one sitting on HIDEOUT
                if (!column.Contains(r)) column.Add(r);
            }
            if (!column.Contains(from)) column.Add(from);
            column = column.OrderByDescending(r => Middle(r).y).ToList();
            column.Insert(column.IndexOf(from) + 1, to);
            var place = clone.gameObject.AddComponent<SharedButtonPlace>();
            float top = Middle(column[0]).y, bottom = Middle(column[column.Count - 1] == to ? from : column[column.Count - 1]).y;
            float step = column.Count > 2 ? (top - bottom) / (column.Count - 1) : 0f;
            if (step < height) step = height * 1.1f;
            var moved = new List<string>();
            for (int i = 1; i < column.Count; i++)
            {
                var r = column[i];
                float by = top - step * i - Middle(r == to ? from : r).y;
                if (r == to) { to.position = from.position + new Vector3(0f, by, 0f); continue; }
                if (Mathf.Abs(by) < .01f) continue;
                place.Move(r, new Vector3(0f, by, 0f));
                moved.Add(r.name);
            }
            Plugin.Log.LogInfo($"[siege] shared: the button's under HIDEOUT, {column.Count} in the column a step of {step:0.#} apart; {moved.Count} buttons moved ({string.Join(", ", moved)}).");
        }

        private static void Rename()
        {
            try { if (button != null) button.SetRawText(Loc.T("shared.button"), button._fontSize); }
            catch (Exception) { }
        }

        /// <summary>The menu's hiding or showing its buttons (in a raid, reconnecting): ours goes with the HIDEOUT one.</summary>
        internal static void Follow(MenuScreen menu)
        {
            try { if (button != null && menu._hideoutButton != null) button.gameObject.SetActive(menu._hideoutButton.gameObject.activeSelf); }
            catch (Exception) { }
        }

        // ---- in and out ----

        private static SharedAnswer Ask(string route, object body = null)
        {
            string answer = RequestHandler.PostJson(route, Json.Write(body ?? new { }));
            return string.IsNullOrEmpty(answer) ? null : Json.Read<SharedAnswer>(answer);
        }

        // The position poll, ten times a second: the same request, without the line the game's request helper writes to the log
        // for each one (ten a second in everyone's log otherwise). Off the main thread.
        private static async Task<SharedAnswer> AskQuietly(string route, object body)
        {
            byte[] sent = System.Text.Encoding.UTF8.GetBytes(Json.Write(body));
            byte[] got = await RequestHandler.HttpClient.PostAsync(route, sent);
            string answer = got == null ? null : System.Text.Encoding.UTF8.GetString(got);
            return string.IsNullOrEmpty(answer) ? null : Json.Read<SharedAnswer>(answer);
        }

        // The game's own reload of the profile and the hideout, as it does after an error.
        private static async Task Reload()
        {
            var menu = Menu;
            if (menu == null) throw new Exception("no menu to reload");
            // What's loaded now is the server's as it stands: the live changes start again from it.
            SharedLive.Reset();
            SharedCarry.Reset();
            SharedDogs.Reset();
            SharedRacks.Reset();
            // The layouts the other mods keep (decorations, moved areas, rooms) are the shared ones' before the hideout loads.
            if (In) await Task.Run(SharedLayouts.Download);
            else if (SharedLayouts.Active)
            {
                // Out: the shared hideout unloaded while the other mods still write the shared files, and only then are they yours again.
                try { if (menu._hideoutController != null) await menu._hideoutController.UnloadHideout().AsManaged(); }
                catch (Exception e) { Plugin.Log.LogWarning("[siege] shared: unloading the shared hideout: " + e.Message); }
                SharedLayouts.Active = false;
                Plugin.Log.LogInfo("[siege] shared: the shared hideout's unloaded: the layout files are your own again.");
            }
            // Once more if it throws part-way (a listener of the old hideout's that's gone, say): stopped there, the game sits on its
            // loading icon for good, with nothing to press.
            try { await menu.AfterErrorHandler(); }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[siege] shared: the game's reload stopped part-way, trying it again: " + e.Message);
                await Task.Delay(500);
                await menu.AfterErrorHandler();
            }
            float until = Time.realtimeSinceStartup + 25f;
            while (!SiegeLauncher.MenuReady && Time.realtimeSinceStartup < until) await Task.Delay(250);
            stale = false;
            SharedLive.Reset();
        }

        internal static void Say(string line, float seconds = 8f)
        {
            notice = line;
            noticeUntil = Time.realtimeSinceStartup + seconds;
        }

        /// <summary>What <see cref="ReloadIfStale"/> found: up to date, loaded again just now, or already busy with something.</summary>
        internal enum Freshness { Fresh, Reloaded, Busy }

        /// <summary>
        /// Before an edit (decorating, building, a station): the others' changes the scene doesn't show yet are shown first, live.
        /// Only if that can't be done, or it's decorating or the floor plan after someone else changed a layout file (which can't be
        /// shown live, and would be saved over), is the hideout loaded again now. The caller then carries on with what was asked,
        /// because the scene it was for has gone and has to be opened again.
        /// </summary>
        internal static async Task<Freshness> ReloadIfStale(string kind = null)
        {
            if (busy) return Freshness.Busy;
            bool caughtUp = await SharedLive.CatchUp();
            bool layout = kind == "decor" || kind == "extensions";
            // Someone else's layout changes being written here: waited for, so what's edited is what they left (each mod looks at
            // its file again as the edit opens).
            bool settled = !layout || !caughtUp || await SharedLayouts.Settled();
            string why = !caughtUp ? "the others' changes couldn't be shown live" : SharedLive.MustReload ? "showing a change went wrong"
                : layout && (!settled || SharedLive.LayoutStale) ? "someone else's layout changes couldn't be shown live" : null;
            if (why == null) return Freshness.Fresh;
            if (busy) return Freshness.Busy;
            busy = true;
            try
            {
                Plugin.Log.LogInfo($"[siege] shared: loading the hideout again before it's edited ({kind ?? "?"}): {why}.");
                await Reload();
                Open(EMenuType.Hideout);
                Say(Loc.T("shared.lock.reloaded"), 8f);
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] shared: couldn't reload the hideout: " + e.Message); stale = false; }
            finally { busy = false; }
            return Freshness.Reloaded;
        }

        /// <summary>Until the hideout's on the screen again after a reload (at most 40 s), and a moment more for the mods that dress it.</summary>
        internal static async Task WaitForHideout()
        {
            float until = Time.realtimeSinceStartup + 40f;
            while (HideoutPlayer == null && Time.realtimeSinceStartup < until) await Task.Delay(250);
            await Task.Delay(1500);
        }

        /// <summary>After a reload: a station's panel opened again, as the game does when it's sent to one.</summary>
        internal static void ReopenArea(int type)
        {
            try
            {
                var menu = Menu;
                if (menu == null) { Plugin.Log.LogWarning("[siege] shared: no menu to open the station's panel from."); return; }
                Plugin.Log.LogInfo($"[siege] shared: opening the panel of area {type} again after the reload.");
                // As the game does when it's sent to a station: the hideout opened on that area's panel.
                passing = true;
                try { menu.OpenHideoutAtAreaSync((EAreaType)type); }
                finally { passing = false; }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] shared: couldn't open the station's panel again: " + e.Message); }
        }

        /// <summary>What to start the shared hideout from instead of someone's hideout.</summary>
        internal const string Scratch = "scratch";

        /// <summary>
        /// The Shared Hideout button: in, and the hideout opened. The first time anyone goes in, it asks first how the shared hideout
        /// starts (<see cref="SharedStart"/>), and comes back here with the answer: a profile's id to copy, or <see cref="Scratch"/>.
        /// </summary>
        /// <param name="after">Instead of opening the hideout once in: this (defending it from the menu).</param>
        internal static async void Press(string from = null, Action after = null)
        {
            if (busy) return;
            busy = true;
            bool done = false;
            try
            {
                if (!In)
                {
                    // Not when defending it from the menu: there's one to defend.
                    if (from == null && after == null)
                    {
                        // Your own layouts go to the server first, so they're there to copy.
                        string mine = Mine;
                        var choices = await Task.Run(() =>
                        {
                            SharedLayouts.SendOwn(mine);
                            return SharedStart.Fetch();
                        });
                        if (choices != null && choices.Fresh && OnMainMenu)
                        {
                            SharedStart.Show(choices);
                            return;
                        }
                    }
                    var answer = await Task.Run(() => Ask(SiegeIds.RouteSharedEnter, new { From = from }));
                    if (answer == null || !answer.Ok)
                    {
                        string why = answer?.Why ?? "no answer";
                        Plugin.Log.LogWarning("[siege] shared: the server wouldn't have us in: " + why);
                        Say(Loc.T("shared.refused", Loc.Has("shared.why." + why) ? Loc.T("shared.why." + why) : why));
                        return;
                    }
                    NewVisit();
                    In = true;
                    SharedLayouts.Active = true;
                    MenuAlert.Refresh();
                    SharedLayouts.Watch(true);
                    MyAid = answer.Aid;
                    seenChange = -1;
                    Names = answer.Inside ?? new List<string>();
                    Plugin.Log.LogInfo($"[siege] shared: went in; {Names.Count} inside ({string.Join(", ", Names)}); version {answer.Version}.");
                    await Reload();
                    // How it started, if this was the start of it; or that someone else started it while you were choosing.
                    if (answer.Made == "copy") Say(Loc.T("shared.start.copied", answer.From), 12f);
                    else if (answer.Made == Scratch) Say(Loc.T("shared.start.scratched"), 12f);
                    else if (from != null) Say(string.IsNullOrEmpty(answer.From) ? Loc.T("shared.start.alreadyScratch", answer.By) : Loc.T("shared.start.already", answer.By, answer.From), 12f);
                    if (!string.IsNullOrEmpty(answer.Made)) Plugin.Log.LogInfo($"[siege] shared: started the shared hideout ({answer.Made}{(string.IsNullOrEmpty(answer.From) ? "" : ", from " + answer.From + "'s")}).");
                }
                else if (stale) await Reload();
                if (after == null) Open(EMenuType.Hideout);
                done = true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("[siege] shared: going in failed: " + e);
                Say(Loc.T("shared.failed"));
            }
            finally { busy = false; }
            // After the flag's down, so what follows (the defence) can use the menu.
            if (done && after != null)
            {
                try { after(); }
                catch (Exception e) { Plugin.Log.LogError("[siege] shared: " + e); }
            }
        }

        private static void Open(EMenuType screen)
        {
            var menu = Menu;
            if (menu == null) return;
            passing = true;
            try { menu.ShowScreen(screen, true); }
            finally { passing = false; }
        }

        /// <summary>The menu's own HIDEOUT or PLAY pressed while in the shared hideout: back to your own first, then on.</summary>
        internal static bool Intercept(EMenuType type)
        {
            if (!In || passing || busy || (type != EMenuType.Hideout && type != EMenuType.Play)) return false;
            LeaveThen(type);
            return true;
        }

        /// <summary>Out of the shared hideout (the game reloaded with yours), and on to this screen if there's one.</summary>
        internal static async void LeaveThen(EMenuType? then, Action after = null)
        {
            if (busy || !In) return;
            busy = true;
            try
            {
                await LeaveNow("pressed");
                if (then.HasValue) Open(then.Value);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("[siege] shared: leaving failed: " + e);
                Say(Loc.T("shared.failed"));
            }
            finally { busy = false; }
            // After the flag's down, so what follows (a siege of your own) can use the menu.
            try { after?.Invoke(); }
            catch (Exception e) { Plugin.Log.LogError("[siege] shared: " + e); }
        }

        private static async Task LeaveNow(string why)
        {
            await Task.Run(() => Ask(SiegeIds.RouteSharedLeave));
            Plugin.Log.LogInfo($"[siege] shared: left ({why}).");
            Out();
            await Reload();
        }

        // No longer inside, as far as this game's concerned: the visit's over and the others gone from it.
        private static void Out()
        {
            In = false;
            NewVisit();
            MenuAlert.Refresh();
            SharedLayouts.Watch(false);
            Names = new List<string>();
            Others = new List<SharedOther>();
            SharedPuppets.Clear();
        }

        // ---- every frame ----

        /// <summary>For the trace's status line: inside or not, who else is, and how often it's beating.</summary>
        internal static string Gauge()
        {
            if (!In && !SharedLayouts.Active) return null;
            return $"in {In}, layouts {SharedLayouts.Active}, {Others.Count} others ({string.Join(", ", Others.Select(o => o.Name))}), stale {stale}, busy {busy}";
        }

        internal static void Update()
        {
            // The server's said to put the button up or take it down.
            if (SiegeRules.SharedButtonChanged()) OfferChanged();
            SharedLocks.Update();
            SharedPuppets.Update();
            SharedLayouts.Update();
            // Whatever's out of date (someone else's change, or being put back in your own hideout) is loaded at the menu, never in a raid.
            if (stale && !busy && AtMenuNow && SiegeLauncher.MenuReady) ReloadNow();
            float now = Time.realtimeSinceStartup;
            // At the menu, now and then: your own layouts to the server (only if they've changed), so anyone starting the shared
            // hideout can copy yours while you're not here.
            if (!In && !SharedLayouts.Active && Offered && now >= nextOwn && AtMenuNow && SiegeLauncher.MenuReady)
            {
                nextOwn = now + 60f;
                string mine = Mine;
                Task.Run(() => SharedLayouts.SendOwn(mine));
            }
            if (!In) return;
            while (answers.TryDequeue(out var answer)) if (answer.Key == visit) Got(answer.Value);
            if (busy) return;
            // The others' changes, shown as they happen.
            SharedLive.Update();
            SharedRacks.Update();
            // What the others are moving, gliding after them.
            SharedCarry.Update();
            var player = HideoutPlayer;
            if (beating) return;
            // Ten times a second inside while someone else is in the hideout too and anyone's moving, turning or carrying
            // something (you as soon as you start: it's looked at every frame), so they're seen moving smoothly. With everyone
            // still, three times a second: changes are still heard within a third of a second, and someone setting off is
            // going ten a second again by their next step. Alone in it (the others at the menu, or no one else in), every two
            // seconds: nobody's there to see you, and someone coming in is heard within two seconds. One at a time, so a slow
            // server just slows it down.
            float every = player == null ? MenuEvery : Others.Count == 0 ? AloneEvery : othersBusy || Busy(player) ? BeatEvery : StillEvery;
            if (now < lastBeat + every) return;
            lastBeat = now;
            var body = new { X = 0f, Y = 0f, Z = 0f, Yaw = 0f, Speed = 0f, Here = false, Carry = (List<SharedCarry.Entry>)null, Dog = (string)null };
            if (player != null)
            {
                Vector3 at = player.Position;
                float dt = now - lastTime;
                if (dt > 0f && dt < 1f) speed = Mathf.Lerp(speed, Vector3.Distance(at, lastSpot) / dt, .5f);
                lastSpot = at;
                lastTime = now;
                lastYaw = player.Rotation.x;
                body = new { X = at.x, Y = at.y, Z = at.z, Yaw = player.Rotation.x, Speed = speed, Here = true, Carry = SharedCarry.Collect(), Dog = SharedDogs.Mine() };
            }
            beating = true;
            int of = visit;
            Task.Run(async () =>
            {
                try { answers.Enqueue(new KeyValuePair<int, SharedAnswer>(of, await AskQuietly(SiegeIds.RouteSharedPos, body) ?? new SharedAnswer { Why = "no answer" })); }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning("[siege] shared: couldn't reach the server: " + e.Message);
                    answers.Enqueue(new KeyValuePair<int, SharedAnswer>(of, new SharedAnswer { Why = "unreachable" }));
                }
            });
        }

        // This player's moved or turned since the last poll (2 cm, 2 degrees), is still slowing down, or is carrying something.
        private static bool Busy(Player player) =>
            speed > .05f || (player.Position - lastSpot).sqrMagnitude > .0004f || Mathf.Abs(Mathf.DeltaAngle(player.Rotation.x, lastYaw)) > 2f || SharedCarry.Busy;

        // The hideout loaded again now, at the menu (what couldn't be shown live).
        private static async void ReloadNow()
        {
            if (busy) return;
            busy = true;
            try { await Reload(); }
            catch (Exception e)
            {
                // Not tried again and again: the next edit that needs it loads it (ReloadIfStale).
                Plugin.Log.LogWarning("[siege] shared: couldn't reload the hideout: " + e.Message);
                stale = false;
            }
            finally { busy = false; }
        }

        private static void Dropped()
        {
            // The server's not got us in (it was restarted, it dropped us as gone quiet, or a raid started): ours is what it holds
            // now. The game's profile is reloaded when it's at the menu, never in the middle of a raid or its results.
            Out();
            stale = true;
            Say(Loc.T("shared.dropped"), 12f);
        }

        /// <summary>The server's not got you in (a siege's launch found out): reloaded with your own hideout.</summary>
        internal static void NotInAnyMore()
        {
            Plugin.Log.LogWarning("[siege] shared: the server says we're not inside any more.");
            Dropped();
        }

        /// <summary>A raid's over: the server put everyone back in their own hideout when it was taken out of their profile.</summary>
        internal static void AfterRaid()
        {
            if (!In) return;
            Plugin.Log.LogInfo("[siege] shared: the raid's over: you're back in your own hideout.");
            Dropped();
            notice = null;
        }

        private static void Got(SharedAnswer a)
        {
            beating = false;
            if (!In) return;
            if (a.NotInside) { NotInAnyMore(); return; }
            if (!a.Ok) return;
            string mine = Mine;
            SharedLocks.Heard(a.Locks, mine);
            Others = (a.Players ?? new List<SharedOther>()).Where(p => p.ProfileId != mine).ToList();
            othersBusy = false;
            foreach (var other in Others)
                if (other.Speed > .05f || other.Carry != null) { othersBusy = true; break; }
            SharedCarry.Heard(Others);
            SharedDogs.Heard(Others);
            SharedRacks.Heard(a.Racks);
            // Someone else's change: shown in this game's scene as soon as it's fetched (SharedLive).
            SharedLive.Heard(a.Other);
            // Someone else's layout file (a moved area, decorations, a floor plan): fetched now, without waiting to be told so again
            // by the hideout's own changes, which are fetched next (SharedLive: it isn't fetched twice).
            if (a.Last != null && a.Last.What == "layout" && a.Last.ById != mine) SharedLayouts.RefreshFor(a.Last.Version);
            var change = a.Last;
            if (change == null || change.Version <= 0) return;
            if (seenChange < 0) { seenChange = change.Version; return; }
            if (change.Version <= seenChange) return;
            seenChange = change.Version;
            // Your own changes are already on your screen.
            if (change.ById == Mine) return;
            string area = change.Area >= 0 ? AreaName(change.Area) : null;
            Say(area != null ? Loc.T("shared.changed", change.By, area) : Loc.T("shared.changedNoArea", change.By), 10f);
            Plugin.Log.LogInfo($"[siege] shared: {change.By} changed the hideout ({change.What}{(area != null ? ", " + area : "")}); it's shown here as soon as it's fetched.");
        }

        internal static string AreaName(int type)
        {
            string key = "hideout_area_" + type + "_name", name = null;
            try { name = key.Localized(); }
            catch (Exception) { }
            return string.IsNullOrEmpty(name) || name == key ? "#" + type : name;
        }

        // ---- on screen ----

        internal static void Draw()
        {
            // The first time in: how the shared hideout starts, over the menu (gone if the menu is).
            if (SharedStart.Open)
            {
                if (!OnMainMenu) SharedStart.Close();
                else
                {
                    SiegeUi.Prepare();
                    SharedStart.Draw(UnityEngine.Screen.height / 1080f);
                    return;
                }
            }
            if (!In && button != null && (string.IsNullOrEmpty(notice) || Time.realtimeSinceStartup > noticeUntil)) return;
            SiegeUi.Prepare();
            if (text == null)
            {
                text = SiegeUi.Style(TextAnchor.MiddleLeft, true);
                middle = SiegeUi.Style(TextAnchor.MiddleCenter, true);
            }
            float unit = UnityEngine.Screen.height / 1080f;
            bool menu = OnMainMenu && SiegeLauncher.MenuReady;
            var screens = EftScreenManager.Instance;
            bool hideout = screens != null && HideoutPlayer != null;
            // No button on the game's own menu (it couldn't make one): one of ours, by the countdown.
            if (!In && button == null && menu && Offered) DrawFallbackButton(unit);
            if (!In)
            {
                DrawNotice(unit, 40f * unit);
                return;
            }
            if (!menu && !hideout) return;
            // The overrun screen's title and tabs are where it goes: it waits till that's closed.
            if (SiegeDefeatScreen.Showing || SiegeThreatBoard.Open) return;
            // No badge and no buttons: the menu's own HIDEOUT or PLAY takes you back to your own (Intercept), who else is in is
            // there to see, and the others' changes are shown as they happen (SharedLive). The few that can't be (mannequin poses,
            // something that went wrong showing) are loaded at the menu, or before an edit that needs them (ReloadIfStale). Only
            // what's said (someone's change, an edit someone else has) shows, briefly, at the top left.
            DrawNotice(unit, 64f * unit);
        }

        private static void DrawNotice(float unit, float y)
        {
            if (string.IsNullOrEmpty(notice) || Time.realtimeSinceStartup > noticeUntil || Event.current.type != EventType.Repaint) return;
            float fade = Mathf.Clamp01((noticeUntil - Time.realtimeSinceStartup) / .6f);
            var box = new Rect(16f * unit, y, 420f * unit, 24f * unit);
            SiegeSharedPanel(box, unit, false, fade);
            SiegeUi.Text(new Rect(box.x + 12f * unit, box.y, box.width - 16f * unit, box.height), notice, text, 12f * unit, new Color(SiegeUi.Ink.r, SiegeUi.Ink.g, SiegeUi.Ink.b, fade));
        }

        private static void DrawFallbackButton(float unit)
        {
            var box = new Rect(16f * unit, 40f * unit, 170f * unit, 28f * unit);
            if (Event.current.type == EventType.Repaint)
            {
                bool over = box.Contains(Event.current.mousePosition);
                SiegeSharedPanel(box, unit, over);
                SiegeUi.Text(box, Loc.T("shared.button"), middle, 12f * unit, over ? SiegeUi.Ink : SiegeUi.Dim);
            }
            SiegeUiShield.Cover("sharedButton", box);
            if (GUI.Button(box, GUIContent.none, GUIStyle.none)) Press();
        }

        private static void SiegeSharedPanel(Rect r, float unit, bool over = false, float fade = 1f)
        {
            SiegeUi.Fill(r, new Color(over ? .2f : .03f, over ? .2f : .03f, over ? .19f : .03f, .85f * fade));
            float t = Mathf.Max(1f, Mathf.Round(unit));
            var edge = new Color(1f, 1f, 1f, (over ? .35f : .12f) * fade);
            SiegeUi.Fill(new Rect(r.x, r.y, r.width, t), edge);
            SiegeUi.Fill(new Rect(r.x, r.yMax - t, r.width, t), edge);
            SiegeUi.Fill(new Rect(r.x, r.y, t, r.height), edge);
            SiegeUi.Fill(new Rect(r.xMax - t, r.y, t, r.height), edge);
            SiegeUi.Fill(new Rect(r.x, r.y, 2f * unit, r.height), new Color(.2f, .6f, .85f, fade));
        }
    }

    /// <summary>The buttons moved down to make room for ours: put back when ours goes.</summary>
    internal sealed class SharedButtonPlace : MonoBehaviour
    {
        public SharedButtonPlace(System.IntPtr pointer) : base(pointer) { }

        private readonly List<KeyValuePair<RectTransform, Vector2>> moved = new List<KeyValuePair<RectTransform, Vector2>>();

        internal void Move(RectTransform r, Vector3 worldBy)
        {
            moved.Add(new KeyValuePair<RectTransform, Vector2>(r, r.anchoredPosition));
            r.position += worldBy;
        }

        internal void Restore()
        {
            foreach (var m in moved) if (m.Key != null) m.Key.anchoredPosition = m.Value;
            if (moved.Count > 0) Plugin.Log.LogInfo($"[siege] shared: {moved.Count} menu buttons put back.");
            moved.Clear();
        }

        private void OnDestroy() => Restore();
    }

    internal sealed class SharedButtonPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(MenuScreen), nameof(MenuScreen.Awake));

        [PatchPostfix]
        private static void Postfix(MenuScreen __instance) => SharedHideout.AddButton(__instance);
    }

    // The menu hides and shows its buttons (in a raid, while reconnecting): the Shared Hideout's goes with HIDEOUT.
    internal sealed class SharedButtonFollowPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(MenuScreen), nameof(MenuScreen.ChangeScreenInGameStatus));

        [PatchPostfix]
        private static void Postfix(MenuScreen __instance) => SharedHideout.Follow(__instance);
    }

    internal sealed class SharedButtonReconnectPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(MenuScreen), nameof(MenuScreen.ChangeToReconnectionAvailable));

        [PatchPostfix]
        private static void Postfix(MenuScreen __instance) => SharedHideout.Follow(__instance);
    }

    // HIDEOUT and PLAY, while in the shared hideout: yours is put back first.
    internal sealed class SharedClickPatch : ModulePatch
    {
        // MenuScreen.Click is copied into each button: what it calls is the menu's, which the task bar uses too, so only
        // while the main menu's showing.
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(MainMenuShowOperation), nameof(MainMenuShowOperation.ShowScreen));

        [PatchPrefix]
        private static bool Prefix(EMenuType screen, bool turnOn) =>
            !turnOn || !MenuShowing() || !SharedHideout.Intercept(screen);

        private static bool MenuShowing()
        {
            if (!MonoBehaviourSingleton<CommonUI>.Instantiated) return false;
            var menu = MonoBehaviourSingleton<CommonUI>.Instance.MenuScreen;
            return menu != null && menu.isActiveAndEnabled;
        }
    }
}
