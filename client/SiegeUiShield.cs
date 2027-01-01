using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Il2CppInterop.Runtime;

namespace HideoutSiege
{
    /// <summary>
    /// The mod's own buttons are drawn over the game's menus, which are a different kind of interface: a click on one of
    /// ours went through to whatever of the game's was underneath as well (CLOSE on the threat board pressed the menu's
    /// EXIT, and shut the game). Under each of ours, while it's drawn, an invisible patch of the game's kind of interface
    /// takes the click, so the game's buttons never see it.
    /// </summary>
    internal static class SiegeUiShield
    {
        private static Canvas canvas;
        private static readonly Dictionary<string, (RectTransform Patch, int Frame)> patches = new Dictionary<string, (RectTransform, int)>();

        private static void Make()
        {
            if (canvas != null) return;
            var go = new GameObject("Hideout Siege click shield");
            Object.DontDestroyOnLoad(go);
            canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.overrideSorting = true;
            canvas.sortingOrder = 32000;
            go.AddComponent<GraphicRaycaster>();
        }

        /// <summary>Takes the clicks over this part of the screen (as the mod draws it: from the top left) this frame.</summary>
        internal static void Cover(string key, Rect where)
        {
            if (Event.current != null && Event.current.type != EventType.Repaint) return;
            Make();
            if (!patches.TryGetValue(key, out var patch) || patch.Patch == null)
            {
                var go = new GameObject("shield " + key, new[] { Il2CppType.Of<RectTransform>() });
                go.transform.SetParent(canvas.transform, false);
                var image = go.AddComponent<Image>();
                image.color = new Color(0f, 0f, 0f, 0f);
                image.raycastTarget = true;
                var r = (RectTransform)go.transform;
                r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 1f);
                patch = (r, 0);
            }
            // The canvas is in screen pixels, from the bottom left; the mod's drawing is from the top left.
            float scale = canvas.scaleFactor <= 0f ? 1f : canvas.scaleFactor;
            patch.Patch.anchoredPosition = new Vector2(where.x / scale, -where.y / scale);
            patch.Patch.sizeDelta = new Vector2(where.width / scale, where.height / scale);
            if (!patch.Patch.gameObject.activeSelf) patch.Patch.gameObject.SetActive(true);
            patches[key] = (patch.Patch, Time.frameCount);
        }

        /// <summary>Every frame: what wasn't drawn last frame stops taking clicks.</summary>
        internal static void Update()
        {
            if (patches.Count == 0) return;
            int now = Time.frameCount;
            foreach (var p in patches.Values)
                if (p.Patch != null && p.Patch.gameObject.activeSelf && now - p.Frame > 1) p.Patch.gameObject.SetActive(false);
        }
    }
}
