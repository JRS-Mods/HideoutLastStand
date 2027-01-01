using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.Communications;
using EFT.Hideout;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using Object = UnityEngine.Object;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    /// <summary>What you look at to load a placed sentry: a box round the gun, in the hideout.</summary>
    internal sealed class SiegeSentryInteractive : InteractableObject
    {
        public SiegeSentryInteractive(System.IntPtr pointer) : base(pointer) { }

        internal Transform Decor;
    }

    /// <summary>
    /// Loading a sentry in the hideout. Look at a placed sentry and press Load, or click it on the overview: the inventory opens
    /// with your stash on the right and that sentry's case on the left, where its one 7.62x54R box goes (a PK 100-round box or
    /// a PKTM 250-round belt, which Prapor and the flea sell). It's the case in your stash, so what you put in is kept as any
    /// move in the stash is, and in the siege that gun fires the box's rounds. A sentry another player put down (the shared
    /// hideout) fires from their case, so only they can load it.
    /// </summary>
    internal static class SiegeSentryLoad
    {
        private static readonly List<(Transform Decor, Bounds Box)> shown = new List<(Transform, Bounds)>();
        private static float nextLook;
        private static bool opening;
        private static HideoutPlayerOwner owner;
        private static HideoutScreenRear rear;

        internal static void Patch()
        {
            var actions = AccessTools.Method(typeof(InteractionContextHelper), nameof(InteractionContextHelper.GetAvailableActions), new[] { typeof(GamePlayerOwner), typeof(IInteractive) });
            if (actions == null) { Plugin.Log.LogWarning("[siege] The interaction prompt has moved: a sentry can only be loaded through its case in the stash."); return; }
            new ActionsPatch(actions).Enable();
        }

        private static bool Actions(GamePlayerOwner owner, IInteractive interactive, ref AvailableInteractionState __result)
        {
            if (!(interactive is SiegeSentryInteractive here)) return true;
            var state = new AvailableInteractionState();
            state.Actions.Add(new InteractionAction
            {
                Name = Loc.T("sentry.load"),
                Action = new System.Action(() =>
                {
                    try { owner?.ClearInteractionState(); } catch (Exception) { }
                    Open(here.Decor, owner as HideoutPlayerOwner);
                }),
            });
            state.InitSelected();
            __result = state;
            return false;
        }

        private sealed class ActionsPatch : TargetedPatch
        {
            internal ActionsPatch(MethodBase target) : base(target) { }

            [PatchPrefix]
            private static bool Prefix(GamePlayerOwner owner, IInteractive interactive, ref AvailableInteractionState __result) => Actions(owner, interactive, ref __result);
        }

        /// <summary>Every frame in the hideout: once a second each placed sentry gets its box to look at; a click on the overview opens one.</summary>
        internal static void Update()
        {
            if (SiegeLauncher.InSiege || !Singleton<GameWorld>.Instantiated || !Interop.IsHideout(Singleton<GameWorld>.Instance))
            {
                shown.Clear();
                owner = null;
                rear = null;
                return;
            }
            if (Time.unscaledTime >= nextLook)
            {
                nextLook = Time.unscaledTime + 1f;
                Look();
            }
            if (shown.Count > 0 && Input.GetMouseButtonDown(0) && Overview()) Click();
        }

        private static void Look()
        {
            shown.Clear();
            foreach (var t in SiegeDecor.Raw(SiegeGun.DecorKey))
            {
                // The pattern Hideout Interiors keeps is far below the world.
                if (t == null || t.position.y < -500f) continue;
                var parts = t.GetComponentsInChildren<Renderer>().Where(r => r.enabled).ToList();
                if (parts.Count == 0) continue;
                shown.Add((t, parts.Aggregate(parts[0].bounds, (b, r) => { b.Encapsulate(r.bounds); return b; })));
                if (t.GetComponentInChildren<SiegeSentryInteractive>(true) == null) Zone(t, parts);
            }
            if (shown.Count > 0)
            {
                if (owner == null) owner = Object.FindObjectOfType<HideoutPlayerOwner>();
                if (rear == null) rear = Object.FindObjectOfType<HideoutScreenRear>(true);
            }
        }

        // A box round the gun as it stands, in its own space so it turns and moves with it.
        private static void Zone(Transform decor, List<Renderer> parts)
        {
            Vector3 min = Vector3.one * float.MaxValue, max = Vector3.one * float.MinValue;
            foreach (var r in parts)
            {
                var b = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = decor.InverseTransformPoint(b.center + Vector3.Scale(b.extents, new Vector3(i % 2 * 2 - 1, i / 2 % 2 * 2 - 1, i / 4 * 2 - 1)));
                    min = Vector3.Min(min, corner);
                    max = Vector3.Max(max, corner);
                }
            }
            var zone = new GameObject("Hideout Siege sentry: load") { layer = LayerMask.NameToLayer("Interactive") };
            zone.transform.SetParent(decor, false);
            var box = zone.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = (min + max) / 2f;
            box.size = Vector3.Max(max - min, Vector3.one * .3f);
            zone.AddComponent<SiegeSentryInteractive>().Decor = decor;
            Plugin.Log.LogInfo($"[siege] The sentry at {decor.position:F1} can be loaded there ({box.size:F1} m).");
        }

        // The overview's on screen: not walking about, no area panel or menu in front of it.
        private static bool Overview()
        {
            if (owner == null || rear == null) return false;
            try { return !owner.FirstPersonMode && rear.isActiveAndEnabled && !rear.FirstPerson; }
            catch (Exception) { return false; }
        }

        private static void Click()
        {
            if (OverUi()) return;
            Camera camera = null;
            try { camera = EFT.CameraControl.CameraManager.Instance.Camera; } catch (Exception) { }
            if (camera == null) camera = Camera.main;
            if (camera == null) return;
            // Through the viewport: the game can draw the 3D view smaller than the window.
            Vector3 mouse = Input.mousePosition;
            Ray ray = camera.ViewportPointToRay(new Vector3(mouse.x / Screen.width, mouse.y / Screen.height, 0f));
            Transform best = null;
            float nearest = float.MaxValue;
            foreach (var (decor, box) in shown)
                if (decor != null && box.IntersectRay(ray, out float d) && d < nearest) { nearest = d; best = decor; }
            if (best != null) Open(best, owner);
        }

        // Something on the screen is under the mouse: an icon, a panel, a window. The hideout's own full-screen layers don't count.
        private static bool OverUi()
        {
            if (EventSystem.current == null) return false;
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = Input.mousePosition }, hits.ToIl2CppList());
            return hits.Any(h => h.gameObject != null && !Huge(h.gameObject));
        }

        private static bool Huge(GameObject go)
        {
            if (!(go.transform is RectTransform r)) return false;
            var corners = new Vector3[4];
            r.GetWorldCorners(corners);
            Canvas canvas = go.GetComponentInParent<Canvas>();
            Camera cam = canvas == null || canvas.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.rootCanvas.worldCamera;
            Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]), b = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
            return Mathf.Abs(b.x - a.x) > Screen.width * .4f || Mathf.Abs(b.y - a.y) > Screen.height * .4f;
        }

        private static void Open(Transform decor, HideoutPlayerOwner by)
        {
            if (opening || decor == null || !Singleton<HideoutRepresentation>.Instantiated) return;
            try
            {
                var hideout = Singleton<HideoutRepresentation>.Instance;
                var controller = hideout._inventoryController;
                string me = hideout._session?.Profile?.Id;
                if (controller == null || me == null) { NotificationManager.DisplayWarningNotification(Loc.T("sentry.notNow")); return; }
                string id = SiegeGun.CaseFor(decor, me, out int rounds, out string why);
                if (id == null) { Plugin.Log.LogInfo($"[siege] The sentry at {decor.position:F1} can't be loaded: {why}"); NotificationManager.DisplayWarningNotification(why); return; }
                // The hideout's own inventory first, then your stash as your profile has it: in the shared hideout the case
                // wasn't found the first way though it was in your stash (a player's report).
                Item found = null;
                if (!controller.TryFindItem(id, out found) || found == null)
                    found = hideout._session?.Profile?.Inventory?.Stash?.GetAllItems().FirstOrDefault(i => i.Id == id)
                        ?? controller.Inventory?.Stash?.GetAllItems().FirstOrDefault(i => i.Id == id);
                if (!(found is CompoundItem box))
                {
                    Plugin.Log.LogInfo($"[siege] The sentry at {decor.position:F1} fires from case {id}, which isn't in the hideout's inventory or your stash{(found != null ? $" as a case (it's a {found.GetType().Name})" : "")}.");
                    NotificationManager.DisplayWarningNotification(Loc.T("sentry.caseGone"));
                    return;
                }
                Plugin.Log.LogInfo($"[siege] Opening sentry case {id} to load it ({rounds} rounds in it).");
                opening = true;
                Plugin.Instance.StartCoroutine(Show(hideout, box, by != null && by.FirstPersonMode ? by.HideoutPlayer : null));
            }
            catch (Exception e)
            {
                opening = false;
                Plugin.Log.LogError("[siege] Couldn't open the sentry to load it: " + e);
                NotificationManager.DisplayWarningNotification(Loc.T("sentry.notNow"));
            }
        }

        // The hideout's inventory (the stash on the right), then the case's own window docked on the left, over your kit.
        private static IEnumerator Show(HideoutRepresentation hideout, CompoundItem box, HideoutPlayer player)
        {
            bool shownOk = false;
            try
            {
                player?.SetInventoryOpened(true);
                hideout.ShowInventoryScreen(() =>
                {
                    if (player == null) return;
                    try { player.SetInventoryOpened(false); player.UpdateInteractionCast(); } catch (Exception) { }
                });
                shownOk = true;
            }
            catch (Exception e) { Plugin.Log.LogError("[siege] Couldn't open the inventory to load the sentry: " + e); }
            if (!shownOk) { opening = false; yield break; }
            // It comes up a frame or more later.
            InventoryScreen screen = null;
            float until = Time.unscaledTime + 3f;
            while (Time.unscaledTime < until)
            {
                screen = MonoBehaviourSingleton<CommonUI>.Instantiated ? MonoBehaviourSingleton<CommonUI>.Instance.InventoryScreen : null;
                if (screen != null && screen.isActiveAndEnabled) break;
                yield return null;
            }
            yield return null;
            opening = false;
            if (screen == null || !screen.isActiveAndEnabled) { Plugin.Log.LogWarning("[siege] The inventory didn't come up to load the sentry."); yield break; }
            RectTransform window = null;
            try
            {
                var ui = ItemUiContext.Instance;
                ui.OpenItem(box, new DefaultItemContext(box, EItemViewType.Inventory));
                window = ui._windows?.ToManagedList().LastOrDefault(w => w.Item == box)?.Window?.transform as RectTransform;
                Dock(window);
                if (!box.GetAllItems().Any(i => i is Magazine))
                    NotificationManager.DisplayMessageNotification(Loc.T("sentry.loadHint"));
            }
            catch (Exception e) { Plugin.Log.LogError("[siege] Couldn't show the sentry's case: " + e); }
            // Once more a frame later, in case the window places itself as it settles.
            yield return null;
            try { Dock(window); } catch (Exception) { }
        }

        // Its middle a fifth of the way across and a little above half way up, on the screen.
        private static void Dock(RectTransform rect)
        {
            if (rect == null) return;
            Canvas canvas = rect.GetComponentInParent<Canvas>();
            Camera cam = canvas == null || canvas.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.rootCanvas.worldCamera;
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]), b = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
            Vector2 size = new Vector2(Mathf.Abs(b.x - a.x), Mathf.Abs(b.y - a.y));
            Vector2 want = new Vector2(Mathf.Max(Screen.width * .2f, size.x / 2f + 10f), Mathf.Clamp(Screen.height * .55f, size.y / 2f + 10f, Screen.height - size.y / 2f - 10f));
            if (RectTransformUtility.ScreenPointToWorldPointInRectangle(rect, (a + b) / 2f, cam, out Vector3 from)
                && RectTransformUtility.ScreenPointToWorldPointInRectangle(rect, want, cam, out Vector3 to))
                rect.position += to - from;
        }
    }
}
