using System;
using System.Collections.Generic;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>
    /// Types from the other mods (Hideout Interiors, Hideout Extensions, ...), found once. Looking through every loaded assembly
    /// by name costs a fraction of a millisecond each time (each name's a new object), and some were looked up every frame.
    /// One that isn't there is looked for again now and then, in case its mod loads later.
    /// </summary>
    internal static class ModTypes
    {
        // By the two names as they are: a key made by joining them was a new string on every call.
        private static readonly Dictionary<(string, string), Type> found = new Dictionary<(string, string), Type>();
        private static readonly Dictionary<(string, string), float> missingUntil = new Dictionary<(string, string), float>();

        internal static Type Find(string assembly, string type)
        {
            var key = (assembly, type);
            if (found.TryGetValue(key, out var known)) return known;
            float now = Time.realtimeSinceStartup;
            if (missingUntil.TryGetValue(key, out float until) && now < until) return null;
            Type result = null;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (a.IsDynamic || a.GetName().Name != assembly) continue;
                result = a.GetType(type, false);
                break;
            }
            if (result != null) { found[key] = result; missingUntil.Remove(key); }
            else missingUntil[key] = now + 5f;
            return result;
        }
    }
}
