using UnityEngine;

namespace LetItSnow
{
    /// <summary>
    /// The link to RealityCheck's temperature model (only touched when RealityCheck is loaded – the calls into
    /// its assembly live in <see cref="Rc"/>, so nothing breaks without it). While snow is on it sets a cold
    /// offset; the shaders get the outdoor temperature, her warmed air (melting), snowfall and the breeze.
    /// </summary>
    internal static class Weather
    {
        internal static float OutdoorC = -10, Breeze = 3, SnowfallPerMin;
        private const int MaxWarm = 16;   // giantesses first, then forges and fires, then her hot footprints
        private static readonly Vector4[] warm = new Vector4[MaxWarm];   // xyz centre, w radius (units)
        private static readonly float[] warmC = new float[MaxWarm];
        private static float at;

        internal static void Tick()
        {
            bool snowOn = Plugin.Cov > 0;
            for (int i = 0; i < MaxWarm; i++) { warm[i] = new Vector4(0, -1e6f, 0, 1); warmC[i] = 0; }
            if (Plugin.HasRc)
            {
                try { Rc.Read(snowOn ? Plugin.ColdNow : 0f, warm, warmC); }
                catch (System.Exception e) { if (at >= 0) { at = -1; Plugin.Log.LogWarning("[Weather] RealityCheck API: " + e.Message); } }
            }
            else
            {
                // On its own: a mild 10 °C map made colder by the winter, a light breeze, and only the winter's
                // own steady snowfall (no her heat, sweat or snow from her).
                OutdoorC = 10f + (snowOn ? Plugin.ColdNow : 0f);
                Breeze = 1f;
                SnowfallPerMin = Plugin.ModeNow == WinterMode.DeepWinter ? Plugin.WinterSnowNow * 0.5f : 0f;
            }
            Lie(Time.deltaTime);
            // snow that is falling now refills trails, prints and rebuilt roofs (about 1 cover per minute at 2 mm/h)
            // the local melt in the shader (sunny side first, heat sources) follows how far the thaw has got
            Shader.SetGlobalFloat("_SnowAirC", Mathf.Min(OutdoorC, -3f + 4f * (1f - Left)));
            Shader.SetGlobalFloat("_SnowSun", Sun());
            Shader.SetGlobalVectorArray("_SnowWarm", warm);
            Shader.SetGlobalFloatArray("_SnowWarmC", warmC);
            int used = 0; for (int i = 0; i < MaxWarm; i++) if (warmC[i] != 0) used = i + 1;
            Shader.SetGlobalFloat("_SnowWarmCount", used);
        }

        /// <summary>How much of the snow cover is still lying (0..1). It never jumps: above 0 °C it thaws, the
        /// warmer and sunnier the faster (+2 °C: ~25 min, +20 °C: ~3 min); falling snow builds it back slowly
        /// (2 mm/h: ~10 min to full). A new level starts fully covered.</summary>
        internal static float Left = 1f;

        /// <summary>How much of the full 3D depth has built up (0..1). A level starts with the thin 2D cover only;
        /// lasting snowfall (2 mm/h: ~20 min to full) or lasting frost (below -5 °C: ~40 min) builds the 3D layer,
        /// starting at its thinnest. Thaw takes it down with the cover.</summary>
        internal static float Depth3;
        internal static float Mpu = 1.6f;
        internal static bool Has3D => Plugin.Snow3DOn.Value && Depth3 > 0.02f;   // any mode: real snowfall builds it (her heavy snow too)
        internal static float StartDepth => Plugin.ModeNow == WinterMode.DeepWinter ? 1f : 0f;
        private static int lieFrame = -1;

        private static void Lie(float dt)
        {
            if (Plugin.Cov <= 0 || Time.frameCount == lieFrame) return;   // once a frame (several cameras)
            lieFrame = Time.frameCount;
            if (OutdoorC > 0f) Left -= OutdoorC * 0.00033f * (1f + Sun()) * dt;
            Left += SnowfallPerMin / 10f / 60f * dt;
            Left = Mathf.Clamp01(Left);
            // Real rates on the game clock (80x real time): fresh snow ~10x its water, settling to ~5x
            // (1 mm/h water -> 5 mm/h of snow); melt by the degree-day rule, 4.5 mm water per degC per day,
            // x2 in sunshine, at a density of 0.3 -> 1.5 cm of snow per degC per day.
            float metres = Mathf.Max(0.05f, Plugin.SnowDepth.Value * Mpu);   // Depth3 = 1 is this many metres
            const float GameSecPerReal = 80f;
            float precipMmH = SnowfallPerMin * 2f;
            float grow = precipMmH * 0.005f / 3600f * GameSecPerReal / metres;
            if (OutdoorC > 0f) Depth3 -= OutdoorC * 0.015f / 86400f * GameSecPerReal * (1f + Sun()) / metres * dt;
            else Depth3 += grow * dt * Left;
            Depth3 = Mathf.Clamp(Depth3, 0f, 3f);   // heavy snowfall keeps piling up, up to 3x the set depth
        }

        private static SunMoonRotation sky;
        private static float skyAt = -10;

        /// <summary>How strongly the real sun shines (0 at night or when it is below the horizon; the moon does not melt snow).</summary>
        private static float Sun()
        {
            if (sky == null && Time.unscaledTime - skyAt > 5f) { skyAt = Time.unscaledTime; sky = Object.FindObjectOfType<SunMoonRotation>(); }
            var s = sky != null ? sky.sunLight : RenderSettings.sun;
            if (s == null || !s.enabled || !s.gameObject.activeInHierarchy) return 0f;
            float up = -s.transform.forward.y;   // > 0 while it shines down from above the horizon
            return Mathf.Clamp01(s.intensity) * Mathf.Clamp01(up * 4f);
        }

        /// <summary>Snow cover refill per minute: the user's Snowfall plus what is falling now.</summary>
        internal static float RefillPerMin => SnowfallPerMin;   // only real snowfall fills trails and prints (user)

        /// <summary>The only place that touches RealityCheck's types.</summary>
        private static class Rc
        {
            internal static void Read(float offset, Vector4[] w, float[] wc)
            {
                RealityCheck.Api.ExternalOffsetC = offset;
                OutdoorC = (float)RealityCheck.Api.OutdoorC;
                Mpu = Mathf.Max(0.01f, (float)RealityCheck.Api.MetresPerUnit);
                Breeze = (float)RealityCheck.Api.BreezeMps;
                SnowfallPerMin = RealityCheck.Api.PrecipIsSnow ? (float)RealityCheck.Api.PrecipMmPerHour * 0.5f : 0f;
                if (Plugin.ModeNow == WinterMode.DeepWinter) SnowfallPerMin += Plugin.WinterSnowNow * 0.5f;   // the winter's own steady snowfall
                var list = RealityCheck.Api.Warmth;
                int n = 0;
                for (int i = 0; i < list.Count && n < w.Length; i++, n++)
                {
                    var (pos, r, c) = list[i];
                    if (!Area.Counts(pos)) { n--; continue; }
                    w[n] = new Vector4(pos.x, pos.y, pos.z, Mathf.Max(1f, r));
                    wc[n] = c;
                }
                // a forge or fire: ~600 W/m² at 1 m keeps the ground some 20 °C warmer right next to it
                foreach (var (pos, wm2) in RealityCheck.Api.HeatSources)
                {
                    if (n >= w.Length) break;
                    if (!Area.Counts(pos)) continue;
                    w[n] = new Vector4(pos.x, pos.y, pos.z, 1.25f);   // halved (user)
                    wc[n] = wm2 / 30f;
                    n++;
                }
                // her still-warm footprints melt the snow around them (beyond the pressed oval)
                foreach (var (pos, r, heat) in RealityCheck.Api.HotPrints)
                {
                    if (n >= w.Length) break;
                    if (!Area.Counts(pos)) continue;
                    w[n] = new Vector4(pos.x, pos.y, pos.z, Mathf.Max(0.5f, r));
                    wc[n] = heat;
                    n++;
                }
            }
        }
    }
}
