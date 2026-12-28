using System.Collections.Generic;
using UnityEngine;

namespace LetItSnow
{
    /// <summary>
    /// Point and spot lights near you (lamps, torches, the light orb) light the snow too: the 16 that reach
    /// closest are handed to the snow shaders each frame. The light list itself is refreshed every 20 s (twice sooner as a level starts).
    /// </summary>
    internal static class Lamps
    {
        private const int Max = 16;
        private static readonly Vector4[] pos = new Vector4[Max], col = new Vector4[Max];
        private static Light[] all = new Light[0];
        private static float findAt = -10;
        private static readonly List<(float score, Light l)> pick = new List<(float, Light)>();

        private static int scans;
        /// <summary>New level: its lamps are looked for at once, not up to 20 s later.</summary>
        internal static void Reset() { findAt = -100; scans = 0; all = new Light[0]; }

        internal static void Upload(Vector3 cam)
        { long __pt = Perf.Now(); try {
            if (Time.unscaledTime - findAt > (scans < 3 ? 5f : 20f)) { scans++; findAt = Time.unscaledTime; all = Object.FindObjectsOfType<Light>(); }
            pick.Clear();
            foreach (var l in all)
            {
                if (l == null || !l.isActiveAndEnabled || l.intensity <= 0 || (l.type != LightType.Point && l.type != LightType.Spot)) continue;
                float d = Vector3.Distance(l.transform.position, cam) - l.range;
                if (d > 60f) continue;
                pick.Add((d, l));
            }
            pick.Sort((a, b) => a.score.CompareTo(b.score));
            int n = Mathf.Min(Max, pick.Count);
            for (int i = 0; i < n; i++)
            {
                var l = pick[i].l;
                Vector3 p = l.transform.position;
                pos[i] = new Vector4(p.x, p.y, p.z, Mathf.Max(0.1f, l.range));
                Color c = l.color.linear * l.intensity;
                col[i] = new Vector4(c.r, c.g, c.b, 0);
            }
            Shader.SetGlobalVectorArray("_SnowLightPos", pos);
            Shader.SetGlobalVectorArray("_SnowLightCol", col);
            Shader.SetGlobalFloat("_SnowLightCount", n);
        } finally { Perf.Add("Lamps", __pt); } }
    }
}
