using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HideoutSiege
{
    /// <summary>
    /// Placing a camera with Hideout Interiors: while one's picked up or selected in decor mode, what it sees, live, in a small
    /// picture at the top left, to aim it by. Its key (F6) hides it and shows it again.
    /// </summary>
    internal static class SiegeCameraPreview
    {
        private static Camera eye;
        private static RenderTexture picture;
        private static Transform shown;
        private static bool hidden;
        private static GUIStyle corner;

        private static Type interiors;
        private static FieldInfo selection, newCopies;
        private static bool looked;

        // What decor mode has picked up or selected (Hideout Interiors keeps these to itself: read as they are).
        private static IEnumerable<Transform> Picked()
        {
            if (!looked)
            {
                looked = true;
                interiors = ModTypes.Find("HideoutInteriors", "HideoutInteriors.Interiors");
                const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static;
                selection = interiors?.GetField("selection", Hidden);
                newCopies = interiors?.GetField("newCopies", Hidden);
                if (interiors != null && selection == null) Plugin.Log.LogInfo("[siege] This Hideout Interiors doesn't say what's selected: no camera view while placing.");
            }
            foreach (var field in new[] { newCopies, selection })
            {
                Transform[] things;
                try { things = (field?.GetValue(null) as IEnumerable<Transform>)?.ToArray(); }
                catch (Exception) { things = null; }
                if (things == null) continue;
                foreach (var t in things) if (t != null) yield return t;
            }
        }

        // The camera this is, or is part of (what's selected may be a part of it).
        private static Transform CameraOf(Transform t)
        {
            for (int i = 0; t != null && i < 4; i++, t = t.parent)
                if (SiegeCctv.IsCamera(t)) return t;
            return null;
        }

        /// <summary>Every frame: in decor mode with a camera picked up or selected, its picture drawn.</summary>
        internal static void Update()
        {
            if (SiegeLauncher.InSiege || !SiegeDecor.Installed || !SiegeDecor.DecorOn) { Stop(); return; }
            if (Input.GetKeyDown(Plugin.PreviewKey.Value)) hidden = !hidden;
            shown = Picked().Select(CameraOf).FirstOrDefault(c => c != null);
            if (shown == null || hidden) { if (eye != null) eye.enabled = false; return; }
            if (eye == null)
            {
                if (picture == null) picture = new RenderTexture(640, 360, 16) { name = "Hideout Siege camera preview" };
                eye = new GameObject("Hideout Siege camera preview eye").AddComponent<Camera>();
                eye.enabled = false;
                eye.targetTexture = picture;
                eye.fieldOfView = 78f;
                eye.nearClipPlane = .05f;
                eye.farClipPlane = 60f;
                eye.allowHDR = false;
                eye.allowMSAA = false;
                // Lit a little, as the monitors are: a dark corner still shows what's in it.
                eye.gameObject.AddComponent<SiegeCamModes.Lift>();
                eye.gameObject.AddComponent<SiegeLean.SeeAll>();
            }
            var view = Camera.main;
            if (view != null) eye.cullingMask = view.cullingMask;
            try
            {
                var (at, look) = SiegeCctv.View(shown);
                eye.transform.SetPositionAndRotation(at, look);
                eye.Render();
            }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] The camera view while placing: " + e.Message); hidden = true; }
        }

        internal static void Draw()
        {
            if (shown == null || Event.current.type != EventType.Repaint) return;
            if (corner == null) corner = SiegeUi.Style(TextAnchor.UpperLeft, true);
            float unit = Screen.height / 1080f;
            var ink = new Color(.85f, .95f, .85f, .95f);
            float x = 24f * unit, y = 110f * unit, w = 480f * unit, h = 270f * unit;
            if (hidden || eye == null || picture == null)
            {
                SiegeUi.Fill(new Rect(x, y, 260f * unit, 30f * unit), new Color(0f, 0f, 0f, .6f));
                SiegeUi.Text(new Rect(x + 10f * unit, y + 5f * unit, 250f * unit, 24f * unit), Loc.T("cam.previewHidden", Plugin.PreviewKey.Value), corner, 15f * unit, ink);
                return;
            }
            SiegeUi.Fill(new Rect(x - 3f * unit, y - 3f * unit, w + 6f * unit, h + 34f * unit), new Color(0f, 0f, 0f, .75f));
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(x, y, w, h), picture, ScaleMode.ScaleAndCrop);
            SiegeUi.Text(new Rect(x + 8f * unit, y + h + 5f * unit, w, 24f * unit), Loc.T("cam.preview", Plugin.PreviewKey.Value), corner, 15f * unit, ink);
        }

        private static void Stop()
        {
            shown = null;
            if (eye != null) Object.Destroy(eye.gameObject);
            eye = null;
        }
    }
}
