using System.Collections.Generic;
using System.Text.RegularExpressions;
using Comfort.Common;
using EFT;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>
    /// What's heard in the hideout, in the trace: each sound the first time it plays in a visit, with its clip, what plays it,
    /// where, and how far that is from you. Gunfire, reloads and grenades are marked. A player heard grenades, shooting and
    /// reloading in the hideout with nobody about (6 December 2026), and nothing in the mod was found to make them: next
    /// time, this names what does. Four times a second, only in the hideout, at most 80 lines a visit.
    /// </summary>
    internal static class SiegeHideoutSounds
    {
        private const int MaxLines = 80;
        private static GameWorld visit;
        private static float nextLook;
        private static int lines;
        private static readonly HashSet<string> heard = new HashSet<string>();

        /// <summary>For the test driver: the gun-like sounds heard this visit (clip, what played it, how far).</summary>
        internal static readonly List<string> Guns = new List<string>();

        private static readonly Regex Gunlike = new Regex(@"shot|shoot|fire(?!place)|reload|mag_?(in|out)|bolt|chamber|grenade|nade|explo|blast|gun|weapon|ammo|cartridge|casing",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        internal static void Update()
        {
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (!(world is HideoutGameWorld) || world.MainPlayer == null) { visit = null; return; }
            if (world != visit)
            {
                visit = world;
                heard.Clear();
                Guns.Clear();
                lines = 0;
                nextLook = Time.unscaledTime + 3f;
            }
            if (lines >= MaxLines || Time.unscaledTime < nextLook) return;
            nextLook = Time.unscaledTime + .25f;
            Vector3 me = world.MainPlayer.Position;
            foreach (var source in Object.FindObjectsOfType<AudioSource>())
            {
                if (source == null || !source.isPlaying || source.clip == null) continue;
                string clip = source.clip.name, path = PathOf(source.transform);
                if (!heard.Add(clip + "|" + path)) continue;
                Vector3 at = source.transform.position;
                float far = Vector3.Distance(at, me);
                bool gun = !source.loop && Gunlike.IsMatch(clip);
                string line = $"'{clip}' from {path} at {at:F1}, {far:F0} m from you{(source.loop ? ", looping" : "")}";
                if (gun) Guns.Add(line);
                SiegeTrace.Note("sound", (gun ? "GUN-LIKE sound in the hideout: " : "Sound in the hideout: ") + line + ".");
                if (++lines >= MaxLines) { SiegeTrace.Note("sound", $"{MaxLines} sounds noted this visit: no more till the next."); break; }
            }
        }

        // Its place in the scene, from the top down, at most four deep (the bottom of it is what says what it is).
        private static string PathOf(Transform t)
        {
            var parts = new List<string>();
            for (int i = 0; t != null && i < 4; i++, t = t.parent) parts.Insert(0, t.name);
            return (t != null ? ".../" : "") + string.Join("/", parts);
        }
    }
}
