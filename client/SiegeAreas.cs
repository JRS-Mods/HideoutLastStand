using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.Hideout;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;
using System.Reflection;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    /// <summary>
    /// The siege's own hideout areas (the server's SiegeAreas): Surveillance (which fits the shutters) and the Barracks. They're in
    /// the bar along the bottom with the game's own, built and upgraded from their icons like any other. The game knows an
    /// area by a template (its levels, icon, behaviour) and a thing in the scene (where it is, its camera, its icon's spot,
    /// what you click): each of ours gets a template made from the Security's, and a scene part made from the Library's,
    /// put in one of your built extension rooms with nothing else in it.
    /// </summary>
    internal static partial class SiegeAreas
    {
        // (51 was Shutter control: part of Surveillance now.)
        internal const EAreaType Surveillance = (EAreaType)50, Barracks = (EAreaType)52;
        internal static readonly EAreaType[] All = { Surveillance, Barracks };
        private static readonly Dictionary<EAreaType, Sprite> icons = new Dictionary<EAreaType, Sprite>();

        internal static bool Ours(EAreaType type) => (int)type >= 50 && (int)type <= 52;

        private static string Id(EAreaType type) => "6a5e6e1e00000000002000" + ((int)type).ToString("x2");

        // ---- the templates ------------------------------------------------------------------------------------------

        // Before the hideout makes its areas from its templates: ours go in with them, for the ones the server has.
        internal sealed class TemplatesPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(HideoutRepresentation), nameof(HideoutRepresentation.PrepareAreaData));

            [PatchPrefix]
            private static void Prefix(HideoutRepresentation __instance)
            {
                try
                {
                    var mine = __instance._areaTemplates;
                    var backend = __instance.BackendTemplatesData;
                    if (mine == null || backend == null) return;
                    var security = mine.FirstOrDefault(t => t != null && t.Type == EAreaType.Security);
                    if (security == null) return;
                    var added = new List<AreaTemplate>();
                    foreach (var type in All)
                    {
                        if (mine.Any(t => t != null && t.Type == type)) continue;
                        var served = backend.FirstOrDefault(t => t != null && t.Type == type);
                        if (served == null) continue;
                        added.Add(Make(security, type, served.Stages?.Count ?? 2));
                    }
                    if (added.Count == 0) return;
                    __instance._areaTemplates = mine.Concat(added).ToArray();
                    Plugin.Log.LogInfo($"[areas] {added.Count} of the siege's areas are in the hideout's list.");
                }
                catch (Exception e) { Plugin.Log.LogError("[areas] Couldn't add the siege's areas: " + e); }
            }
        }

        private static AreaTemplate Make(AreaTemplate security, EAreaType type, int stages)
        {
            var t = Object.Instantiate(security);
            t.name = "Hideout Siege area " + (int)type;
            t.Type = type;
            t.Id = Id(type);
            t.NeedsFuel = false;
            t.DisplayLevel = true;
            t.AreaIcon = Icon(type, security.AreaIcon) ?? security.AreaIcon;
            t.AreaBehaviour = new SecurityBehaviour();
            // Levels of its own: the server's requirements and times go into them, as for any area.
            t.Stages = new Il2CppSystem.Collections.Generic.Dictionary<int, Stage>();
            for (int level = 0; level < Math.Max(2, stages); level++) t.Stages[level] = new Stage();
            t.Init();
            return t;
        }

        private static bool measured;

        // Once: what the game's own area icons are like, for the log (the size ours are made to).
        private static void Measure(Sprite security)
        {
            if (measured) return;
            measured = true;
            try
            {
                var shown = new List<string>();
                foreach (var t in Resources.FindObjectsOfTypeAll<AreaTemplate>().Where(t => t != null && t.AreaIcon != null && !Ours(t.Type)).OrderBy(t => t.Type != EAreaType.Security).Take(3))
                {
                    var s = t.AreaIcon;
                    shown.Add($"{t.Type}: \"{s.name}\" rect {s.rect.width}x{s.rect.height}, texture {s.texture?.width}x{s.texture?.height} {s.texture?.format}, " +
                        $"{s.pixelsPerUnit} px a unit, pivot {s.pivot}, border {s.border}, packed {s.packed}");
                }
                if (shown.Count == 0 && security != null) shown.Add($"Security: rect {security.rect.width}x{security.rect.height}, {security.pixelsPerUnit} px a unit, pivot {security.pivot}");
                Plugin.Log.LogInfo("[areas] The game's area icons: " + string.Join("; ", shown) + ".");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[areas] Couldn't measure the game's area icons: " + e.Message); }
        }

        /// <summary>
        /// The area's icon: icons\area_&lt;type&gt;.png beside the plugin (54 px, shadowed) or area_&lt;type&gt;_small.png (28 px),
        /// whichever is nearer the Security icon's size, laid out as the Security's is. If neither is there, one drawn here.
        /// </summary>
        private static Sprite Icon(EAreaType type, Sprite security)
        {
            if (icons.TryGetValue(type, out var made) && made != null) return made;
            Measure(security);
            float wanted = security != null ? Mathf.Max(security.rect.width, security.rect.height) : 54f;
            float ppu = security != null ? security.pixelsPerUnit : 100f;
            Vector2 pivot = security != null && security.rect.width > 0 ? new Vector2(security.pivot.x / security.rect.width, security.pivot.y / security.rect.height) : new Vector2(.5f, .5f);
            Vector4 border = security != null ? security.border : Vector4.zero;
            Texture2D texture = null;
            try
            {
                string folder = System.IO.Path.Combine(Plugin.Folder, "icons");
                string big = System.IO.Path.Combine(folder, $"area_{(int)type}.png"), small = System.IO.Path.Combine(folder, $"area_{(int)type}_small.png");
                string path = Mathf.Abs(wanted - 28f) < Mathf.Abs(wanted - 54f) && System.IO.File.Exists(small) ? small : System.IO.File.Exists(big) ? big : System.IO.File.Exists(small) ? small : null;
                if (path != null)
                {
                    // Not compressed and no mipmaps: a UI icon this small blurs and gets block edges otherwise.
                    texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "Hideout Siege area icon " + (int)type, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                    if (!ImageConversion.LoadImage(texture, System.IO.File.ReadAllBytes(path), true)) { Object.Destroy(texture); texture = null; }
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning($"[areas] Couldn't read the icon for area {(int)type}: {e.Message}"); texture = null; }
            if (texture == null) texture = Drawn(type, Mathf.Clamp(Mathf.RoundToInt(wanted), 16, 128));
            // As many pixels a unit as the Security's, for its size: ours then take up the same room as it does.
            float scale = Mathf.Max(texture.width, texture.height) / Mathf.Max(1f, wanted);
            made = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), pivot, ppu * scale, 0, SpriteMeshType.FullRect, border);
            made.name = texture.name;
            icons[type] = made;
            Plugin.Log.LogInfo($"[areas] Area {(int)type}'s icon is {texture.width}x{texture.height} at {ppu * scale:F0} px a unit (the Security's is {wanted} px).");
            return made;
        }

        // If the icon files are missing: the glyph alone in the game's off-white, lit from above, with no hexagon (the
        // bar draws its own).
        private static Texture2D Drawn(EAreaType type, int size)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Hideout Siege area icon " + (int)type, wrapMode = TextureWrapMode.Clamp };
            var clear = new Color(0, 0, 0, 0);
            Color top = new Color32(236, 235, 229, 255), bottom = new Color32(186, 184, 176, 255);
            var mark = type == Surveillance ? Glyph.Eye : Glyph.Bunk;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    bool on = Draws(mark, (x + .5f - size / 2f) / (size * .48f), (y + .5f - size / 2f) / (size * .48f));
                    texture.SetPixel(x, y, on ? Color.Lerp(bottom, top, y / (float)size) : clear);
                }
            texture.Apply();
            return texture;
        }

        private enum Glyph { Eye, Shutter, Bunk }

        // The mark on it, in a square from -1 to 1.
        private static bool Draws(Glyph glyph, float x, float y)
        {
            switch (glyph)
            {
                case Glyph.Eye:
                    // A camera: a body, a lens, and the bracket.
                    bool body = x > -.9f && x < .5f && y > -.3f && y < .35f;
                    bool lens = (x - .62f) * (x - .62f) + y * y < .09f;
                    bool post = x > -.2f && x < 0f && y < -.3f && y > -.85f;
                    return body || lens || post;
                case Glyph.Shutter:
                    // A frame, slats across it.
                    bool frame = (Mathf.Abs(x) < .8f && Mathf.Abs(y) < .85f) && (Mathf.Abs(x) > .65f || y > .7f);
                    bool slat = Mathf.Abs(x) < .65f && y < .7f && y > -.85f && Mathf.Repeat(y + .85f, .3f) < .17f;
                    return frame || slat;
                default:
                    // Two bunks, one above the other.
                    bool posts = (Mathf.Abs(x + .8f) < .08f || Mathf.Abs(x - .8f) < .08f) && Mathf.Abs(y) < .9f;
                    bool beds = Mathf.Abs(x) < .8f && (Mathf.Abs(y - .4f) < .12f || Mathf.Abs(y + .5f) < .12f);
                    return posts || beds;
            }
        }

        // ---- the scene parts ----------------------------------------------------------------------------------------

        // Before the hideout's controller sets its areas up: each of ours that has data gets a scene part, in a room.
        internal sealed class ScenePatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(HideoutController), nameof(HideoutController.InitHideoutAreas));

            [PatchPrefix]
            private static void Prefix(HideoutController __instance, HideoutRepresentation hideout)
            {
                try
                {
                    var areas = __instance._areas;
                    if (areas == null || hideout?.AreaDatas == null) return;
                    if (!areas.TryGetValue(EAreaType.Library, out var library) || library == null) return;
                    var served = All.Where(type => hideout.AreaDatas.Any(d => d.Template.Type == type)).ToList();
                    var rooms = Pick(served);
                    Keep(rooms);
                    ShapeOf.Clear();
                    PartOf.Clear();
                    var roomless = new List<EAreaType>();
                    foreach (var type in served)
                    {
                        if (areas.ContainsKey(type) && areas[type] != null) continue;
                        bool has = rooms.TryGetValue(type, out var room);
                        if (has) ShapeOf[type] = room;
                        // Without a room of its own, an area waits for one: locked, out of sight and off the overview, until
                        // you've built an empty extension room (it goes in as soon as one is: SiegeAreas.Live). Only without
                        // Hideout Extensions at all, with no rooms to be had, does Surveillance stand in the Library's spot
                        // instead, so its cameras and shutters can still be built.
                        bool locked = !has && (type == Barracks || SiegeRooms.Api() != null);
                        if (locked) roomless.Add(type);
                        var part = Place(library, hideout.AreaDatas.First(d => d.Template.Type == type).Template, type, has ? room : null, locked);
                        if (part == null) continue;
                        areas[type] = part;
                        PartOf[type] = part;
                    }
                    Explain(roomless);
                    ExtensionsLookAgain();
                    // Their status was worked out before they were known to have no room ("Ready to construct" in the bar): again now,
                    // and LockedStatusPatch makes it locked.
                    foreach (var type in roomless)
                    {
                        var d = hideout.AreaDatas.FirstOrDefault(x => x.Template.Type == type);
                        if (d == null) continue;
                        try { d.DecideStatus(d.CurrentLevel); }
                        catch (Exception e) { Plugin.Log.LogWarning($"[areas] Couldn't show {(int)type} as locked: {e.Message}"); }
                    }
                    // Furniture's the areas' own now: any put in as Hideout Interiors decorations before go.
                    SiegeFurnish.Unseed();
                }
                catch (Exception e) { Plugin.Log.LogError("[areas] Couldn't put the siege's areas in the hideout: " + e); }
            }
        }

        /// <summary>The room each of ours was given here (where it stands until it's moved).</summary>
        internal static readonly Dictionary<EAreaType, SiegeRooms.Shape> ShapeOf = new Dictionary<EAreaType, SiegeRooms.Shape>();

        /// <summary>Each of ours as a thing in the scene: what Hideout Extensions moves, and what its furniture belongs to.</summary>
        internal static readonly Dictionary<EAreaType, HideoutArea> PartOf = new Dictionary<EAreaType, HideoutArea>();

        // ---- the room each one keeps ----------------------------------------------------------------------------------

        // An area keeps the room it was first given (kept per profile), as long as that room's still there and empty:
        // Hideout Extensions keeps where you've moved an area as how far from where it first stood, so where it first
        // stands mustn't change from one visit to the next.
        private static string KeptFile()
        {
            string id = null;
            try { if (TarkovApplication.Exist(out TarkovApplication app)) id = app.Session?.Profile?.Id; }
            catch (Exception) { }
            // In the shared hideout, the rooms are the shared ones.
            return string.IsNullOrEmpty(id) ? null : System.IO.Path.Combine(BepInEx.Paths.ConfigPath, $"jrs.hideoutsiege.rooms.{SharedLayouts.FileId(id)}.json");
        }

        private static Dictionary<string, string> Kept()
        {
            try
            {
                string file = KeptFile();
                if (file != null && System.IO.File.Exists(file))
                    return Json.Read<Dictionary<string, string>>(System.IO.File.ReadAllText(file)) ?? new Dictionary<string, string>();
            }
            catch (Exception e) { Plugin.Log.LogWarning("[areas] Couldn't read which rooms the areas had: " + e.Message); }
            return new Dictionary<string, string>();
        }

        private static void Keep(Dictionary<EAreaType, SiegeRooms.Shape> rooms)
        {
            try
            {
                string file = KeptFile();
                if (file == null) return;
                var kept = Kept();
                foreach (var pair in rooms) kept[((int)pair.Key).ToString()] = pair.Value.Id ?? pair.Value.Name;
                System.IO.File.WriteAllText(file, Json.Write(kept, true));
            }
            catch (Exception e) { Plugin.Log.LogWarning("[areas] Couldn't keep which rooms the areas have: " + e.Message); }
        }

        /// <summary>
        /// Which empty room each of these areas goes in: the one it had before, if it's still empty; otherwise the largest
        /// left to the first. The hideout and the siege's copy of it both choose this way, so an
        /// area is in the same room in both.
        /// </summary>
        internal static Dictionary<EAreaType, SiegeRooms.Shape> Pick(IEnumerable<EAreaType> areas, bool oursIn = false)
        {
            var rooms = EmptyRooms(oursIn);
            var empty = rooms.Select(r => r.Name).ToList();
            var picked = new Dictionary<EAreaType, SiegeRooms.Shape>();
            var wanted = areas.ToList();
            var kept = Kept();
            foreach (var type in wanted)
            {
                if (!kept.TryGetValue(((int)type).ToString(), out string had)) continue;
                var same = rooms.FirstOrDefault(r => (r.Id ?? r.Name) == had);
                // In the siege's copy (and in a siege): the room the hideout gave it, whether it looks empty here or not. The copy's
                // areas aren't where Hideout Extensions has moved them yet (it moves them after this), so a room another area had
                // been moved out of looked taken, and the area went somewhere else (the Barracks in another room in the invasion).
                if (same == null && (forCopy || SiegeLauncher.InSiege))
                    same = SiegeRooms.Shapes().FirstOrDefault(r => (r.Id ?? r.Name) == had && Fits(r) && !picked.Values.Contains(r));
                if (same != null) { picked[type] = same; rooms.Remove(same); }
            }
            foreach (var type in wanted)
            {
                if (picked.ContainsKey(type) || rooms.Count == 0) continue;
                picked[type] = rooms[0];
                rooms.RemoveAt(0);
            }
            Plugin.Log.LogInfo($"[areas] Rooms for {string.Join(", ", wanted.Select(t => (int)t))} ({(forCopy ? "the siege's copy" : SiegeLauncher.InSiege ? "a siege" : "the hideout")}, "
                + $"from {System.IO.Path.GetFileName(KeptFile() ?? "no file")}): kept {string.Join(", ", kept.Select(k => k.Key + "=" + RoomName(k.Value)))}; "
                + $"empty here {string.Join(", ", empty)}; given {string.Join(", ", picked.Select(p => (int)p.Key + " the " + p.Value.Name))}.");
            return picked;
        }

        private static string RoomName(string id) => SiegeRooms.Shapes().FirstOrDefault(r => (r.Id ?? r.Name) == id)?.Name ?? id + " (not built here)";

        /// <summary>The room an area of ours is in, here: in the hideout, the one it was given; in a siege, chosen the same way.</summary>
        internal static SiegeRooms.Shape ShapeHere(EAreaType type)
        {
            if (ShapeOf.TryGetValue(type, out var known) && known?.Root != null) return known;
            var levels = HideoutCopy.Levels();
            var served = All.Where(t => levels == null || levels.Count == 0 || levels.ContainsKey(t)).ToList();
            var picked = Pick(served);
            foreach (var p in picked) ShapeOf[p.Key] = p.Value;
            return picked.TryGetValue(type, out var room) ? room : null;
        }

        /// <summary>The same, as its root (on the floor at a corner) and its size.</summary>
        internal static (Transform Root, Vector3 Size)? Room(EAreaType type)
        {
            var shape = ShapeHere(type);
            return shape != null ? (shape.Root, shape.Size) : ((Transform, Vector3)?)null;
        }

        /// <summary>
        /// Your built extension rooms with none of the hideout's areas in them, largest first. An area counts where Hideout Extensions
        /// has moved it, or will: as the hideout loads, the game's areas haven't been put where they were moved to yet, and a room one
        /// had been moved into looked empty (so one of ours went in with it).
        /// </summary>
        /// <summary>
        /// A room one of ours can go in: not the siege's tunnel, nor a range (somewhere you shoot isn't somewhere to build), nor a
        /// space the hideout's own model has that's only been lit (the annex corridor: a passage, not a room).
        /// </summary>
        internal static bool Fits(SiegeRooms.Shape room)
        {
            if (room == null || room.Style == "existing") return false;
            string name = room.Name;
            return name == null || (name.IndexOf("tunnel", StringComparison.OrdinalIgnoreCase) < 0 && name.IndexOf("range", StringComparison.OrdinalIgnoreCase) < 0);
        }

        private static List<SiegeRooms.Shape> EmptyRooms(bool oursIn = false)
        {
            var list = new List<SiegeRooms.Shape>();
            // The game's own areas, shown or not; ours only once they're in (as the hideout loads, they're put in after the rooms
            // are chosen). One of ours waiting for a room stands below the floor, in none.
            var taken = Object.FindObjectsOfType<HideoutArea>(true).Where(a => a != null && (oursIn || !a.name.StartsWith("Hideout Siege area")))
                .Select(a => (Name: a.name, At: StandsAt(a))).ToList();
            var full = new List<string>();
            foreach (var room in SiegeRooms.Shapes())
            {
                if (!Fits(room)) continue;
                var rect = Rect.MinMaxRect(room.Min.x, room.Min.y, room.Max.x, room.Max.y);
                var by = taken.FirstOrDefault(p => rect.Contains(new Vector2(p.At.x, p.At.z)));
                if (by.Name != null) { full.Add($"{room.Name} ({by.Name} at {by.At:F1})"); continue; }
                list.Add(room);
            }
            if (full.Count > 0) SiegeTrace.Note("areas", "Rooms with an area in them: " + string.Join(", ", full) + ".");
            // Largest first; rooms the same size in the order of their names, so it comes out the same every time.
            return list.OrderByDescending(r => r.Area).ThenBy(r => r.Name ?? "", StringComparer.Ordinal).ToList();
        }

        // ---- in a siege ---------------------------------------------------------------------------------------------

        private static readonly List<GameObject> desks = new List<GameObject>();

        /// <summary>
        /// In a siege: the Surveillance room's desk is a console, the same as the Security station's: the cameras, every
        /// shutter up or down, and the battery. At its monitors where the room's furnished (SiegeFurnish), or a plain panel
        /// against its back wall without Hideout Interiors.
        /// </summary>
        /// <summary>The monitors have places of their own to use them: the desk's in front of them would be in the way.</summary>
        internal static void ScreensAreConsoles()
        {
            if (desks.Count == 0) return;
            foreach (var d in desks) if (d != null) Object.Destroy(d);
            desks.Clear();
        }

        internal static void Desks()
        {
            foreach (var d in desks) if (d != null) Object.Destroy(d);
            desks.Clear();
            try
            {
                var levels = HideoutCopy.Levels();
                if (levels == null || !levels.TryGetValue(Surveillance, out int level) || level < 1) return;
                var room = ShapeHere(Surveillance);
                if (room == null) return;
                // Its monitors are each the console (SiegeMonitors), each with which camera it shows: no desk in front of them.
                if (SiegeMonitors.HasDeskMonitors()) { Plugin.Log.LogInfo("[areas] The Surveillance room's monitors are its console."); return; }
                var (at, facing) = SiegeFurnish.Console(Surveillance, room);
                var holder = new GameObject("Hideout Siege console: " + Name(Surveillance));
                if (!SiegeDecor.Installed)
                {
                    // Nothing furnishes the room: a plain panel to use instead.
                    Object.Destroy(holder);
                    holder = SiegeRooms.Block(new Vector3(1.2f, 1.4f, .4f), new Color(.14f, .15f, .15f));
                    holder.name = "Hideout Siege console: " + Name(Surveillance);
                }
                holder.transform.SetPositionAndRotation(new Vector3(at.x, room.Floor, at.z), Quaternion.LookRotation(facing));
                var zone = new GameObject("Hideout Siege room desk") { layer = LayerMask.NameToLayer("Interactive") };
                zone.transform.SetParent(holder.transform, false);
                zone.transform.localPosition = new Vector3(0f, 1.1f, .45f);
                var box = zone.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = new Vector3(2.3f, .9f, .9f);
                zone.AddComponent<SiegeRoomDesk>().Room = SiegeRooms.Surveillance;
                desks.Add(holder);
                Plugin.Log.LogInfo($"[areas] The Surveillance room's console is at {at:F1}.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[areas] Couldn't put the console in the Surveillance room: " + e.Message); }
        }

        /// <summary>
        /// Hideout Extensions finds the hideout's areas once a visit, to move them (right-click on the overview): ours, put in
        /// as the hideout loads or once a room's free for them, could be missing from that, so right-click on theirs did
        /// nothing. It's told to look again.
        /// </summary>
        internal static void ExtensionsLookAgain()
        {
            try
            {
                var mover = ModTypes.Find("HideoutExtensions", "HideoutExtensions.AreaMover");
                AccessTools.Field(mover, "areaList")?.SetValue(null, null);
            }
            catch (Exception e) { Plugin.Log.LogWarning("[areas] Couldn't have Hideout Extensions look for the areas again: " + e.Message); }
        }

        // ---- the siege's copy of the hideout ------------------------------------------------------------------------

        private static bool copyPatched;

        /// <summary>
        /// Once, a moment after the game's started (Hideout Extensions loads after this mod): in the siege's copy of the
        /// hideout, ours are put in just before Hideout Extensions puts the areas you've moved where you put them, so ours
        /// go there too, and Hideout Interiors then puts their furniture on them.
        /// </summary>
        internal static void PatchLater()
        {
            if (copyPatched || Time.frameCount < 30) return;
            copyPatched = true;
            var mover = ModTypes.Find("HideoutExtensions", "HideoutExtensions.AreaMover");
            var target = mover?.GetMethod("PlaceRaidCopy", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            if (target == null) return;
            try
            {
                new BeforeRaidMovesPatch(target).Enable();
                Plugin.Log.LogInfo("[compat] Hideout Extensions: the siege's areas go into the siege's copy of the hideout, and move as you've moved them.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[compat] Couldn't hook Hideout Extensions' moved areas: " + e.Message); }
        }

        private static void BeforeRaidMoves()
        {
            try { PlaceInCopy(); }
            catch (Exception e) { Plugin.Log.LogWarning("[areas] Couldn't put the siege's areas in the siege's copy of the hideout: " + e); }
        }

        private sealed class BeforeRaidMovesPatch : TargetedPatch
        {
            internal BeforeRaidMovesPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static void Prefix() => BeforeRaidMoves();
        }

        /// <summary>
        /// In the siege's copy of the hideout, with Hideout Extensions' rooms in: ours as in the hideout, each in the same
        /// room (only to stand there and carry their furniture: nothing of the hideout's own area code runs in a siege).
        /// </summary>
        internal static void PlaceInCopy()
        {
            var all = Object.FindObjectsOfType<HideoutArea>(true).Where(a => a != null).ToList();
            if (all.Any(a => a.name.StartsWith("Hideout Siege area"))) return;
            PartOf.Clear();
            ShapeOf.Clear();
            var library = all.FirstOrDefault(a => a.AreaTemplate != null && a.AreaTemplate.Type == EAreaType.Library);
            var security = all.FirstOrDefault(a => a.AreaTemplate != null && a.AreaTemplate.Type == EAreaType.Security)?.AreaTemplate;
            var levels = HideoutCopy.Levels();
            if (library == null || security == null || levels == null) return;
            var served = All.Where(levels.ContainsKey).ToList();
            Dictionary<EAreaType, SiegeRooms.Shape> rooms;
            forCopy = true;
            try { rooms = Pick(served); }
            finally { forCopy = false; }
            foreach (var type in served)
            {
                if (!rooms.TryGetValue(type, out var room)) continue;
                var part = Place(library, Make(security, type, type == Surveillance ? 5 : 2), type, room);
                if (part == null) continue;
                ShapeOf[type] = room;
                PartOf[type] = part;
                part.enabled = false;
                // The level it's built to showing (its things are hidden: only so what's put on it, its furniture, shows).
                levels.TryGetValue(type, out int level);
                var shown = part._areaLevels ?? Array.Empty<HideoutAreaLevel>();
                for (int i = 0; i < shown.Length; i++)
                    if (shown[i] != null) shown[i].gameObject.SetActive(i == Mathf.Clamp(level, 0, shown.Length - 1));
            }
            Plugin.Log.LogInfo($"[areas] {PartOf.Count} of the siege's areas in the siege's copy of the hideout.");
        }

        // ---- telling you when an area has no room -------------------------------------------------------------------

        private static string pending;
        private static readonly HashSet<string> told = new HashSet<string>();

        internal static string Name(EAreaType type) => Loc.T(type == Surveillance ? "areas.surveillance" : "areas.barracks");

        private static string Names(IList<EAreaType> types)
        {
            var names = types.Select(Name).ToList();
            if (names.Count == 1) return names[0];
            return Loc.T("areas.and", string.Join(", ", names.Take(names.Count - 1)), names[names.Count - 1]);
        }

        /// <summary>Areas of ours that wait for an empty room: locked, out of sight, off the overview, and their descriptions say why.</summary>
        internal static readonly HashSet<EAreaType> Roomless = new HashSet<EAreaType>();

        // An area's level descriptions, for one with no room of its own: what it needs comes first; Surveillance's, what sieges
        // have broken. (The game can't do without a scene part for an area it's served, as only the part sets it up: so one with
        // no room keeps the Library's spot rather than being left out.) Put into the game's words themselves, as most places
        // that show them have their own copy of the lookup.
        private static readonly Dictionary<string, string> wordsWere = new Dictionary<string, string>();
        private static string wordsSaid;
        private static float nextWords;

        private static void Describe()
        {
            if (Time.unscaledTime < nextWords) return;
            nextWords = Time.unscaledTime + .5f;
            var manager = LocalizationManager.Instance;
            string culture = manager?.Culture;
            if (culture == null || manager._locales == null || !manager._locales.TryGetValue(culture, out var locale) || locale == null) return;
            string said = culture + "|" + SiegeRepairs.Broken + "|" + string.Join(",", Roomless);
            if (said == wordsSaid) return;
            wordsSaid = said;
            var types = new HashSet<int>(Roomless.Select(t => (int)t)) { (int)Surveillance };
            foreach (var key in wordsWere.Keys.ToList())
                if (key.StartsWith(culture + "|", StringComparison.Ordinal)) types.Add(int.Parse(key.Split('_')[2]));
            foreach (int type in types)
                for (int stage = 0; stage <= 10; stage++)
                {
                    string id = "hideout_area_" + type + "_stage_" + stage + "_description", key = culture + "|" + id;
                    if (!wordsWere.TryGetValue(key, out string was))
                    {
                        if (!locale.ContainsKey(id)) continue;
                        wordsWere[key] = was = locale[id];
                    }
                    string now = was;
                    if (type == (int)Surveillance && SiegeRepairs.Broken.Length > 0) now = now + "\n\n" + SiegeRepairs.Broken;
                    if (Roomless.Contains((EAreaType)type)) now = Loc.T(SiegeRooms.Api() == null ? "areas.noRoomExtensions" : "areas.noRoom") + "\n\n" + now;
                    locale[id] = now;
                }
        }

        // Works out what to say about areas with no room of their own, to say once you're in the hideout.
        private static void Explain(List<EAreaType> roomless)
        {
            pending = null;
            Roomless.Clear();
            foreach (var type in roomless) Roomless.Add(type);
            if (roomless.Count == 0) return;
            string text = SiegeRooms.Api() == null ? Loc.T("areas.needExtensions", Names(roomless))
                : roomless.Count == 1 ? Loc.T("areas.needRoom", Names(roomless))
                : Loc.T("areas.needRooms", Names(roomless), roomless.Count);
            Plugin.Log.LogInfo("[areas] " + text);
            pending = text;
        }

        /// <summary>Every frame: the rooms looked at again if something's changed, and a message waiting to be said, said once you're in the hideout (each one once a game).</summary>
        internal static void Update()
        {
            LiveTick();
            try { Describe(); }
            catch (Exception e) { nextWords = Time.unscaledTime + 30f; Plugin.Log.LogWarning("[areas] The areas' descriptions: " + e.Message); }
            if (pending == null) return;
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (!Interop.IsHideout(world) || world.MainPlayer == null) return;
            string text = pending;
            pending = null;
            if (!told.Add(text)) return;
            try { EFT.Communications.NotificationManager.DisplayMessageNotification(text); }
            catch (Exception e) { Plugin.Log.LogWarning("[areas] Couldn't show the message about rooms: " + e.Message); }
        }

        private static HideoutArea Place(HideoutArea library, AreaTemplate template, EAreaType type, SiegeRooms.Shape room, bool locked = false)
        {
            var copy = Object.Instantiate(library.gameObject, library.transform.parent);
            // The game's areas are the hideout scene's own roots: made like that, a copy would go into whatever scene is
            // active, and nothing that looks for the hideout's areas in its scene (Hideout Extensions moving them, Hideout
            // Interiors) would find it.
            if (copy.transform.parent == null && copy.scene != library.gameObject.scene)
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(copy, library.gameObject.scene);
            copy.name = "Hideout Siege area " + (int)type;
            var area = copy.GetComponent<HideoutArea>();
            area._areaTemplate = template;
            // Nothing of the Library's: its levels' things are taken away, and there's a level for each of ours.
            var levels = (area._areaLevels ?? Array.Empty<HideoutAreaLevel>()).Where(l => l != null).ToList();
            // (Hidden, not taken away: a level keeps its sounds, and setting the area up wants them.)
            foreach (var level in levels)
            {
                foreach (var r in level.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
                foreach (var c in level.GetComponentsInChildren<Collider>(true)) c.enabled = false;
                foreach (var l in level.GetComponentsInChildren<Light>(true)) l.enabled = false;
            }
            if (levels.Count > 0)
            {
                while (levels.Count < template.Stages.Count)
                {
                    var more = Object.Instantiate(levels[levels.Count - 1].gameObject, levels[levels.Count - 1].transform.parent);
                    more.name = "level" + levels.Count;
                    levels.Add(more.GetComponent<HideoutAreaLevel>());
                }
                area._areaLevels = levels.Take(template.Stages.Count).ToArray();
            }
            // Against the back wall of the room (the one across from its way in), facing into it, as the game's own areas
            // stand: its furniture's built on it, so it all moves together (Hideout Extensions moves it like any area).
            Vector3 where;
            Quaternion facing;
            if (room != null) (where, facing) = SiegeFurnish.Pose(type, room);
            // One locked for want of a room: kept far out of sight (the game still needs a part for it), not in a doorway.
            else if (locked) { where = library.transform.position + Vector3.down * 300f; facing = library.transform.rotation; }
            else { where = library.transform.position; facing = library.transform.rotation; }
            copy.transform.SetPositionAndRotation(where, facing);
            // Its furniture only in a room of its own: in the Library's spot it stood in the doorway.
            int things = room != null ? SiegeFurnish.Build(type, area) : 0;
            // Its icon over it, its click zone on it, and its camera looking at it from the room.
            if (area._areaIconPoint != null && library._areaIconPoint != null)
                area._areaIconPoint.position = where + Vector3.up * (library._areaIconPoint.position.y - library.transform.position.y);
            if (area._areaCamera != null)
            {
                area._areaCamera.LookAt = null;
                area._areaCamera.Follow = null;
                Vector3 from = copy.transform.TransformPoint(new Vector3(-1.2f, 2.1f, -3.6f));
                area._areaCamera.transform.SetPositionAndRotation(from, Quaternion.LookRotation(where + Vector3.up * .6f - from));
            }
            if (area._trigger != null) area._trigger.transform.position = where + Vector3.up * 1f;
            // Locked and out of sight: picked in the bottom bar, the camera shows the Library's view rather than the dark below the floor.
            if (room == null && locked && area._areaCamera != null && library._areaCamera != null)
                area._areaCamera.transform.SetPositionAndRotation(library._areaCamera.transform.position, library._areaCamera.transform.rotation);
            Plugin.Log.LogInfo($"[areas] {(int)type} goes in {(room != null ? "the " + room.Name : locked ? "no room of its own (none free): locked and out of sight until there's one" : "the Library's spot (no Hideout Extensions, so no rooms)")}, at {where:F1}, with {things} things.");
            return area;
        }
    
        // ---- an area locked until it has a room -----------------------------------------------------------------------

        /// <summary>Whether this area's locked for want of a room.</summary>
        internal static bool Locked(EAreaType type) => Roomless.Contains(type);

        // However the game works its status out, a locked one shows locked.
        internal sealed class LockedStatusPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(AreaData), nameof(AreaData.DecideStatus));

            [PatchPostfix]
            private static void Postfix(AreaData __instance)
            {
                if (__instance?.Template == null || !Locked(__instance.Template.Type)) return;
                __instance.Status = __instance.CurrentLevel < 1 ? EAreaStatus.LockedToConstruct : EAreaStatus.LockedToUpgrade;
            }
        }

        // Nor is its icon on the overview: the game shows one as soon as the next level's other areas are built (Surveillance's
        // at Security 1), and pins it to the edge of the screen when it's out of sight.
        internal sealed class LockedIconPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(AreaWorldPanel), nameof(AreaWorldPanel.SetInfo));


            [PatchPostfix]
            private static void Postfix(AreaWorldPanel __instance)
            {
                if (__instance?.Data?.Template == null || !Locked(__instance.Data.Template.Type)) return;
                __instance._isActive = false;
                __instance._targetIconAlpha = 0f;
                __instance._currentIconAlpha = 0f;
                if (__instance._panelCanvasGroup == null) return;
                __instance._panelCanvasGroup.interactable = false;
                __instance._panelCanvasGroup.blocksRaycasts = false;
                __instance._panelCanvasGroup.alpha = 0f;
            }
        }

        // Nor can it be built or upgraded: it says why instead.
        internal sealed class LockedUpgradePatch : ModulePatch
        {
            // For calls of our own: the button has its own copy (below).
#pragma warning disable SPT0001
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(AreaData), nameof(AreaData.UpgradeAction));
#pragma warning restore SPT0001

            [PatchPrefix]
            [HarmonyPriority(Priority.First)]
            private static bool Prefix(AreaData __instance, ref Il2CppSystem.Threading.Tasks.Task __result)
            {
                if (!Refused(__instance)) return true;
                __result = Il2CppSystem.Threading.Tasks.Task.CompletedTask;
                return false;
            }

            internal static bool Refused(AreaData area)
            {
                if (area?.Template == null || !Locked(area.Template.Type)) return false;
                try { EFT.Communications.NotificationManager.DisplayWarningNotification(Loc.T(SiegeRooms.Api() == null ? "areas.needExtensions" : "areas.needRoom", Name(area.Template.Type))); }
                catch (Exception) { }
                Plugin.Log.LogInfo($"[areas] {(int)area.Template.Type} is locked until it has a room: not built.");
                return true;
            }
        }

        // The hideout screen's build button has its own copy of UpgradeAction.
        internal sealed class LockedUpgradeButtonPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(HideoutScreenOverlay), nameof(HideoutScreenOverlay.ActionButtonClickedHandler));

            [PatchPrefix]
            [HarmonyPriority(Priority.First)]
            private static bool Prefix(AreaData areaData) => !Upgrades(areaData) || !LockedUpgradePatch.Refused(areaData);
        }

        /// <summary>The build button pressed on a station that's ready for it: it upgrades.</summary>
        internal static bool Upgrades(AreaData area) => area != null && area.Status is EAreaStatus.ReadyToConstruct or EAreaStatus.ReadyToInstallConstruct
            or EAreaStatus.ReadyToUpgrade or EAreaStatus.ReadyToInstallUpgrade;
}
}
