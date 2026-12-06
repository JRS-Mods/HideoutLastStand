using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>
    /// What the players in the shared hideout are moving, shown to each other as it moves rather than once it's put down: an area
    /// carried on the overview (Hideout Extensions), decorations and the hideout's own things carried or turned in decor mode
    /// (Hideout Interiors). Each game sends what it's carrying with its position, ten times a second, and the others glide theirs
    /// after it. Put down, it's sent for a moment more as it ended up (put back, that's where it was), so nobody's left with it
    /// where it was last carried; the saved layout follows the usual way and the mods put it there for good.
    ///
    /// Nothing here is saved, and nothing's moved that this game is editing itself (the mods refuse). Either mod missing, or an
    /// older one without these calls, and its things are only seen once they're put down, as before.
    /// </summary>
    internal static class SharedCarry
    {
        internal sealed class Entry
        {
            public string K;
            public float X, Y, Z, Yaw, QX, QY, QZ, QW;
            public bool Done;
        }

        private const string AreaPrefix = "area:";
        // How long a put-down is still sent, and how long the others keep an area where it was last shown once it isn't (by then
        // the saved layout's there).
        private const float SendEndFor = 1.5f, AreaHeldFor = 4f;
        // Heard of no more for this long (they stopped, or left), and it's left where it is.
        private const float ForgetAfter = 1.5f, ForgetDoneAfter = .6f;
        // How quickly what's shown catches up with what's heard (per second): most of the way in a tenth of a second.
        private const float CatchUp = 18f;

        // ---- the other mods' calls, found once ----

        private delegate bool CarryingFn(out string area, out float x, out float z, out float yaw);
        private delegate bool PlacedAtFn(string area, out float x, out float z, out float yaw);
        private delegate bool ShowMoveFn(string area, float x, float z, float yaw, float seconds);
        private delegate List<KeyValuePair<string, Pose>> CarriedFn();
        private delegate bool PoseOfFn(string key, out Pose pose);
        private delegate bool ShowCarriedFn(string key, Pose pose);

        private static CarryingFn heCarrying;
        private static PlacedAtFn hePlacedAt;
        private static ShowMoveFn heShowMove;
        private static Action heWritten;
        private static CarriedFn inCarried;
        private static PoseOfFn inPoseOf;
        private static ShowCarriedFn inShowCarried;
        private static Action inWritten;
        private static bool heLooked, inLooked;
        private static float lookAgainAt;

        private static void Find()
        {
            float now = Time.realtimeSinceStartup;
            if ((heLooked && inLooked) || now < lookAgainAt) return;
            lookAgainAt = now + 5f;
            if (!heLooked && ModTypes.Find("HideoutExtensions", "HideoutExtensions.HideoutExtensionsApi") is Type he)
            {
                heLooked = true;
                heCarrying = Bind<CarryingFn>(he, "Carrying");
                hePlacedAt = Bind<PlacedAtFn>(he, "PlacedAt");
                heShowMove = Bind<ShowMoveFn>(he, "ShowMove");
                heWritten = Bind<Action>(he, "LayoutWritten");
                Plugin.Log.LogInfo(heCarrying != null && heShowMove != null
                    ? "[siege] shared: areas being moved with Hideout Extensions are shown to the others as they move."
                    : "[siege] shared: this Hideout Extensions can't show areas as they're moved: the others see them once they're put down.");
            }
            if (!inLooked && ModTypes.Find("HideoutInteriors", "HideoutInteriors.HideoutInteriorsApi") is Type hi)
            {
                inLooked = true;
                inCarried = Bind<CarriedFn>(hi, "Carried");
                inPoseOf = Bind<PoseOfFn>(hi, "PoseOf");
                inShowCarried = Bind<ShowCarriedFn>(hi, "ShowCarried");
                inWritten = Bind<Action>(hi, "KeptWritten");
                Plugin.Log.LogInfo(inCarried != null && inShowCarried != null
                    ? "[siege] shared: things being carried in decor mode are shown to the others as they move."
                    : "[siege] shared: this Hideout Interiors can't show things as they're carried: the others see them once they're put down.");
            }
        }

        private static T Bind<T>(Type type, string name) where T : Delegate
        {
            try
            {
                var invoke = typeof(T).GetMethod("Invoke");
                var parameters = Array.ConvertAll(invoke.GetParameters(), p => p.ParameterType);
                var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, parameters, null);
                return method != null && method.ReturnType == invoke.ReturnType ? (T)Delegate.CreateDelegate(typeof(T), method) : null;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"[siege] shared: couldn't use {type.Name}.{name}: {e.Message}");
                return null;
            }
        }

        /// <summary>Someone else's layout files have just been written here: the mods look at them on the next frame.</summary>
        internal static void LayoutWritten()
        {
            Find();
            try { heWritten?.Invoke(); } catch (Exception) { }
            try { inWritten?.Invoke(); } catch (Exception) { }
        }

        // ---- this game's, sent with its position ----

        // The keys of what was carried last time, sent as they ended up for a moment once they're put down.
        private static readonly List<string> carried = new List<string>();
        private static float endedAt = -1f;
        private static float faultAt;

        /// <summary>What this game's carrying just now (or has just put down), for the position poll. Null for nothing. Main thread.</summary>
        internal static List<Entry> Collect()
        {
            Find();
            List<Entry> now = null;
            try
            {
                if (heCarrying != null && heCarrying(out string area, out float x, out float z, out float yaw) && area != null)
                    (now = new List<Entry>()).Add(new Entry { K = AreaPrefix + area, X = x, Z = z, Yaw = yaw });
                if (inCarried != null)
                    foreach (var pair in inCarried())
                    {
                        Pose p = pair.Value;
                        (now ?? (now = new List<Entry>())).Add(new Entry
                        {
                            K = pair.Key, X = p.position.x, Y = p.position.y, Z = p.position.z,
                            QX = p.rotation.x, QY = p.rotation.y, QZ = p.rotation.z, QW = p.rotation.w,
                        });
                    }
            }
            catch (Exception e) { Fault("reading what's being moved", e); now = null; }
            if (now != null)
            {
                carried.Clear();
                foreach (var e in now) carried.Add(e.K);
                endedAt = -1f;
                return now;
            }
            if (carried.Count == 0) return null;
            float time = Time.realtimeSinceStartup;
            if (endedAt < 0f) endedAt = time;
            if (time - endedAt > SendEndFor) { carried.Clear(); endedAt = -1f; return null; }
            // Put down, put back or sent home: where each is now.
            var done = new List<Entry>();
            foreach (string key in carried)
                try { if (EndedAt(key) is Entry e) done.Add(e); }
                catch (Exception ex) { Fault("reading where something was put down", ex); }
            return done.Count > 0 ? done : null;
        }

        private static Entry EndedAt(string key)
        {
            if (key.StartsWith(AreaPrefix, StringComparison.Ordinal))
                return hePlacedAt != null && hePlacedAt(key.Substring(AreaPrefix.Length), out float x, out float z, out float yaw)
                    ? new Entry { K = key, X = x, Z = z, Yaw = yaw, Done = true } : null;
            if (inPoseOf == null || !inPoseOf(key, out Pose p)) return null;
            return new Entry
            {
                K = key, X = p.position.x, Y = p.position.y, Z = p.position.z,
                QX = p.rotation.x, QY = p.rotation.y, QZ = p.rotation.z, QW = p.rotation.w, Done = true,
            };
        }

        // ---- the others', shown here ----

        private sealed class Shown
        {
            public Entry Target;
            public float LastHeard;
            public bool Started;
            // What's shown just now: an area's place from its home spot, or a thing's pose.
            public float X, Z, Yaw;
            public Vector3 Position;
            public Quaternion Rotation;
            // When an area was last told to stay put (it's kept there a while after each call).
            public float Kept;
            // Not shown (the mod said no: the hideout's loading, or this player's decorating): tried again then.
            public float RetryAt;
        }

        private static readonly Dictionary<string, Shown> shown = new Dictionary<string, Shown>();
        private static readonly List<string> forget = new List<string>();

        /// <summary>The position poll's answer: what each of the others is carrying.</summary>
        internal static void Heard(List<SharedOther> others)
        {
            if (others == null) return;
            float now = Time.realtimeSinceStartup;
            foreach (var other in others)
            {
                if (other?.Carry == null) continue;
                foreach (var e in other.Carry)
                {
                    if (string.IsNullOrEmpty(e?.K)) continue;
                    if (!shown.TryGetValue(e.K, out var s)) shown[e.K] = s = new Shown();
                    s.Target = e;
                    s.LastHeard = now;
                }
            }
        }

        /// <summary>This game's carrying something (or has just put it down), or is showing something another player's moving.</summary>
        internal static bool Busy => carried.Count > 0 || shown.Count > 0;

        /// <summary>The hideout loaded again, or this player left it: nothing's being shown any more.</summary>
        internal static void Reset()
        {
            shown.Clear();
            carried.Clear();
            endedAt = -1f;
        }

        /// <summary>Every frame inside: what the others are moving glides after where they have it.</summary>
        internal static void Update()
        {
            if (shown.Count == 0) return;
            Find();
            float now = Time.realtimeSinceStartup;
            float step = 1f - Mathf.Exp(-CatchUp * Mathf.Min(Time.unscaledDeltaTime, .1f));
            forget.Clear();
            foreach (var pair in shown)
            {
                var s = pair.Value;
                if (now - s.LastHeard > (s.Target.Done ? ForgetDoneAfter : ForgetAfter)) { forget.Add(pair.Key); continue; }
                if (now < s.RetryAt) continue;
                bool ok;
                try
                {
                    ok = pair.Key.StartsWith(AreaPrefix, StringComparison.Ordinal) ? ShowArea(pair.Key.Substring(AreaPrefix.Length), s, step, now) : ShowThing(pair.Key, s, step);
                }
                catch (Exception e) { ok = false; Fault("showing what someone else is moving", e); }
                if (!ok) { s.RetryAt = now + 1f; s.Started = false; }
            }
            foreach (string key in forget) shown.Remove(key);
        }

        // False if it can't be shown just now.
        private static bool ShowArea(string area, Shown s, float step, float now)
        {
            if (heShowMove == null) return false;
            var t = s.Target;
            if (!s.Started)
            {
                // From where it stands here, so it slides over rather than jumping.
                if (hePlacedAt == null || !hePlacedAt(area, out s.X, out s.Z, out s.Yaw)) { s.X = t.X; s.Z = t.Z; s.Yaw = t.Yaw; }
                s.Started = true;
            }
            float x = s.X, z = s.Z, yaw = s.Yaw;
            bool far = (t.X - x) * (t.X - x) + (t.Z - z) * (t.Z - z) > 15f * 15f;
            s.X = far ? t.X : Mathf.Lerp(x, t.X, step);
            s.Z = far ? t.Z : Mathf.Lerp(z, t.Z, step);
            s.Yaw = far ? t.Yaw : Mathf.LerpAngle(yaw, t.Yaw, step);
            bool moved = Mathf.Abs(s.X - x) > .001f || Mathf.Abs(s.Z - z) > .001f || Mathf.Abs(Mathf.DeltaAngle(s.Yaw, yaw)) > .05f;
            // Still: it's only told again now and then, to stay put.
            if (!moved && now - s.Kept < .5f) return true;
            s.Kept = now;
            return heShowMove(area, s.X, s.Z, s.Yaw, AreaHeldFor);
        }

        private static bool ShowThing(string key, Shown s, float step)
        {
            if (inShowCarried == null) return false;
            var t = s.Target;
            var target = new Vector3(t.X, t.Y, t.Z);
            var turn = new Quaternion(t.QX, t.QY, t.QZ, t.QW);
            if (turn.x == 0f && turn.y == 0f && turn.z == 0f && turn.w == 0f) turn = Quaternion.identity;
            if (!s.Started)
            {
                if (inPoseOf == null || !inPoseOf(key, out Pose here)) return false;
                s.Position = here.position;
                s.Rotation = here.rotation;
                s.Started = true;
            }
            Vector3 was = s.Position;
            Quaternion wasTurn = s.Rotation;
            bool far = (target - was).sqrMagnitude > 15f * 15f;
            s.Position = far ? target : Vector3.Lerp(was, target, step);
            s.Rotation = far ? turn : Quaternion.Slerp(wasTurn, turn, step);
            if ((s.Position - was).sqrMagnitude < 1e-6f && Quaternion.Angle(s.Rotation, wasTurn) < .05f) return true;
            return inShowCarried(key, new Pose(s.Position, s.Rotation));
        }

        private static void Fault(string doing, Exception e)
        {
            float now = Time.realtimeSinceStartup;
            if (now < faultAt) return;
            faultAt = now + 30f;
            Plugin.Log.LogWarning($"[siege] shared: {doing}: {e.Message}");
        }
    }
}
