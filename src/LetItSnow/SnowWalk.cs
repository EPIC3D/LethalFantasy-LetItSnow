using UnityEngine;

namespace LetItSnow
{
    /// <summary>
    /// You and the 3D snow. Shrunk small, you are light enough to walk on top of it (a small invisible floor
    /// follows you at the snow surface, no trail). At normal size you sink in: you tread a path (Prints) and
    /// deep, untrodden snow slows you down (a speed modifier on the game's own speed stat).
    /// </summary>
    internal class SnowWalk : MonoBehaviour
    {
        private class Slow : IStatValueModifyMultiply
        {
            public float value = 1f;
            public float GetStatValueMultiply() => value;
        }

        private PlayerDriver player;
        private float findAt = -10;
        private readonly Slow slow = new Slow();
        private PlayerDriver slowOn;
        private GameObject floor;

        /// <summary>True while you are small enough to walk on the snow (no trail then).</summary>
        internal static bool OnTop;

        /// <summary>True while your feet are in the snow (for the crunchy step sound).</summary>
        internal static bool InSnow;

        private void Update()
        { long __pt = Perf.Now(); try {
            if (player == null && Time.unscaledTime - findAt > 2f) { findAt = Time.unscaledTime; player = FindObjectOfType<PlayerDriver>(); }
            bool on = player != null && Plugin.Active && Weather.Has3D && Plugin.Cov > 0;
            float scale = on ? player.playerScale.GetModifiedValue : 1f;
            float baseY = 0, depth = 0;
            if (on) on = Occlusion.SnowAt(player.transform.position, out baseY, out depth) && depth > 0.02f;

            OnTop = on && scale <= Plugin.WalkOnTopScale.Value;
            Buried(on, baseY + depth);
            InSnow = on && !OnTop && !Sled.Riding && depth > 0.05f;
            UpdateFloor(OnTop, baseY + depth);

            // deep untrodden snow slows you down (not on your own path, not on top of it)
            float k = 1f;
            if (on && !OnTop && !Sled.Riding && !Prints.OnTrail(player.transform.position))
            {
                float height = Mathf.Max(0.2f, 1.8f * Utility.GetTransformScale(player.transform));
                k = 1f - Plugin.DeepSnowSlowdown.Value * Mathf.Clamp01(depth / (height * 0.4f));
            }
            SetSlow(k);
        } finally { Perf.Add("SnowWalk", __pt); } }

        private GameObject veil;
        private UnityEngine.UI.Image veilImg;

        /// <summary>Your eyes under the snow surface (crouching in deep snow): you see only white, not under the sheet.</summary>
        private void Buried(bool on, float surface)
        {
            var cam = Camera.main;
            float under = on && cam != null ? surface - cam.transform.position.y : -1f;
            if (cam != null && cam.transform.position.y < Flood.LevelY) under = -1f;   // in the water (also under ice): the water look, not snow
            float a = Mathf.Clamp01((under + 0.02f) / 0.08f);
            if (a <= 0f) { if (veil != null && veil.activeSelf) veil.SetActive(false); return; }
            if (veil == null)
            {
                veil = new GameObject("LetItSnow_Buried");
                DontDestroyOnLoad(veil);
                var canvas = veil.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = -10;   // under the game's HUD
                var img = new GameObject("White", typeof(RectTransform));
                img.transform.SetParent(veil.transform, false);
                var rt = (RectTransform)img.transform;
                rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
                veilImg = img.AddComponent<UnityEngine.UI.Image>();
                veilImg.raycastTarget = false;
            }
            if (!veil.activeSelf) veil.SetActive(true);
            veilImg.color = new Color(0.86f, 0.9f, 0.96f, 0.97f * a);   // packed snow lets a little light through
        }

        private void UpdateFloor(bool want, float y)
        {
            if (!want) { if (floor != null) floor.SetActive(false); return; }
            if (floor == null)
            {
                floor = new GameObject("LetItSnow_Floor") { hideFlags = HideFlags.HideAndDontSave };
                floor.AddComponent<BoxCollider>().size = new Vector3(1f, 0.1f, 1f);
                DontDestroyOnLoad(floor);
            }
            floor.SetActive(true);
            Vector3 p = player.transform.position;
            float s = Mathf.Max(1f, 3f * Utility.GetTransformScale(player.transform));
            floor.transform.localScale = new Vector3(s, 1f, s);
            floor.transform.position = new Vector3(p.x, y - 0.05f, p.z);   // its top face is the snow surface
            // just shrunk while standing in the snow: climb up onto it smoothly (a moving floor does not push you)
            float below = y - p.y;
            if (below > 0.005f && below < 1f)
                player.transform.position = p + Vector3.up * Mathf.Min(below, 2f * Time.deltaTime + 0.01f);
        }

        private void SetSlow(float k)
        {
            if (slowOn != player)
            {
                if (slowOn != null) try { slowOn.controller.m_SpeedMultiplier.RemoveMultiplicativeStackingModifier(slow); } catch { }
                slowOn = player;
                if (player != null) player.controller.m_SpeedMultiplier.AddMultiplicativeStackingModifier(slow);
            }
            if (player == null || Mathf.Abs(slow.value - k) < 0.005f) return;
            slow.value = k;
            player.controller.m_SpeedMultiplier.SetDirty();
        }
    }
}
