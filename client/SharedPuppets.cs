using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EFT;
using System.Text.Json.Nodes;
using SPTushonka.Common.Http;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HideoutSiege
{
    /// <summary>
    /// The other players in the shared hideout, walking about in it: each is the game's own character model (as the profile
    /// screen shows one), dressed from their profile, moved to where their game says they are and walking as they walk. Their
    /// name's over their head. They're in the hideout's scene, so they go when it does.
    /// </summary>
    internal static class SharedPuppets
    {
        private static readonly int Speed = Animator.StringToHash("Speed"), DirectX = Animator.StringToHash("Direct_X"), DirectY = Animator.StringToHash("Direct_Y");
        private static readonly Dictionary<string, Puppet> puppets = new Dictionary<string, Puppet>();
        private static readonly HashSet<string> loading = new HashSet<string>();
        // Who couldn't be shown, and when to try again; and each player's look, kept for the visit.
        private static readonly Dictionary<string, float> failed = new Dictionary<string, float>();
        private static readonly Dictionary<string, PlayerVisualRepresentation> looks = new Dictionary<string, PlayerVisualRepresentation>();
        private const float RetryAfter = 30f;
        private static GameObject root;
        private static GUIStyle label;

        private sealed class Puppet : MonoBehaviour
        {
            public Puppet(System.IntPtr pointer) : base(pointer) { }

            internal EFT.UI.PlayerModelLoader Loader;
            internal string Name, Id;
            internal Vector3 Target;
            internal float Yaw, LastHeard;
            internal bool Dressed;
            private Animator animator;
            private bool looked;
            private float pace;
            private Vector3 was;

            private void Update()
            {
                if (!Dressed) return;
                if (!looked || (animator == null && Time.frameCount % 60 == 0))
                {
                    looked = true;
                    animator = GetComponentInChildren<Animator>();
                    // Off screen, nobody sees them walk: the animation's not worked out, only where they are.
                    if (animator != null) animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                }
                Vector3 at = transform.position;
                Vector3 off = Target - at;
                // Further off than a player walks in a moment: they went through a door or the game hiccupped. There.
                if (off.magnitude > 3f) transform.position = Target;
                else transform.position = Vector3.Lerp(at, Target, 1f - Mathf.Exp(-10f * Time.deltaTime));
                // The model faces back along its holder.
                var forward = Quaternion.Euler(0f, Yaw, 0f) * Vector3.forward;
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(-forward), 540f * Time.deltaTime);
                float moved = Time.deltaTime > 0f ? Vector3.Distance(new Vector3(transform.position.x, 0f, transform.position.z), new Vector3(was.x, 0f, was.z)) / Time.deltaTime : 0f;
                was = transform.position;
                pace = Mathf.MoveTowards(pace, Mathf.Clamp(moved * .375f, 0f, 1f), Time.deltaTime * 2f);
                if (animator == null) return;
                try
                {
                    animator.SetFloat(Speed, pace);
                    animator.SetFloat(DirectX, 0f);
                    animator.SetFloat(DirectY, pace > .01f ? 1f : 0f);
                }
                catch (Exception) { }
            }

            private void OnDestroy()
            {
                try { Loader?.Clear(); }
                catch (Exception) { }
                Loader = null;
            }
        }

        /// <summary>Everyone's gone (you left, or the hideout did).</summary>
        internal static void Clear()
        {
            foreach (var puppet in puppets.Values) if (puppet != null) Object.Destroy(puppet.gameObject);
            puppets.Clear();
            loading.Clear();
            failed.Clear();
            looks.Clear();
            if (root != null) Object.Destroy(root);
            root = null;
        }

        internal static void Update()
        {
            if (!SharedHideout.In) { if (puppets.Count > 0 || root != null) Clear(); return; }
            var player = SharedHideout.HideoutPlayer;
            // In the menu with the hideout behind it: they're not shown (or paid for), but kept, so coming back doesn't load them again.
            if (root != null) root.SetActive(player != null);
            if (player == null)
            {
                float at = Time.unscaledTime;
                foreach (var other in SharedHideout.Others)
                    if (other.ProfileId != null && puppets.TryGetValue(other.ProfileId, out var kept) && kept != null) kept.LastHeard = at;
                return;
            }
            if (root == null)
            {
                root = new GameObject("Hideout Siege shared hideout players");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, player.gameObject.scene);
            }
            float now = Time.unscaledTime;
            foreach (var other in SharedHideout.Others)
            {
                if (string.IsNullOrEmpty(other.ProfileId)) continue;
                if (puppets.TryGetValue(other.ProfileId, out var puppet))
                {
                    if (puppet == null) { puppets.Remove(other.ProfileId); continue; }
                    // In the overview (not walking about) the game keeps the player far below the floor: not seen then.
                    bool walking = other.Y > -100f;
                    if (puppet.gameObject.activeSelf != walking) puppet.gameObject.SetActive(walking);
                    if (walking && !puppet.Dressed) puppet.transform.position = new Vector3(other.X, other.Y, other.Z);
                    if (walking) puppet.Target = new Vector3(other.X, other.Y, other.Z);
                    puppet.Yaw = other.Yaw;
                    puppet.LastHeard = now;
                }
                else if (!loading.Contains(other.ProfileId) && (!failed.TryGetValue(other.ProfileId, out float retry) || now >= retry))
                {
                    loading.Add(other.ProfileId);
                    Plugin.Instance.StartCoroutine(Make(other));
                }
            }
            // Gone quiet or gone: the server leaves them out of the list. (A list kept for it: this runs every frame.)
            foreach (var pair in puppets)
                if (pair.Value == null || now - pair.Value.LastHeard > 4f) gone.Add(pair.Key);
            if (gone.Count == 0) return;
            foreach (string id in gone)
            {
                if (puppets[id] != null)
                {
                    Plugin.Log.LogInfo($"[siege] shared: {puppets[id].Name} is out of sight.");
                    Object.Destroy(puppets[id].gameObject);
                }
                puppets.Remove(id);
            }
            gone.Clear();
        }

        private static readonly List<string> gone = new List<string>();

        private static IEnumerator Make(SharedOther other)
        {
            PlayerVisualRepresentation look = null;
            string problem = null;
            if (!looks.TryGetValue(other.ProfileId, out look))
            {
                // Only the asking off the game's thread: what's made of the answer is the game's.
                string aid = other.Aid;
                var asking = Task.Run(() => RequestHandler.PostJson("/client/profile/view", new JsonObject { ["accountId"] = aid }.ToJsonString()));
                while (!asking.IsCompleted) yield return null;
                try { look = Look(asking.Result); }
                catch (Exception e) { problem = e.GetBaseException().Message; }
                if (look != null && !look.IsEmpty()) looks[other.ProfileId] = look;
            }
            if (look == null || look.IsEmpty() || root == null)
            {
                Plugin.Log.LogWarning($"[siege] shared: couldn't get {other.Name}'s looks: {problem ?? "nothing to show"}");
                loading.Remove(other.ProfileId);
                failed[other.ProfileId] = Time.unscaledTime + RetryAfter;
                yield break;
            }
            var holder = new GameObject("Hideout Siege player " + other.Name);
            holder.transform.SetParent(root.transform, false);
            holder.transform.SetPositionAndRotation(new Vector3(other.X, other.Y, other.Z), Quaternion.LookRotation(-(Quaternion.Euler(0f, other.Yaw, 0f) * Vector3.forward)));
            var puppet = holder.AddComponent<Puppet>();
            puppet.Name = other.Name;
            puppet.Id = other.ProfileId;
            puppet.Target = holder.transform.position;
            puppet.Yaw = other.Yaw;
            puppet.LastHeard = Time.unscaledTime;
            puppet.Loader = new EFT.UI.PlayerModelLoader();
            Task loadingModel;
            try { loadingModel = puppet.Loader.Load(look, null, 0f, ThirdPersonCustomizationFilter.Default, null, Il2CppSystem.Threading.CancellationToken.None, Vector3.zero, holder.transform, 0, true).AsManaged(); }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"[siege] shared: couldn't dress {other.Name}: {e.Message}");
                Object.Destroy(holder);
                loading.Remove(other.ProfileId);
                failed[other.ProfileId] = Time.unscaledTime + RetryAfter;
                yield break;
            }
            float giveUp = Time.unscaledTime + 30f;
            while (!loadingModel.IsCompleted && Time.unscaledTime < giveUp) yield return null;
            loading.Remove(other.ProfileId);
            if (holder == null) yield break;
            if (loadingModel.IsFaulted || !loadingModel.IsCompleted)
            {
                Plugin.Log.LogWarning($"[siege] shared: couldn't dress {other.Name}: {loadingModel.Exception?.GetBaseException().Message ?? "it took too long"}");
                Object.Destroy(holder);
                failed[other.ProfileId] = Time.unscaledTime + RetryAfter;
                yield break;
            }
            puppet.Dressed = true;
            puppets[other.ProfileId] = puppet;
            failed.Remove(other.ProfileId);
            Plugin.Log.LogInfo($"[siege] shared: {other.Name} is in the hideout with you.");
        }

        // How someone looks: the server gives their profile as the game's "view another player" profile.
        private static PlayerVisualRepresentation Look(string text)
        {
            var answer = Json.Parse(text ?? "{}");
            var data = answer is JsonObject && answer["data"] != null ? answer["data"] : answer;
            if (!(data is JsonObject)) throw new Exception((answer as JsonObject)?["errmsg"]?.ToString() ?? "no profile");
            var profile = data.ToString().ParseJsonTo<OtherPlayerProfileDescriptor>();
            if (profile?.Info == null || profile.Customization == null || profile.Equipment == null) return null;
            var info = new JsonType.PlayerInfo { Nickname = profile.Info.Nickname, Side = profile.Info.Side };
            return new PlayerVisualRepresentation(info, new BodyCustomization(profile.Customization), profile.Equipment.ToEquipment());
        }

        /// <summary>Their names over their heads, fading with distance.</summary>
        internal static void Draw()
        {
            if (puppets.Count == 0 || root == null || !root.activeSelf || Event.current.type != EventType.Repaint) return;
            var camera = Camera.main;
            if (camera == null) return;
            SiegeUi.Prepare();
            if (label == null) label = SiegeUi.Style(TextAnchor.MiddleCenter, true);
            float unit = UnityEngine.Screen.height / 1080f;
            foreach (var puppet in puppets.Values)
            {
                if (puppet == null || !puppet.Dressed || !puppet.gameObject.activeSelf) continue;
                Vector3 head = puppet.transform.position + Vector3.up * 2.05f;
                float distance = Vector3.Distance(camera.transform.position, head);
                float fade = Mathf.Clamp01((28f - distance) / 10f);
                if (fade <= 0f) continue;
                Vector3 screen = camera.WorldToScreenPoint(head);
                if (screen.z <= 0f) continue;
                var box = new Rect(screen.x - 120f * unit, UnityEngine.Screen.height - screen.y - 10f * unit, 240f * unit, 20f * unit);
                SiegeUi.Text(box, puppet.Name, label, 13f * unit, new Color(SiegeUi.Ink.r, SiegeUi.Ink.g, SiegeUi.Ink.b, fade));
            }
        }
    }
}
