using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using Newtonsoft.Json;
using SPT.Common.Http;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>
    /// Who put each sentry down. In the hideout, once a second, the sentries Hideout Interiors has placed are looked at: one with an
    /// id that wasn't there before, while decor mode was open (or just was), was put down in this game, so the server's told it's
    /// this profile's, kept against the hideout (yours, or the shared one). Ones that have gone have their record dropped. The siege
    /// uses it to give each sentry its placer's case and its kills to the placer.
    /// </summary>
    internal static class SiegeSentryPlacers
    {
        private static readonly HashSet<string> seen = new HashSet<string>();
        private static object looked;
        private static float next, recordingUntil;

        internal static void Tick()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + 1f;
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance as HideoutGameWorld : null;
            if (world == null || SiegeLauncher.InSiege || !SiegeDecor.Installed) { looked = null; return; }
            // Decor mode open, or closed in the last few seconds (a placing is kept as it's let go): what appears now is this game's doing.
            if (SiegeDecor.DecorOn) recordingUntil = Time.unscaledTime + 3f;
            bool recording = Time.unscaledTime <= recordingUntil;
            var ids = new HashSet<string>(SiegeDecor.Raw(SiegeGun.DecorKey).Select(SiegeDecor.IdOf).Where(id => id != null));
            // A hideout just loaded (or reloaded with the others' changes): what's in it is what it is, nobody's doing of ours.
            if (!ReferenceEquals(world, looked))
            {
                looked = world;
                seen.Clear();
                seen.UnionWith(ids);
                return;
            }
            foreach (string id in ids.Where(id => !seen.Contains(id)).ToList())
            {
                seen.Add(id);
                if (!recording) { Plugin.Log.LogInfo($"[siege] sentry: {id} turned up without decor mode open: not recorded as placed by you."); continue; }
                Plugin.Log.LogInfo($"[siege] sentry: {id} was put down in this game: telling the server it's yours.");
                Tell(id, null);
            }
            var gone = seen.Where(id => !ids.Contains(id)).ToList();
            if (gone.Count == 0) return;
            seen.ExceptWith(gone);
            if (recording) Tell(null, gone);
        }

        private static void Tell(string id, List<string> gone)
        {
            string body = JsonConvert.SerializeObject(new { Id = id, Gone = gone });
            Task.Run(() =>
            {
                try { RequestHandler.PostJson(SiegeIds.RouteSentryPlaced, body); }
                catch (Exception e) { Plugin.Log.LogWarning("[siege] sentry: couldn't tell the server who placed a sentry: " + e.Message); }
            });
        }
    }
}
