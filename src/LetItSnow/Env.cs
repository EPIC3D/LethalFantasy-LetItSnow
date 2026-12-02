using HarmonyLib;
using UnityEngine;

namespace LetItSnow
{
    /// <summary>
    /// "Let It Snow" in the game's Environment tab (level select → ENVIRON.), next to the game's own ones; like
    /// them only one can be on. Simple = a thin white cover, Normal = a deep winter (deep 3D snow, steady
    /// snowfall), Hard = a harsh winter (colder, heavier snowfall). Always owned (no unlock, nothing saved).
    /// The component is added under the game's environment holder before the game collects them.
    /// </summary>
    internal class SnowEnvironment : LevelEnvironment
    {
        /// <summary>Selected right now, and at which rank (0 Simple, 1 Normal, 2 Hard).</summary>
        internal static bool Active;
        internal static int Rank;

        public override void Awake() { saveData = null; }   // always owned, no challenge

        public override void ApplyEffect(int level)
        {
            Active = true; Rank = level;
            Weather.Left = 1f;
            Weather.Depth3 = Weather.StartDepth;   // a deep winter lies deep from the start
        }
        public override void RemoveEffect(int level) { Active = false; }

        private static Sprite icon;

        /// <summary>Puts the environment under the holder the game reads its environments from (once per holder).</summary>
        internal static void Ensure()
        {
            var holder = WetScreenEffect.WetScreenController.Instance;
            if (holder == null || holder.GetComponentInChildren<SnowEnvironment>(true) != null) return;
            var go = new GameObject("LetItSnow Environment");
            go.SetActive(false);   // no Awake before the fields are set
            go.transform.SetParent(holder.transform, false);
            var e = go.AddComponent<SnowEnvironment>();
            e.environmentName = "Let It Snow";
            e.description = "Winter comes to the village: snow lies on the ground and the roofs, it is freezing cold.";
            e.level1Description = "A deep winter: deep snow, a sled, steady snowfall.";
            e.level2Description = "A harsh winter: bitter cold and heavy snowfall.";
            e.sprite = Icon();
            go.SetActive(true);
            Plugin.Log.LogInfo("[Env] Let It Snow added to the environments");
        }

        /// <summary>A small snowy icon: a white drift under a pale winter sky.</summary>
        private static Sprite Icon()
        {
            if (icon != null) return icon;
            const int w = 256, h = 128;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float drift = 40 + 14 * Mathf.Sin(x * 0.03f) + 6 * Mathf.Sin(x * 0.11f + 1);
                    Color sky = Color.Lerp(new Color(0.55f, 0.68f, 0.85f), new Color(0.85f, 0.9f, 0.97f), y / (float)h);
                    Color c = y < drift ? Color.Lerp(new Color(0.82f, 0.87f, 0.95f), Color.white, y / drift) : sky;
                    // a few flakes
                    if (y >= drift && ((x * 73 + y * 151) % 97) == 0) c = Color.white;
                    t.SetPixel(x, y, c);
                }
            t.Apply();
            icon = Sprite.Create(t, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
            icon.hideFlags = HideFlags.HideAndDontSave;
            return icon;
        }

        [HarmonyPatch]
        internal static class Hooks
        {
            [HarmonyPrefix, HarmonyPatch(typeof(LevelSelectTabEnvironments), nameof(LevelSelectTabEnvironments.Setup))]
            private static void BeforeTab() { try { Ensure(); } catch (System.Exception e) { Plugin.Log.LogWarning("[Env] " + e.Message); } }

            [HarmonyPrefix, HarmonyPatch(typeof(SetupManager), nameof(SetupManager.GetLevelEnvironments))]
            private static void BeforeCollect() { try { Ensure(); } catch (System.Exception e) { Plugin.Log.LogWarning("[Env] " + e.Message); } }
        }
    }
}
