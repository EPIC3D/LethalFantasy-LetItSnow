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
        { long __pt = Perf.Now(); try {
            bool snowOn = Plugin.Cov > 0;
            for (int i = 0; i < MaxWarm; i++) { warm[i] = new Vector4(0, -1e6f, 0, 1); warmC[i] = 0; }
            if (Plugin.HasRc)
            {
                try { Rc.Read(snowOn ? Plugin.ColdNow : 0f, warm, warmC); Smooth(); }
                catch (System.Exception e) { if (at >= 0) { at = -1; Plugin.Log.LogWarning("[Weather] RealityCheck API: " + e.Message); }
                    // a RealityCheck too old to have it: on our own weather from now on, as without it
                    if (e is System.TypeLoadException || e is System.MissingMemberException) { Plugin.HasRc = false; Plugin.Log.LogWarning("[Weather] this RealityCheck is too old (0.4.0 or newer is needed): using the simple weather"); }
                }
            }
            else
            {
                // On its own: a mild 10 °C map made colder by the winter, a light breeze, and only the winter's
                // own steady snowfall (no her heat, sweat or snow from her).
                OutdoorC = 10f + (snowOn ? Plugin.ColdNow : 0f);
                Breeze = 1f;
                SnowfallPerMin = Plugin.ModeNow == WinterMode.DeepWinter ? Plugin.WinterSnowNow * 0.5f : 0f;
            }
            try { Wind.Tick(); } catch (System.Exception e) { Plugin.Log.LogWarning("[Wind] " + e.Message); }
            Lie(Time.deltaTime);
            // snow that is falling now refills trails, prints and rebuilt roofs (about 1 cover per minute at 2 mm/h)
            // the local melt in the shader (sunny side first, heat sources) follows how far the thaw has got
            Shader.SetGlobalFloat("_SnowAirC", Mathf.Min(OutdoorC, -3f + 4f * (1f - Left)));
            Shader.SetGlobalFloat("_SnowSun", Sun());
            Shader.SetGlobalVectorArray("_SnowWarm", warm);
            Shader.SetGlobalFloatArray("_SnowWarmC", warmC);
            int used = 0; for (int i = 0; i < MaxWarm; i++) if (warmC[i] != 0) used = i + 1;
            Shader.SetGlobalFloat("_SnowWarmCount", used);
        } finally { Perf.Add("Weather", __pt); } }

        // Heat spots never switch on or off at once (a spot dropping out of the 16 slots, a print cooling past
        // the cut): each one fades its warming in and out over a couple of seconds, so melted snow comes and goes softly.
        private class Spot { public Vector4 p; public float shown, target; public bool taken; public int rank; }
        internal static void ResetSpots() => spots.Clear();
        private static readonly System.Comparison<Spot> ByRank = (a, b) => a.rank != b.rank ? a.rank.CompareTo(b.rank) : Mathf.Abs(b.shown).CompareTo(Mathf.Abs(a.shown));
        private static int smoothFrame = -1;
        private static readonly System.Collections.Generic.List<Spot> spots = new System.Collections.Generic.List<Spot>();
        private static void Smooth()
        {
            if (smoothFrame == Time.frameCount) return;   // once a frame, however many cameras draw
            smoothFrame = Time.frameCount;
            foreach (var s in spots) { s.target = 0; s.taken = false; s.rank = 1000; }
            for (int i = 0; i < MaxWarm; i++)
            {
                if (warmC[i] == 0) continue;
                Spot best = null; float bd = float.MaxValue;
                foreach (var s in spots)
                {
                    if (s.taken) continue;   // one source per spot
                    float d = Vector3.Distance(s.p, warm[i]);
                    if (d < 0.5f * Mathf.Max(warm[i].w, s.p.w) && d < bd) { bd = d; best = s; }
                }
                if (best == null) { best = new Spot { p = warm[i], shown = 0 }; spots.Add(best); }
                best.p = warm[i]; best.target = warmC[i]; best.taken = true; best.rank = i;
            }
            float k = Mathf.Min(1f, Time.deltaTime / 4f);
            for (int i = spots.Count - 1; i >= 0; i--)
            {
                var s = spots[i];
                // warming comes on within a second (a fresh hot print melts its snow right away), goes off slowly
                float rate = Mathf.Abs(s.target) > Mathf.Abs(s.shown) ? Mathf.Min(1f, Time.deltaTime / 0.6f) : k;
                s.shown += (s.target - s.shown) * rate;
                if (s.target == 0 && Mathf.Abs(s.shown) < 0.05f) spots.RemoveAt(i);
            }
            // this frame's sources first, in Read's nearest-first order; fading leftovers fill what is free
            spots.Sort(ByRank);
            for (int i = 0; i < MaxWarm; i++)
            {
                if (i < spots.Count) { warm[i] = spots[i].p; warmC[i] = spots[i].shown; }
                else { warm[i] = new Vector4(0, -1e6f, 0, 1); warmC[i] = 0; }
            }
        }

        /// <summary>How much of the snow cover is still lying (0..1). It never jumps: above 0 °C it thaws, the
        /// warmer and sunnier the faster (+2 °C: ~25 min, +20 °C: ~3 min); falling snow builds it back slowly
        /// (2 mm/h: ~10 min to full). A new level starts fully covered.</summary>
        internal static float Left = 1f;

        /// <summary>How much of the full 3D depth has built up (0..1). A level starts with the thin 2D cover only;
        /// lasting snowfall (2 mm/h: ~20 min to full) or lasting frost (below -5 °C: ~40 min) builds the 3D layer,
        /// starting at its thinnest. Thaw takes it down with the cover.</summary>
        internal static float Depth3;
        internal static float Mpu = 1f;   // the world is in real metres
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
        // only real snowfall fills trails and prints (user); slowly: at 1 mm/h a trail is gone in about half an hour (user: it was far too fast)
        internal static float RefillPerMin => SnowfallPerMin / 15f;

        /// <summary>The only place that touches RealityCheck's types.</summary>
        private static class Rc
        {
            private static Vector3 sortEye;
            private static readonly System.Comparison<(Vector4 p, float c)> ByScore = (x, y) => Score(x, sortEye).CompareTo(Score(y, sortEye));
            private static readonly System.Collections.Generic.List<(Vector4 p, float c)> cand = new System.Collections.Generic.List<(Vector4 p, float c)>();
            // how far its effect edge is from you, in its own radii; hotter spots reach further
            private static float Score((Vector4 p, float c) x, Vector3 eye)
                => Mathf.Max(0f, Vector3.Distance(eye, x.p) - x.p.w) / (x.p.w * Mathf.Sqrt(1f + Mathf.Abs(x.c)));
            internal static void Read(float offset, Vector4[] w, float[] wc)
            {
                RealityCheck.Api.ExternalOffsetC = offset;
                OutdoorC = (float)RealityCheck.Api.OutdoorC;
                Mpu = Mathf.Max(0.01f, (float)RealityCheck.Api.MetresPerUnit);
                Breeze = (float)RealityCheck.Api.BreezeMps;
                SnowfallPerMin = RealityCheck.Api.PrecipIsSnow ? (float)RealityCheck.Api.PrecipMmPerHour * 0.5f : 0f;
                if (Plugin.ModeNow == WinterMode.DeepWinter) SnowfallPerMin += Plugin.WinterSnowNow * 0.5f;   // the winter's own steady snowfall
                // every candidate (giantesses, forges and fires, hot prints), then the 16 that matter most where you
                // are: a far forge must not push the hot print at your feet out of the shader's slots
                cand.Clear();
                foreach (var (pos, r, c) in RealityCheck.Api.Warmth)
                    if (Area.Counts(pos)) cand.Add((new Vector4(pos.x, pos.y, pos.z, Mathf.Max(1f, r)), c));
                // a forge or fire: ~600 W/m² at 1 m keeps the ground some 20 °C warmer right next to it
                foreach (var (pos, wm2) in RealityCheck.Api.HeatSources)
                    if (Area.Counts(pos)) cand.Add((new Vector4(pos.x, pos.y, pos.z, 1.25f), wm2 / 30f));   // halved (user)
                // her still-warm footprints melt the snow around them (beyond the pressed oval)
                foreach (var (pos, r, heat) in RealityCheck.Api.HotPrints)
                    if (Area.Counts(pos)) cand.Add((new Vector4(pos.x, pos.y, pos.z, Mathf.Max(0.5f, r)), heat));
                var cam = Camera.main;
                Vector3 eye = cam != null ? cam.transform.position : Vector3.zero;
                if (cand.Count > w.Length) { sortEye = eye; cand.Sort(ByScore); }
                int n = 0;
                for (; n < cand.Count && n < w.Length; n++) { w[n] = cand[n].p; wc[n] = cand[n].c; }
            }
        }
    }
}
