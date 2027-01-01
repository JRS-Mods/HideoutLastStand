using System;
using Comfort.Common;
using EFT;
using UnityEngine;
using UnityEngine.Rendering;

namespace HideoutSiege
{
    internal enum CamMode { Normal, Night, Thermal }

    /// <summary>
    /// How your security cameras see, once the Security station's upgrades for them are built: as they are, by night vision
    /// (the dark lit up, in green), or by heat (everything dark, and anyone a camera has in sight white-hot). One key steps
    /// through the ones you have, at the Security station's monitor and on the tablet alike.
    /// </summary>
    internal static class SiegeCamModes
    {
        internal static CamMode Mode { get; private set; }

        // In a siege, what the siege's hideout has; in the hideout, your Surveillance's level (night vision at 3, thermal at 4).
        private static bool Has(CamMode mode)
        {
            if (mode == CamMode.Normal) return true;
            if (SiegeLauncher.InSiege) return HideoutCopy.Unlocked(mode == CamMode.Night ? SiegeUnlocks.NightVision : SiegeUnlocks.Thermal);
            return SiegeMonitors.Surveillance() >= (mode == CamMode.Night ? 3 : 4);
        }

        internal static bool Any => Has(CamMode.Night) || Has(CamMode.Thermal);

        internal static void Reset() => Mode = CamMode.Normal;

        /// <summary>The next way of seeing you have.</summary>
        internal static void Next()
        {
            if (!Any) { SiegeState.Notify(Loc.T("cam.noModes"), 3f); return; }
            for (int i = 0; i < 3; i++)
            {
                Mode = (CamMode)(((int)Mode + 1) % 3);
                if (Has(Mode)) break;
            }
        }

        internal static string Name => Loc.T(Mode == CamMode.Night ? "cam.mode.night" : Mode == CamMode.Thermal ? "cam.mode.thermal" : "cam.mode.normal");

        /// <summary>
        /// On a camera's eye: for night vision, the hideout's lit evenly for as long as that eye is drawing its picture, and
        /// put back as it was before anything else is drawn.
        /// </summary>
        internal sealed class Boost : MonoBehaviour
        {
            public Boost(System.IntPtr pointer) : base(pointer) { }

            private AmbientMode wasMode;
            private Color wasLight;
            private float wasIntensity;
            private bool boosted;

            private void OnPreRender()
            {
                if (Mode != CamMode.Night) return;
                wasMode = RenderSettings.ambientMode;
                wasLight = RenderSettings.ambientLight;
                wasIntensity = RenderSettings.ambientIntensity;
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(.7f, .75f, .7f, 1f);
                RenderSettings.ambientIntensity = 1f;
                boosted = true;
            }

            private void OnPostRender() => Restore();

            private void OnDisable() => Restore();

            private void Restore()
            {
                if (!boosted) return;
                boosted = false;
                RenderSettings.ambientMode = wasMode;
                RenderSettings.ambientLight = wasLight;
                RenderSettings.ambientIntensity = wasIntensity;
            }
        }

        /// <summary>
        /// On the monitors' eye: the room a camera looks at lit a little, evenly, while that eye draws (a small screen across a
        /// room showed nothing of a dark one: it looked switched off). Put back before anything else is drawn.
        /// </summary>
        internal sealed class Lift : MonoBehaviour
        {
            public Lift(System.IntPtr pointer) : base(pointer) { }

            private AmbientMode wasMode;
            private Color wasLight;
            private float wasIntensity;
            private bool lifted;

            private void OnPreRender()
            {
                wasMode = RenderSettings.ambientMode;
                wasLight = RenderSettings.ambientLight;
                wasIntensity = RenderSettings.ambientIntensity;
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(.34f, .35f, .36f, 1f);
                RenderSettings.ambientIntensity = 1f;
                lifted = true;
            }

            private void OnPostRender() => Restore();

            private void OnDisable() => Restore();

            private void Restore()
            {
                if (!lifted) return;
                lifted = false;
                RenderSettings.ambientMode = wasMode;
                RenderSettings.ambientLight = wasLight;
                RenderSettings.ambientIntensity = wasIntensity;
            }
        }

        /// <summary>Over a camera's picture, drawn into this much of the screen: what the way of seeing adds to it.</summary>
        internal static void Overlay(Rect over, float unit, Camera eye)
        {
            if (Mode == CamMode.Night)
            {
                SiegeUi.Fill(over, new Color(.1f, .85f, .2f, .22f));
                SiegeUi.Static(over, unit, .07f, 14);
                return;
            }
            if (Mode != CamMode.Thermal || eye == null) return;
            SiegeUi.Fill(over, new Color(.02f, .03f, .07f, .82f));
            var world = Singleton<GameWorld>.Instance;
            if (world?.AllAlivePlayersList == null) return;
            Vector3 from = eye.transform.position;
            int walls = EFTHardSettings.Instance.MOVEMENT_MASK;
            foreach (var someone in world.AllAlivePlayersList)
            {
                if (someone == null) continue;
                try
                {
                    Vector3 feet = someone.Position, head = feet + Vector3.up * 1.7f, chest = feet + Vector3.up * 1.2f;
                    Vector3 low = eye.WorldToViewportPoint(feet), high = eye.WorldToViewportPoint(head);
                    if (low.z <= 0f || high.z <= 0f) continue;
                    // Heat doesn't come through a wall.
                    if (Physics.Linecast(from, chest, walls, QueryTriggerInteraction.Ignore) && Physics.Linecast(from, head, walls, QueryTriggerInteraction.Ignore)) continue;
                    float top = over.y + (1f - high.y) * over.height, bottom = over.y + (1f - low.y) * over.height, tall = Mathf.Abs(bottom - top);
                    if (tall < 2f) continue;
                    float x = over.x + (low.x + high.x) / 2f * over.width, wide = Mathf.Max(3f, tall * .36f);
                    var body = new Rect(x - wide / 2f, Mathf.Min(top, bottom) + tall * .14f, wide, tall * .86f);
                    var skull = new Rect(x - wide * .3f, Mathf.Min(top, bottom), wide * .6f, tall * .18f);
                    if (body.xMax < over.x || body.x > over.xMax || body.yMax < over.y || body.y > over.yMax) continue;
                    GUI.color = new Color(1f, .97f, .9f, .92f);
                    GUI.DrawTexture(body, SiegeUi.Dot);
                    GUI.DrawTexture(skull, SiegeUi.Dot);
                }
                catch (Exception) { }
            }
            GUI.color = Color.white;
        }
    }
}
