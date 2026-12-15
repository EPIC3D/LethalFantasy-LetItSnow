using UnityEngine;
using UnityEngine.Rendering;

namespace LetItSnow
{
    /// <summary>
    /// Snow throws light back up: walls, houses and people get extra ambient light from below, as bright as a
    /// share of the light the sky gives (so the night stays dark, just less murky). Added on top of whatever
    /// ambient the game (its sky system) sets each frame, never accumulated.
    /// </summary>
    internal class Bounce : MonoBehaviour
    {
        private static readonly Vector3[] Up = { Vector3.up };
        private static readonly Color[] C = new Color[1];
        private SphericalHarmonicsL2 baseProbe, ours;
        private bool have, applied;
        private Color baseGround, oursGround;

        private void LateUpdate()
        { long __pt = Perf.Now(); try {
            float k = Plugin.Active && Plugin.Cov > 0 ? Plugin.BounceLight.Value * Mathf.Clamp01(Plugin.Cov * Weather.Left) : 0f;
            if (k <= 0f && !applied) return;   // nothing of ours in the ambient: leave RenderSettings alone
            applied = k > 0f;
            var probe = RenderSettings.ambientProbe;
            if (!have || probe != ours) baseProbe = probe;   // the game changed it: that is the new base
            var ground = RenderSettings.ambientGroundColor;
            if (!have || ground != oursGround) baseGround = ground;
            have = true;

            ours = baseProbe;
            oursGround = baseGround;
            if (k > 0)
            {
                // how bright the sky light is: its upward-looking ambient, plus the sun/moon
                var up = Up; var c = C;
                baseProbe.Evaluate(up, c);
                float sky = 0.3f * c[0].r + 0.59f * c[0].g + 0.11f * c[0].b;
                var sun = RenderSettings.sun;
                if (sun != null && sun.isActiveAndEnabled) sky += 0.25f * sun.intensity * Mathf.Clamp01(-sun.transform.forward.y);
                Color snow = new Color(0.92f, 0.95f, 1f) * (sky * k);
                ours.AddDirectionalLight(Vector3.up, snow, 1f);   // light travelling upward = coming from the snow below
                oursGround = Color.Lerp(baseGround, new Color(0.92f, 0.95f, 1f) * Mathf.Max(sky, 0.05f), k);
            }
            RenderSettings.ambientProbe = ours;
            RenderSettings.ambientGroundColor = oursGround;
        } finally { Perf.Add("Bounce", __pt); } }
    }
}
