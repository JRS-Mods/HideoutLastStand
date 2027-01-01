using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EFT;
using EFT.Hideout;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HideoutSiege
{
    /// <summary>
    /// The siege's areas furnished like the game's own: each is a small area of furniture (the Barracks two bunks, lockers
    /// and a table between them; Surveillance two desks of monitors, a server rack and the shutter panels), standing
    /// against the back wall of whatever room it's given, facing into it. The furniture is the area's own, copies of the
    /// hideout's things built onto it, so it all moves together when the area's moved (Hideout Extensions), in the
    /// hideout and in the siege.
    ///
    /// The layouts (rooms\layouts.json) are in the area's own terms: x across (to the right as you face it), z from its
    /// middle towards the wall behind it. The props (rooms\props.json, made by tools\rooms\props.py from the game's files)
    /// say which of the hideout's things each is, how it stands upright, its size and which way it faces.
    /// </summary>
    internal static class SiegeFurnish
    {
        private sealed class Prop
        {
            public string Key, Front;
            public float[] Turn, Size, Middle;
            public float Bottom;
        }

        private sealed class Piece
        {
            [JsonPropertyName("p")] public string Prop;
            [JsonPropertyName("x")] public float X;
            [JsonPropertyName("z")] public float Z;
            [JsonPropertyName("y")] public float Y;
            [JsonPropertyName("face")] public string Face = "front";
            [JsonPropertyName("console")] public bool Console;
            [JsonPropertyName("spot")] public bool Spot;
        }

        private sealed class Layout
        {
            // How deep it is, front to back: it stands that far out from the wall behind it.
            [JsonPropertyName("depth")] public float Depth = 3f;
            [JsonPropertyName("pieces")] public List<Piece> Pieces = new List<Piece>();
        }

        private static Dictionary<string, Prop> props;
        private static Dictionary<string, Layout> layouts;

        private static bool Load()
        {
            if (props != null && layouts != null) return true;
            try
            {
                string folder = Path.Combine(Plugin.Folder, "rooms");
                props = Json.Read<Dictionary<string, Prop>>(File.ReadAllText(Path.Combine(folder, "props.json")));
                layouts = Json.Read<Dictionary<string, JsonNode>>(File.ReadAllText(Path.Combine(folder, "layouts.json")))
                    .Where(p => p.Value is JsonObject).ToDictionary(p => p.Key, p => p.Value.Deserialize<Layout>(Json.Options));
                return true;
            }
            catch (Exception e)
            {
                props = null; layouts = null;
                Plugin.Log.LogWarning("[areas] Couldn't read the areas' layouts, so they have no furniture: " + e.Message);
                return false;
            }
        }

        private static Layout LayoutOf(EAreaType type) =>
            Load() && layouts.TryGetValue(type == SiegeAreas.Barracks ? "barracks" : "surveillance", out var layout) ? layout : null;

        // Which way, in the area's own terms, a piece faces: front is out into the room (-z).
        private static Vector3 Facing(string face) => face == "back" ? Vector3.forward : face == "left" ? Vector3.left : face == "right" ? Vector3.right : Vector3.back;

        private static Vector3 Dir(string front) => front == "+x" ? Vector3.right : front == "-x" ? Vector3.left : front == "-z" ? Vector3.back : Vector3.forward;

        // ---- where it stands in a room ------------------------------------------------------------------------------

        /// <summary>
        /// Where an area stands in a room: against the middle of the back wall (the one across from its way in) of the part
        /// of the room by its way in (a wall on pillars splits some rooms), facing into the room. Never in front of a doorway:
        /// a room with another way in on that wall (or near it, on a side wall) has it slid along the wall clear of it, or
        /// against a side wall if there's no room for it there.
        /// </summary>
        internal static (Vector3 At, Quaternion Turn) Pose(EAreaType type, SiegeRooms.Shape room)
        {
            Vector2 door = room.Doors.Count > 0 ? room.Doors[0] : new Vector2(room.Min.x, (room.Min.y + room.Max.y) / 2f);
            var walls = new[]
            {
                (Distance: Mathf.Abs(door.x - room.Min.x), Back: Vector2.right),
                (Distance: Mathf.Abs(door.x - room.Max.x), Back: Vector2.left),
                (Distance: Mathf.Abs(door.y - room.Min.y), Back: Vector2.up),
                (Distance: Mathf.Abs(door.y - room.Max.y), Back: Vector2.down),
            };
            Vector2 back = walls.OrderBy(w => w.Distance).First().Back;
            // The part of the room its way in is in, between the pillar walls either side of it.
            float x0 = room.Min.x, x1 = room.Max.x, z0 = room.Min.y, z1 = room.Max.y;
            foreach (var (from, to) in room.Pillars)
            {
                if (Mathf.Abs(from.x - to.x) < .05f && from.x > x0 + .5f && from.x < x1 - .5f) { if (door.x < from.x) x1 = from.x - .08f; else x0 = from.x + .08f; }
                else if (Mathf.Abs(from.y - to.y) < .05f && from.y > z0 + .5f && from.y < z1 - .5f) { if (door.y < from.y) z1 = from.y - .08f; else z0 = from.y + .08f; }
            }
            Vector2 centre = new Vector2((x0 + x1) / 2f, (z0 + z1) / 2f);
            float stand = (LayoutOf(type)?.Depth ?? 3f) / 2f + .12f;
            float half = HalfWidth(type);
            // The wall across from the way in first, then the sides, the way in's own wall last.
            foreach (var wall in walls.OrderBy(w => w.Distance))
                if (ClearOfDoors(room, wall.Back, x0, x1, z0, z1, stand, half, out Vector2 clear))
                    return (new Vector3(clear.x, room.Floor, clear.y), Quaternion.LookRotation(new Vector3(wall.Back.x, 0f, wall.Back.y)));
            // Nowhere clear (a small room with doors all round): the middle of the back wall, as before.
            float depth = Mathf.Abs(back.x) > .5f ? x1 - x0 : z1 - z0;
            Vector2 at = centre + back * (depth / 2f - stand);
            return (new Vector3(at.x, room.Floor, at.y), Quaternion.LookRotation(new Vector3(back.x, 0f, back.y)));
        }

        // How far its furniture reaches either side of its middle, along the wall it stands against.
        private static float HalfWidth(EAreaType type)
        {
            var layout = LayoutOf(type);
            if (layout == null || layout.Pieces.Count == 0) return 1.2f;
            return layout.Pieces.Max(p => Mathf.Abs(p.X)) + .5f;
        }

        // A doorway's own width either side of its middle, and a step's room in front of it.
        private const float DoorHalf = .75f, InFrontOfDoor = .6f;

        /// <summary>
        /// Where against the wall <paramref name="back"/> points to (in the part x0..x1, z0..z1) it stands with no doorway behind
        /// it or beside it within its depth: as near the wall's middle as that allows. False if it doesn't fit anywhere there.
        /// </summary>
        private static bool ClearOfDoors(SiegeRooms.Shape room, Vector2 back, float x0, float x1, float z0, float z1, float stand, float half, out Vector2 at)
        {
            at = default;
            // Along x (back points along z) or along z.
            bool alongX = Mathf.Abs(back.y) > .5f;
            float wall = back.x > .5f ? x1 : back.x < -.5f ? x0 : back.y > .5f ? z1 : z0;
            float lo = (alongX ? x0 : z0) + half, hi = (alongX ? x1 : z1) - half;
            float depth = alongX ? z1 - z0 : x1 - x0;
            if (hi < lo || depth < 2f * stand) return false;
            var blocked = new List<(float From, float To)>();
            foreach (var door in room.Doors)
            {
                float fromWall = Mathf.Abs((alongX ? door.y : door.x) - wall);
                if (fromWall > 2f * stand + InFrontOfDoor) continue;
                float along = alongX ? door.x : door.y;
                blocked.Add((along - DoorHalf - half, along + DoorHalf + half));
            }
            float mid = (lo + hi) / 2f;
            // The middle, or just past the end of a doorway's reach: whichever's free and nearest the middle.
            var tries = new List<float> { mid };
            foreach (var (from, to) in blocked) { tries.Add(from - .01f); tries.Add(to + .01f); }
            float best = float.NaN;
            foreach (float c in tries.OrderBy(c => Mathf.Abs(c - mid)))
            {
                if (c < lo || c > hi || blocked.Any(b => c > b.From && c < b.To)) continue;
                best = c;
                break;
            }
            if (float.IsNaN(best)) return false;
            float off = depth / 2f - stand;
            at = alongX ? new Vector2(best, (z0 + z1) / 2f) + back * off : new Vector2((x0 + x1) / 2f, best) + back * off;
            return true;
        }

        // ---- its furniture --------------------------------------------------------------------------------------------

        /// <summary>The area's furniture built onto it, as its own; how many things.</summary>
        internal static int Build(EAreaType type, HideoutArea area)
        {
            var layout = LayoutOf(type);
            if (layout == null || area == null) return 0;
            var holder = new GameObject("Hideout Siege furniture").transform;
            holder.SetParent(area.transform, false);
            // Its things at their own sizes, whatever the area's scale.
            Vector3 lossy = area.transform.lossyScale;
            holder.localScale = new Vector3(1f / Mathf.Max(.001f, lossy.x), 1f / Mathf.Max(.001f, lossy.y), 1f / Mathf.Max(.001f, lossy.z));
            int built = 0, missing = 0;
            foreach (var piece in layout.Pieces)
            {
                if (piece.Prop == null || !props.TryGetValue(piece.Prop, out var prop)) continue;
                var source = Resolve(area.gameObject.scene, prop.Key);
                if (source == null) { missing++; continue; }
                var copy = Copy(source, holder, piece.Y < .1f && prop.Size[1] > .1f);
                if (copy == null) { missing++; continue; }
                var yaw = Quaternion.LookRotation(Facing(piece.Face)) * Quaternion.Inverse(Quaternion.LookRotation(Dir(prop.Front)));
                var turn = yaw * new Quaternion(prop.Turn[0], prop.Turn[1], prop.Turn[2], prop.Turn[3]);
                Vector3 at = new Vector3(piece.X, 0f, piece.Z) - yaw * new Vector3(prop.Middle[0], 0f, prop.Middle[1]);
                at.y = piece.Y - prop.Bottom;
                copy.localPosition = at;
                copy.localRotation = turn;
                built++;
            }
            if (missing > 0) Plugin.Log.LogInfo($"[areas] {missing} of area {(int)type}'s things couldn't be found in the hideout to copy.");
            return built;
        }

        // The hideout's areas by their type's number: the scene's roots are named for it ("13_library" is the Library).
        private static readonly string[] Types =
        {
            "Vents", "Security", "WaterCloset", "Stash", "Generator", "Heating", "WaterCollector", "MedStation", "Kitchen",
            "RestSpace", "Workbench", "IntelligenceCenter", "ShootingRange", "Library", "ScavCase", "Illumination", "PlaceOfFame",
            "AirFilteringUnit", "SolarPower", "BoozeGenerator", "BitcoinFarm", "ChristmasIllumination", "EmergencyWall", "Gym",
            "WeaponStand", "WeaponStandSecondary", "EquipmentPresetsStand", "CircleOfCultists",
        };

        // One of the hideout's things by the name Hideout Interiors gives it: its area, then its path under the area's root
        // ("name#2" is the third of that name).
        private static Transform Resolve(UnityEngine.SceneManagement.Scene scene, string key)
        {
            var parts = key.Split('/');
            int number = Array.IndexOf(Types, parts[0]);
            if (number < 0 || !scene.IsValid()) return null;
            string prefix = number.ToString("00") + "_";
            var t = scene.GetRootGameObjects().FirstOrDefault(r => r.name.StartsWith(prefix) && r.GetComponent<HideoutArea>() != null)?.transform;
            for (int i = 1; t != null && i < parts.Length; i++)
            {
                string name = parts[i];
                int index = 0, hash = name.LastIndexOf('#');
                if (hash > 0 && int.TryParse(name.Substring(hash + 1), out int n)) { index = n; name = name.Substring(0, hash); }
                Transform next = null;
                for (int c = 0; c < t.childCount && next == null; c++)
                    if (t.GetChild(c).name == name && index-- == 0) next = t.GetChild(c);
                t = next;
            }
            return t;
        }

        private static readonly string[] DropParts = { "BALLISTIC", "COLLIDER", "Collider", "collider", "colider", "Colider", "Ballistic", "ballistic", "bal_", "lootable", "SpawnPoint" };

        // A copy that's only its look: none of the game's scripts or colliders, made where nothing of it can wake. Something
        // standing on the floor gets one box round it to stand against (on the layer the hideout's own walls are).
        internal static Transform Copy(Transform source, Transform parent, bool solid)
        {
            var asleep = new GameObject("Hideout Siege copying");
            asleep.SetActive(false);
            GameObject copy;
            try { copy = Object.Instantiate(source.gameObject, asleep.transform); }
            catch (Exception e) { Plugin.Log.LogWarning($"[areas] Couldn't copy {source.name}: {e.Message}"); Object.Destroy(asleep); return null; }
            copy.name = source.name;
            foreach (var t in copy.GetComponentsInChildren<Transform>(true).ToArray())
                if (t != null && t != copy.transform && DropParts.Any(p => t.name.IndexOf(p, StringComparison.Ordinal) >= 0)) Object.DestroyImmediate(t.gameObject);
            for (int pass = 0; pass < 3; pass++)
                foreach (var c in copy.GetComponentsInChildren<Component>(true))
                {
                    if (c == null || c is Transform || c is MeshFilter || c is MeshRenderer || c is SkinnedMeshRenderer || c is LODGroup) continue;
                    if (pass == 0 && !(c is MonoBehaviour)) continue;
                    try { Object.DestroyImmediate(c); } catch (Exception) { }
                }
            copy.transform.SetParent(parent, false);
            copy.transform.localScale = source.lossyScale;
            copy.SetActive(true);
            foreach (var r in copy.GetComponentsInChildren<MeshRenderer>(true)) { r.enabled = true; r.forceRenderingOff = false; }
            foreach (var g in copy.GetComponentsInChildren<LODGroup>(true)) g.enabled = true;
            Object.Destroy(asleep);
            if (solid)
            {
                var renderers = copy.GetComponentsInChildren<Renderer>(true);
                if (renderers.Length > 0)
                {
                    // A box round what it looks like, in its own space.
                    var bounds = Local(copy.transform, renderers[0]);
                    foreach (var r in renderers.Skip(1)) bounds.Encapsulate(Local(copy.transform, r));
                    var box = copy.AddComponent<BoxCollider>();
                    box.center = bounds.center;
                    box.size = Vector3.Max(bounds.size, Vector3.one * .05f);
                    copy.layer = LayerMask.NameToLayer("LowPolyCollider");
                }
            }
            return copy.transform;
        }

        // A renderer's bounds in the copy's own space.
        private static Bounds Local(Transform root, Renderer r)
        {
            var b = r.localBounds;
            var result = new Bounds(root.InverseTransformPoint(r.transform.TransformPoint(b.center)), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                result.Encapsulate(root.InverseTransformPoint(r.transform.TransformPoint(corner)));
            }
            return result;
        }

        // ---- places on it ---------------------------------------------------------------------------------------------

        // The area's frame where it is now: its part if it's in the scene (moved or not), or where it would stand.
        private static (Vector3 At, Quaternion Turn)? Frame(EAreaType type, SiegeRooms.Shape room)
        {
            if (SiegeAreas.PartOf.TryGetValue(type, out var part) && part != null) return (part.transform.position, part.transform.rotation);
            return room != null ? Pose(type, room) : ((Vector3, Quaternion)?)null;
        }

        /// <summary>Where an area's console is (its layout's console mark) on the floor, and the way it faces out from it.</summary>
        internal static (Vector3 At, Vector3 Facing) Console(EAreaType type, SiegeRooms.Shape room)
        {
            var frame = Frame(type, room);
            if (frame == null) return (Vector3.zero, Vector3.forward);
            var (at, turn) = frame.Value;
            var mark = LayoutOf(type)?.Pieces.FirstOrDefault(p => p.Console);
            Vector3 local = mark != null ? new Vector3(mark.X, 0f, mark.Z) : new Vector3(0f, 0f, .9f);
            return (at + turn * local, turn * Vector3.back);
        }

        /// <summary>Where your teammates stand about at an area (its layout's spot marks), on the floor, and the way each faces.</summary>
        internal static List<(Vector3 At, Vector3 Facing)> Spots(EAreaType type, SiegeRooms.Shape room)
        {
            var spots = new List<(Vector3 At, Vector3 Facing)>();
            var frame = Frame(type, room);
            var layout = LayoutOf(type);
            if (frame == null || layout == null) return spots;
            var (at, turn) = frame.Value;
            foreach (var piece in layout.Pieces.Where(p => p.Spot))
                spots.Add((at + turn * new Vector3(piece.X, 0f, piece.Z), turn * Facing(piece.Face)));
            return spots;
        }

        // ---- the decorations an earlier build put in --------------------------------------------------------------------

        private const string Mine = "siege-";
        private static string unseeded;

        /// <summary>
        /// Once a profile: the furniture an earlier build put in as Hideout Interiors decorations ("siege-..." in its decor
        /// file) goes, as the areas have their own now; and from what Hideout Interiors has read and put in, if it has.
        /// </summary>
        internal static void Unseed()
        {
            try
            {
                string id = null;
                if (TarkovApplication.Exist(out TarkovApplication app)) id = app.Session?.Profile?.Id;
                if (string.IsNullOrEmpty(id) || id == unseeded) return;
                unseeded = id;
                string decorFile = Path.Combine(BepInEx.Paths.ConfigPath, $"jrs.hideoutinteriors.decor.{id}.json");
                string doneFile = Path.Combine(BepInEx.Paths.ConfigPath, $"jrs.hideoutsiege.furnished.{id}.json");
                if (File.Exists(doneFile)) File.Delete(doneFile);
                if (!File.Exists(decorFile)) return;
                if (!(JsonNode.Parse(File.ReadAllText(decorFile)) is JsonObject decor)) return;
                var ours = decor.Select(p => p.Key).Where(name => name.StartsWith(Mine)).ToList();
                if (ours.Count == 0) return;
                foreach (string key in ours) decor.Remove(key);
                File.WriteAllText(decorFile, decor.ToJsonString(Json.Indented));
                const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
                var interiors = ModTypes.Find("HideoutInteriors", "HideoutInteriors.Interiors");
                if (interiors != null && interiors.GetField("profileId", Hidden)?.GetValue(null) as string == id)
                {
                    var layout = interiors.GetField("decorLayout", Hidden)?.GetValue(null) as System.Collections.IDictionary;
                    var spawned = interiors.GetField("decorObjects", Hidden)?.GetValue(null) as System.Collections.IDictionary;
                    foreach (string key in ours)
                    {
                        layout?.Remove(key);
                        if (spawned != null && spawned.Contains(key))
                        {
                            if (spawned[key] is Transform thing && thing != null) Object.Destroy(thing.gameObject);
                            spawned.Remove(key);
                        }
                    }
                }
                Plugin.Log.LogInfo($"[areas] The {ours.Count} decorations an earlier version furnished the rooms with are gone: the areas have furniture of their own now.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[areas] Couldn't take out the earlier furniture: " + e.Message); }
        }
    }
}
