using UnityEngine;

namespace LetItSnow
{
    /// <summary>
    /// Winter wind, from the game's own clips: "dustdevil_ambience" as a steady wind bed in Let It Snow (Simple quieter,
    /// Normal, Hard louder), and now and then a strong gust ("wind_ambience") swelling over it (more often in Hard).
    /// 2D loops at the ambience volume; under a roof it is muffled (low-pass, quieter);
    /// silent in the lobby and inside the shrink house.
    /// </summary>
    internal static class Wind
    {
        private static Layer bed, gust;
        private static AudioLowPassFilter muffle;
        private static float indoor;   // 0 outside, 1 under a roof (smoothed)
        private static float nextLook, nextGust, gustUntil, gustLen;

        /// <summary>Still fading out (the weather keeps ticking the wind until it is silent).</summary>
        internal static bool Audible => bed != null && (bed.Level > 0.001f || gust.Level > 0.001f);

        internal static void Tick()
        {
            bool lobby = SetupManager.Instance != null && SetupManager.Instance.isLobby;
            var me = PlayerDriver.LocalPlayer;
            bool on = Plugin.WindSound.Value && SnowEnvironment.Active && !lobby && me != null && !me.shrunk;
            if (!on && bed == null) return;
            if (bed == null && !Make()) return;

            float baseVol = 1f;
            try { baseVol = MixerVolumeManager.Instance != null ? MixerVolumeManager.Instance.GetBaseVolume(MixerVolumeChannel.Ambience) : 1f; } catch { }
            bool hard = SnowEnvironment.Rank >= 2;
            float t = Time.time, dt = Time.deltaTime;

            indoor = Mathf.MoveTowards(indoor, me != null && me.underRoof ? 1f : 0f, dt * 2f);
            muffle.cutoffFrequency = Mathf.Lerp(22000f, 700f, Mathf.Sqrt(indoor));   // walls swallow the hiss, the low roar comes through
            baseVol *= Mathf.Lerp(1f, 0.55f, indoor);

            float bedTarget = on ? (hard ? 0.55f : SnowEnvironment.Rank >= 1 ? 0.4f : 0.28f) * Plugin.WindVolume.Value * baseVol : 0f;
            bed.Update(bedTarget, dt * 0.3f);

            float gustTarget = 0f;
            if (on && gust.Ok)
            {
                if (t >= nextGust && t >= gustUntil)
                {
                    gustLen = Random.Range(8f, 18f);
                    gustUntil = t + gustLen;
                    nextGust = gustUntil + (hard ? Random.Range(25f, 60f) : SnowEnvironment.Rank >= 1 ? Random.Range(50f, 120f) : Random.Range(90f, 180f));
                }
                if (t < gustUntil)
                {
                    float k = 1f - (gustUntil - t) / gustLen;              // 0..1 through the gust
                    gustTarget = Mathf.Sin(k * Mathf.PI) * (hard ? 0.8f : SnowEnvironment.Rank >= 1 ? 0.6f : 0.45f) * Plugin.WindVolume.Value * baseVol;
                }
            }
            gust.Update(gustTarget, dt * 0.5f);
        }

        private static int looks;
        internal static void Reset() { looks = 0; nextLook = 0; }   // a new level: look again

        /// <summary>Finds the clips (they load with the level, so it looks a few times; the search is costly).</summary>
        private static bool Make()
        {
            if (looks >= 4 || Time.time < nextLook) return false;
            looks++;
            nextLook = Time.time + 5f;
            AudioClip dust = null, wind = null;
            foreach (var c in Resources.FindObjectsOfTypeAll<AudioClip>())
            {
                if (c == null) continue;
                if (c.name == "dustdevil_ambience") dust = c;
                else if (c.name == "wind_ambience") wind = c;
            }
            if (dust == null) return false;
            var go = new GameObject("LetItSnow Wind");
            Object.DontDestroyOnLoad(go);
            bed = new Layer(go, dust);
            gust = new Layer(go, wind);
            muffle = go.AddComponent<AudioLowPassFilter>();
            muffle.cutoffFrequency = 22000f; muffle.lowpassResonanceQ = 1f;
            nextGust = Time.time + Random.Range(20f, 40f);
            Plugin.Log.LogInfo("[Wind] wind sounds ready" + (wind == null ? " (no wind_ambience: no gusts)" : ""));
            return true;
        }

        /// <summary>
        /// One endless sound from a clip without trusting its loop point: two sources take turns, each plays
        /// the clip once, and the next one starts from the top while the last seconds of the other fade out
        /// (equal-power crossfade), so a seam between the clip's end and start is never heard.
        /// </summary>
        private class Layer
        {
            private readonly AudioSource[] src = new AudioSource[2];
            private readonly float[] began = new float[2];
            private readonly AudioClip clip;
            private readonly float xf;   // crossfade length (s)
            private int cur;
            private float level;
            internal bool Ok => clip != null;
            internal float Level => level;

            internal Layer(GameObject go, AudioClip clip)
            {
                this.clip = clip;
                xf = clip != null ? Mathf.Min(3f, clip.length * 0.25f) : 0f;
                for (int i = 0; i < 2; i++)
                {
                    var s = go.AddComponent<AudioSource>();
                    s.clip = clip; s.loop = false; s.playOnAwake = false; s.spatialBlend = 0f; s.volume = 0f; s.priority = 64;
                    src[i] = s;
                }
            }

            internal void Update(float target, float step)
            {
                if (clip == null) return;
                level = Mathf.MoveTowards(level, target, step);
                if (level <= 0.001f) { src[0].Stop(); src[1].Stop(); return; }
                var c = src[cur];
                if (!c.isPlaying && !src[1 - cur].isPlaying) Start(cur, Random.Range(0f, Mathf.Max(0f, clip.length - 2f * xf)));
                c = src[cur];
                if (c.isPlaying && clip.length - c.time <= xf && !src[1 - cur].isPlaying) { cur = 1 - cur; Start(cur, 0f); }
                for (int i = 0; i < 2; i++)
                {
                    var s = src[i];
                    if (!s.isPlaying) { s.volume = 0f; continue; }
                    float fin = Mathf.Clamp01((Time.time - began[i]) / xf);
                    float fout = Mathf.Clamp01((clip.length - s.time) / xf);
                    s.volume = level * Mathf.Sin(Mathf.Min(fin, fout) * Mathf.PI * 0.5f);
                }
            }

            private void Start(int i, float at)
            {
                var s = src[i];
                s.time = at; s.volume = 0f; s.Play(); began[i] = Time.time;
            }
        }
    }
}
