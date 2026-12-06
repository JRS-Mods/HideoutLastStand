using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HideoutSiege
{
    /// <summary>A room's desk or panel in a siege: the Surveillance room's watches the cameras, the Shutter control room's works the shutters.</summary>
    internal sealed class SiegeRoomDesk : InteractableObject
    {
        internal string Room;
        /// <summary>The monitor it's in front of, if it's one's (its screen can be set to one camera).</summary>
        internal Transform Screen;
    }

    /// <summary>
    /// The siege's rooms, built onto the hideout by Hideout Extensions (their spots ship in the server mod's
    /// hideoutextensions folder): the Surveillance room, the Shutter control room and the Barracks. Each time one's there
    /// (in the hideout, or the siege's copy of it) it's furnished with copies of the hideout's own things, and its desk or
    /// panel is somewhere to interact: in the hideout, the builds that belong to the room; in a siege, the console.
    /// </summary>
    internal static class SiegeRooms
    {
        internal const string Surveillance = "6a5e6e1e0000000000100001", Shutters = "6a5e6e1e0000000000100002", Barracks = "6a5e6e1e0000000000100003";


        private static Type api;
        private static bool looked;

        internal static Type Api()
        {
            if (looked) return api;
            looked = true;
            api = ModTypes.Find("HideoutExtensions", "HideoutExtensions.HideoutExtensionsApi");
            return api;
        }

        /// <summary>The rooms Hideout Extensions has put in: (spot id, its root on the floor at the south-west inside corner, its size).</summary>
        internal static List<(string Id, string Name, Transform Root, Vector3 Size)> Built()
        {
            var list = new List<(string, string, Transform, Vector3)>();
            try
            {
                if (!(Api()?.GetProperty("Rooms")?.GetValue(null) is IEnumerable rooms)) return list;
                foreach (object room in rooms)
                {
                    if (room == null) continue;
                    var t = room.GetType();
                    object spot = t.GetProperty("Spot")?.GetValue(room);
                    string id = spot?.GetType().GetProperty("Id")?.GetValue(spot) as string;
                    string name = spot?.GetType().GetProperty("Name")?.GetValue(spot) as string;
                    var root = t.GetProperty("Root")?.GetValue(room) as Transform;
                    var size = t.GetProperty("Size")?.GetValue(room) is Vector3 v ? v : Vector3.zero;
                    if (id != null && root != null) list.Add((id, name, root, size));
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't ask Hideout Extensions for its rooms: " + e.Message); }
            return list;
        }

        /// <summary>
        /// Every doorway of the rooms Hideout Extensions has put in (not the siege's tunnel): on the floor in the middle of it,
        /// the way through it, and how wide it is.
        /// </summary>
        internal static List<(Vector3 At, float Facing, float Width)> Doorways() => Ways().Select(w => (w.At, w.Facing, w.Width)).ToList();

        // Hideout Extensions' ordinary doorway (its Room.OpeningWidth and OpeningHeight): one a spot doesn't give a size to.
        private const float OrdinaryWidth = 1.05f, OrdinaryHeight = 2.13f;

        /// <summary>The same, with how high each is (as Hideout Extensions cuts it).</summary>
        internal static List<(Vector3 At, float Facing, float Width, float Height)> Ways()
        {
            var list = new List<(Vector3 At, float Facing, float Width, float Height)>();
            try
            {
                if (!(Api()?.GetProperty("Rooms")?.GetValue(null) is IEnumerable rooms)) return list;
                foreach (object room in rooms)
                {
                    object spot = room?.GetType().GetProperty("Spot")?.GetValue(room);
                    if (spot == null) continue;
                    var json = Newtonsoft.Json.Linq.JObject.FromObject(spot);
                    string name = (string)json["name"] ?? "";
                    if (name.IndexOf("tunnel", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    void Add(Newtonsoft.Json.Linq.JToken d)
                    {
                        if (d == null || d.Type != Newtonsoft.Json.Linq.JTokenType.Object || !(d["position"] is Newtonsoft.Json.Linq.JArray p) || p.Count < 3) return;
                        float width = (float?)d["width"] ?? 0f, height = (float?)d["height"] ?? 0f;
                        list.Add((new Vector3((float)p[0], (float)p[1], (float)p[2]), (float?)d["facing"] ?? 0f, width > 0f ? width : OrdinaryWidth, height > 0f ? height : OrdinaryHeight));
                    }
                    Add(json["door"]);
                    Add(json["opening"]);
                    foreach (var more in json["moreDoors"] as Newtonsoft.Json.Linq.JArray ?? new Newtonsoft.Json.Linq.JArray()) Add(more["door"]);
                    foreach (var link in json["links"] as Newtonsoft.Json.Linq.JArray ?? new Newtonsoft.Json.Linq.JArray()) Add(link);
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't read the rooms' doorways: " + e.Message); }
            return list;
        }

        /// <summary>A built extension room's shape, as Hideout Extensions has it, in the hideout's (world) x and z.</summary>
        internal sealed class Shape
        {
            internal string Id, Name;
            // Hideout Extensions' room style: "existing" is a space the hideout's own model has (the annex corridor).
            internal string Style;
            internal Transform Root;
            internal Vector3 Size;
            internal Vector2 Min, Max;
            internal float Floor;
            // Walls on pillars inside it, which split it into bays.
            internal readonly List<(Vector2 From, Vector2 To)> Pillars = new List<(Vector2 From, Vector2 To)>();
            // Where its doorways are (the first is its own way in).
            internal readonly List<Vector2> Doors = new List<Vector2>();
            internal float Area => (Max.x - Min.x) * (Max.y - Min.y);
        }

        /// <summary>Every room Hideout Extensions has put in, with its shape.</summary>
        internal static List<Shape> Shapes()
        {
            var list = new List<Shape>();
            try
            {
                if (!(Api()?.GetProperty("Rooms")?.GetValue(null) is IEnumerable rooms)) return list;
                foreach (object room in rooms)
                {
                    if (room == null) continue;
                    var t = room.GetType();
                    object spot = t.GetProperty("Spot")?.GetValue(room);
                    var root = t.GetProperty("Root")?.GetValue(room) as Transform;
                    if (spot == null || root == null) continue;
                    var json = Newtonsoft.Json.Linq.JObject.FromObject(spot);
                    var shape = new Shape
                    {
                        Id = (string)json["id"], Name = (string)json["name"], Root = root,
                        Size = t.GetProperty("Size")?.GetValue(room) is Vector3 v ? v : Vector3.zero, Floor = root.position.y,
                    };
                    Vector2 Point(Newtonsoft.Json.Linq.JToken p) => p is Newtonsoft.Json.Linq.JArray a && a.Count >= 2 ? new Vector2((float)a[0], (float)a[a.Count >= 3 ? 2 : 1]) : Vector2.zero;
                    var inside = json["room"];
                    if (inside != null && inside.Type == Newtonsoft.Json.Linq.JTokenType.Object)
                    {
                        shape.Min = Point(inside["min"]);
                        shape.Max = Point(inside["max"]);
                        shape.Style = (string)inside["style"];
                        foreach (var w in inside["pillarWalls"] as Newtonsoft.Json.Linq.JArray ?? new Newtonsoft.Json.Linq.JArray())
                            shape.Pillars.Add((Point(w["from"]), Point(w["to"])));
                    }
                    else
                    {
                        // No room data: the root's corner and size.
                        shape.Min = new Vector2(root.position.x, root.position.z);
                        shape.Max = shape.Min + new Vector2(shape.Size.x, shape.Size.z);
                    }
                    void Door(Newtonsoft.Json.Linq.JToken d)
                    {
                        if (d != null && d.Type == Newtonsoft.Json.Linq.JTokenType.Object && d["position"] is Newtonsoft.Json.Linq.JArray) shape.Doors.Add(Point(d["position"]));
                    }
                    Door(json["door"]);
                    Door(json["opening"]);
                    foreach (var more in json["moreDoors"] as Newtonsoft.Json.Linq.JArray ?? new Newtonsoft.Json.Linq.JArray()) Door(more["door"]);
                    foreach (var link in json["links"] as Newtonsoft.Json.Linq.JArray ?? new Newtonsoft.Json.Linq.JArray()) Door(link);
                    list.Add(shape);
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] Couldn't read the rooms' shapes from Hideout Extensions: " + e.Message); }
            return list;
        }

        internal static GameObject Block(Vector3 size, Color colour)
        {
            var go = new GameObject("Hideout Siege block");
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(box.GetComponent<Collider>());
            box.transform.SetParent(go.transform, false);
            box.transform.localPosition = new Vector3(0f, size.y / 2f, 0f);
            box.transform.localScale = size;
            box.GetComponent<MeshRenderer>().material.color = colour;
            var solid = go.AddComponent<BoxCollider>();
            solid.center = new Vector3(0f, size.y / 2f, 0f);
            solid.size = size;
            go.layer = LayerMask.NameToLayer("LowPolyCollider");
            return go;
        }
    }
}
