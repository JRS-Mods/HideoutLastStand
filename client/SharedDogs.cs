using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace HideoutSiege
{
    /// <summary>
    /// The other players' dogs in the shared hideout (with K9 Companion): each game sends its own hideout dog with its position, and
    /// shows the others' as K9 shows another player's dog in a co-op raid. Only the dogs of players who are in the hideout itself; a
    /// player at the menu has no dog out. Without K9 Companion, or with one too old to have this, nothing's sent or shown.
    /// </summary>
    internal static class SharedDogs
    {
        private static Func<string> hideoutDog;
        private static Action<string, string> showDog;
        private static Action<string> forgetDog;
        private static Action forgetDogs;
        private static bool looked;
        private static float lookAgainAt;
        private static readonly HashSet<string> shown = new HashSet<string>();

        private static void Look()
        {
            if (looked || Time.realtimeSinceStartup < lookAgainAt) return;
            lookAgainAt = Time.realtimeSinceStartup + 5f;
            if (!(ModTypes.Find("K9Companion", "K9Companion.K9CompanionApi") is Type api)) return;
            looked = true;
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
            try
            {
                hideoutDog = (Func<string>)Delegate.CreateDelegate(typeof(Func<string>), api.GetMethod("HideoutDog", flags));
                showDog = (Action<string, string>)Delegate.CreateDelegate(typeof(Action<string, string>), api.GetMethod("ShowDog", flags));
                forgetDog = (Action<string>)Delegate.CreateDelegate(typeof(Action<string>), api.GetMethod("ForgetDog", flags));
                forgetDogs = (Action)Delegate.CreateDelegate(typeof(Action), api.GetMethod("ForgetDogs", flags));
                Plugin.Log.LogInfo("[siege] shared: K9 Companion's dogs are shown to the other players in the shared hideout.");
            }
            catch (Exception)
            {
                hideoutDog = null; showDog = null; forgetDog = null; forgetDogs = null;
                Plugin.Log.LogInfo("[siege] shared: this K9 Companion can't show your dog to the others in the shared hideout (it needs a newer K9 Companion).");
            }
        }

        /// <summary>Your hideout dog, to send with your position; null with none out.</summary>
        internal static string Mine()
        {
            Look();
            if (hideoutDog == null) return null;
            try { return hideoutDog(); }
            catch (Exception) { return null; }
        }

        /// <summary>The others' dogs, as the server's latest answer has them: shown or moved on, and gone for anyone who's no longer there.</summary>
        internal static void Heard(List<SharedOther> others)
        {
            Look();
            if (showDog == null) return;
            var now = new HashSet<string>();
            foreach (var other in others)
            {
                if (string.IsNullOrEmpty(other?.ProfileId) || string.IsNullOrEmpty(other.Dog)) continue;
                now.Add(other.ProfileId);
                try { showDog(other.ProfileId, other.Dog); }
                catch (Exception e) { Plugin.Log.LogWarning("[siege] shared: couldn't show " + other.Name + "'s dog: " + e.Message); }
            }
            foreach (var gone in shown)
                if (!now.Contains(gone))
                    try { forgetDog?.Invoke(gone); } catch (Exception) { }
            shown.Clear();
            shown.UnionWith(now);
        }

        /// <summary>Out of the shared hideout (or loading it again): every other dog gone.</summary>
        internal static void Reset()
        {
            shown.Clear();
            try { forgetDogs?.Invoke(); } catch (Exception) { }
        }
    }
}
