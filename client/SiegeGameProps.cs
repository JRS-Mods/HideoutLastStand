using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>
    /// The hideout's own things, used for ours: found in the scene by name (once a scene: the search goes through
    /// everything) and copied as only their look (SiegeFurnish.Copy). The Security station's security camera for the
    /// cameras you place, the alarm panel by the front door for the shutters' switches.
    /// </summary>
    internal static class SiegeGameProps
    {
        internal const string Camera = "CameraStreet", CameraPart = "cameraStreet 1";
        internal const string Panel = "alarm_panel_2_wire_1", PanelPart = "model_LOD0";

        private static readonly Dictionary<string, Transform> found = new Dictionary<string, Transform>();
        // Looked for and not there: not looked for again for a while (it's a long search).
        private static readonly Dictionary<string, float> missed = new Dictionary<string, float>();

        /// <summary>The first thing in a loaded scene with this name (and this part under it), shown or not.</summary>
        internal static Transform Find(string name, string part)
        {
            if (found.TryGetValue(name, out var known) && known != null) return known;
            if (missed.TryGetValue(name, out float when) && Time.unscaledTime - when < 10f) return null;
            var t = Resources.FindObjectsOfTypeAll<Transform>()
                .FirstOrDefault(x => x != null && x.name == name && x.gameObject.scene.IsValid() && (part == null || x.Find(part) != null));
            if (t == null)
            {
                missed[name] = Time.unscaledTime;
                found.Remove(name);
                Plugin.Log.LogInfo($"[siege] No {name} in the scene to copy: ours is made plain.");
                return null;
            }
            found[name] = t;
            missed.Remove(name);
            return t;
        }

        /// <summary>A copy of it with only its look (none of the game's scripts or colliders), in no parent, or null.</summary>
        internal static GameObject Copy(string name, string part)
        {
            var source = Find(name, part);
            if (source == null) return null;
            var copy = SiegeFurnish.Copy(source, null, false);
            return copy != null ? copy.gameObject : null;
        }
    }
}
